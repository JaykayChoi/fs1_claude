package genv

import (
	"context"
	"math"
	"testing"

	"fs1/cms"
	"fs1/common/wredis"
	"fs1/cvar"
)

// tImpactCvar builds an FConfigVar whose tradePricePercent (stability/ccu) + tradeImpact
// constants match the balancing simulator's saved config (trade_impact_config.js): the
// chosen 가중완화 / 거래대금 / 로그 / 밴드-가장자리 design.
func tImpactCvar() *cvar.FConfigVar {
	return &cvar.FConfigVar{
		TradePricePercent: cvar.FTradePricePercentCvar{
			CommerceWeight: 60, TradePowerWeight: 40, SynLinWeight: 70, SynSynWeight: 30,
			CcuBase: 1000, CcuSlopeBp: 10000, CcuMinFactorBp: 5000, CcuMaxFactorBp: 20000,
			Schedule: cvar.FTradePriceScheduleCvar{
				// phase-5 events: ApplyImpact reads Glut.ImpactMultBp for the 과잉 over-apply.
				TradeEvent: cvar.FTradeEventCvar{
					OccurProbBp: 10, RetainProbBp: 8000,
					Soar:     cvar.FTradeEventBandCvar{Lower: 130, Upper: 200},
					Slump:    cvar.FTradeEventBandCvar{Lower: 50, Upper: 80},
					Shortage: cvar.FTradeShortageCvar{Lower: 110, Upper: 180, BuyableMultBp: 3000},
					Glut:     cvar.FTradeGlutCvar{Lower: 60, Upper: 90, ImpactMultBp: 20000, BuyableMultBp: 20000},
				},
			},
			Impact: cvar.FTradeImpactCvar{
				DevSpreadBp: 30000, DevImpactWeightBp: 7000, VolBp: 10000, CoinDepth: 100000,
				EdgeStartPercent: 20, ShapeScale: 5,
			},
		},
	}
}

// TestImpactDevBp_MonotonicWithStability — a more developed port (higher stability) yields
// a LARGER impactDevBp (the magnitude divisor), so the same trade moves its 시세 less. At
// stability 0 with ccuFactor ×1.0 the coefficient is exactly the pivot S (10000).
func TestImpactDevBp_MonotonicWithStability(t *testing.T) {
	const ccuFactor int32 = 10000 // ×1.0
	zero := impactDevBp(0, ccuFactor, 30000, 7000)
	if zero != 10000 {
		t.Fatalf("impactDevBp(stability 0): want 10000 (pivot), got %d", zero)
	}
	mid := impactDevBp(500, ccuFactor, 30000, 7000)
	hi := impactDevBp(1000, ccuFactor, 30000, 7000)
	if !(zero < mid && mid < hi) {
		t.Fatalf("impactDevBp not monotonic in stability: %d < %d < %d", zero, mid, hi)
	}
}

// TestImpactShapeLog_DiminishesLargeTrades — the log curve passes ~linearly below shapeScale
// but flattens above it, so doubling a large core magnitude adds far less than doubling a
// small one. shaped(0) is 0.
func TestImpactShapeLog_DiminishesLargeTrades(t *testing.T) {
	if got := impactShapeLog(0, 5); got != 0 {
		t.Fatalf("impactShapeLog(0): want 0, got %v", got)
	}
	small := impactShapeLog(1, 5) // 5*ln(1.2)
	want := 5 * math.Log(1.2)     // 0.91160...
	if math.Abs(small-want) > 1e-9 {
		t.Fatalf("impactShapeLog(1, 5): want %v, got %v", want, small)
	}
	// Concavity: the increment from 40→80 is smaller than from 0→40 (diminishing returns).
	if (impactShapeLog(80, 5) - impactShapeLog(40, 5)) >= impactShapeLog(40, 5) {
		t.Fatalf("log shape not concave: f(80)-f(40) should be < f(40)")
	}
}

// TestImpactDampEdge_RoomAndEdge — no room (at the band edge) yields 0; under edgeStart the
// move is scaled by room/edgeStart; the move never exceeds the remaining room.
func TestImpactDampEdge_RoomAndEdge(t *testing.T) {
	// Buy with no room (p already at upper) → 0.
	if got := impactDampEdge(5, 200, +1, 50, 200, 20); got != 0 {
		t.Fatalf("dampEdge at upper edge: want 0, got %v", got)
	}
	// Buy with full room (room 100 >= edgeStart 20) → unscaled, but clamped to room.
	if got := impactDampEdge(5, 100, +1, 50, 200, 20); math.Abs(got-5) > 1e-9 {
		t.Fatalf("dampEdge full room: want 5, got %v", got)
	}
	// Buy with room 10 (< edgeStart 20) → scaled to 5*10/20 = 2.5.
	if got := impactDampEdge(5, 190, +1, 50, 200, 20); math.Abs(got-2.5) > 1e-9 {
		t.Fatalf("dampEdge edge-scaled: want 2.5, got %v", got)
	}
	// Move clamped to room: shaped 30 but only 10 room → 10.
	if got := impactDampEdge(30, 100, +1, 50, 110, 20); math.Abs(got-10) > 1e-9 {
		t.Fatalf("dampEdge room clamp: want 10, got %v", got)
	}
}

// TestApplyImpact_BuyRaisesSellLowers — a buy raises the (port, goods) 시세, a sell lowers it,
// each by the exact pipeline magnitude, accumulated into the stored double (round-trips via
// GetPercentRaw). Uses the in-memory hash backend + the saved-config cvar.
func TestApplyImpact_BuyRaisesSellLowers(t *testing.T) {
	defer wredis.UseInMemoryHashBackendForTest()()
	prev := cvar.Var()
	cvar.SetVar(tImpactCvar())
	defer cvar.SetVar(prev)
	ctx := context.Background()

	const serverId cms.FServerId = 1
	const portNo cms.FPortNo = 990201
	const goodsNo cms.FGoodsNo = 990202
	// TradePower 1 + default commerce level 1 ⇒ stability 0 ⇒ impactDevBp == pivot, so the
	// expected magnitude is exactly 5*ln(1.2) for count 100, basePrice 1000 (coreMag == 1.0).
	port := &cms.FPortRow{No: portNo, TradePower: 1}
	goods := &cms.FGoodsRow{No: goodsNo, IsTradable: true, BasePrice: 1000,
		LowerLimitPricePercent: 50, UpperLimitPricePercent: 200}

	wantMag := 5 * math.Log(1.2) // 0.911607...

	// Buy from 100 (ccu == ccuBase ⇒ ccuFactor ×1.0).
	got, err := TradeWorldStore.ApplyImpact(ctx, serverId, port, goods, 100, +1, 100, 1000)
	if err != nil {
		t.Fatalf("ApplyImpact buy: %v", err)
	}
	if math.Abs(got-(100+wantMag)) > 1e-6 {
		t.Fatalf("buy: want %v, got %v", 100+wantMag, got)
	}
	if raw := TradeWorldStore.GetPercentRaw(ctx, serverId, portNo, goodsNo); math.Abs(raw-got) > 1e-9 {
		t.Fatalf("buy not persisted: stored %v, returned %v", raw, got)
	}

	// Sell brings it back down by the same magnitude (room on the low side is ample).
	got2, err := TradeWorldStore.ApplyImpact(ctx, serverId, port, goods, 100, -1, int32(math.Round(got)), 1000)
	if err != nil {
		t.Fatalf("ApplyImpact sell: %v", err)
	}
	if got2 >= got {
		t.Fatalf("sell did not lower the 시세: before %v, after %v", got, got2)
	}
}

// TestApplyImpact_EventModifiers — the phase-5 event impact rule, all on a SELL (side -1):
//   - baseline (no event, not-in-market): normal magnitude M.
//   - Shortage + not-in-market: skipped — 시세 unchanged.
//   - Glut + not-in-market: over-applied — magnitude ≈ 2×M (Glut.ImpactMultBp 20000).
//   - Glut + IN-market: unchanged this phase — magnitude == M (the buyableCount effect is next phase).
func TestApplyImpact_EventModifiers(t *testing.T) {
	defer wredis.UseInMemoryHashBackendForTest()()
	prev := cvar.Var()
	cvar.SetVar(tImpactCvar())
	defer cvar.SetVar(prev)
	ctx := context.Background()

	const serverId cms.FServerId = 1
	const portNo cms.FPortNo = 991001
	port := &cms.FPortRow{No: portNo, TradePower: 1}

	// Four distinct goods (distinct ItemNos so market membership is per-goods), same band/base.
	mkGoods := func(no cms.FGoodsNo, itemNo cms.FItemNo) *cms.FGoodsRow {
		return &cms.FGoodsRow{No: no, ItemNo: itemNo, IsTradable: true, BasePrice: 1000,
			LowerLimitPricePercent: 50, UpperLimitPricePercent: 200}
	}
	gBase := mkGoods(991002, 991102)
	gShortage := mkGoods(991003, 991103)
	gGlut := mkGoods(991004, 991104)
	gGlutMkt := mkGoods(991005, 991105)

	// Only gGlutMkt is in this port's market; the other three are not-in-market (sell-only).
	prevMkt := cms.MarketByPortItem
	cms.MarketByPortItem = map[cms.FPortNo]map[cms.FItemNo]*cms.FMarketRow{
		portNo: {gGlutMkt.ItemNo: {No: 1, PortNo: portNo, ItemNo: gGlutMkt.ItemNo}},
	}
	defer func() { cms.MarketByPortItem = prevMkt }()

	if err := TradeWorldStore.SetEvent(ctx, serverId, portNo, gShortage.No, cms.TradeEventTypeShortage); err != nil {
		t.Fatalf("seed shortage: %v", err)
	}
	if err := TradeWorldStore.SetEvent(ctx, serverId, portNo, gGlut.No, cms.TradeEventTypeGlut); err != nil {
		t.Fatalf("seed glut: %v", err)
	}
	if err := TradeWorldStore.SetEvent(ctx, serverId, portNo, gGlutMkt.No, cms.TradeEventTypeGlut); err != nil {
		t.Fatalf("seed glut-mkt: %v", err)
	}

	sell := func(g *cms.FGoodsRow) float64 {
		got, err := TradeWorldStore.ApplyImpact(ctx, serverId, port, g, 100, -1, 100, 1000)
		if err != nil {
			t.Fatalf("ApplyImpact sell goods %d: %v", int(g.No), err)
		}
		return got
	}

	base := sell(gBase) // no event → normal drop from 100
	dropBase := 100 - base
	if dropBase <= 0 {
		t.Fatalf("baseline sell must lower 시세, got %v", base)
	}

	// Shortage + not-in-market → no move.
	if got := sell(gShortage); got != 100 {
		t.Fatalf("Shortage not-in-market sell must skip impact (stay 100), got %v", got)
	}

	// Glut + not-in-market → ~2× the baseline drop (room on the low side is ample, no edge scaling).
	dropGlut := 100 - sell(gGlut)
	if dropGlut < 1.5*dropBase {
		t.Fatalf("Glut not-in-market must over-apply (~2×): baseline drop %v, glut drop %v", dropBase, dropGlut)
	}

	// Glut + IN-market → unchanged this phase (normal drop == baseline).
	dropMkt := 100 - sell(gGlutMkt)
	if math.Abs(dropMkt-dropBase) > 1e-6 {
		t.Fatalf("Glut in-market must be unchanged this phase: baseline drop %v, in-market drop %v", dropBase, dropMkt)
	}
}

// TestApplyImpact_ClampsToBand — accumulation that would push the 시세 past the upper band
// edge is clamped to the band (the atomic Lua read-add-clamp). Pre-seed near the upper edge,
// then a buy lands exactly on it.
func TestApplyImpact_ClampsToBand(t *testing.T) {
	defer wredis.UseInMemoryHashBackendForTest()()
	prev := cvar.Var()
	cvar.SetVar(tImpactCvar())
	defer cvar.SetVar(prev)
	ctx := context.Background()

	const serverId cms.FServerId = 1
	const portNo cms.FPortNo = 990301
	const goodsNo cms.FGoodsNo = 990302
	port := &cms.FPortRow{No: portNo, TradePower: 1}
	goods := &cms.FGoodsRow{No: goodsNo, IsTradable: true, BasePrice: 1000,
		LowerLimitPricePercent: 50, UpperLimitPricePercent: 200}

	// Seed the stored percent just under the upper band edge.
	if err := TradeWorldStore.SetPortPercents(ctx, serverId, portNo, map[cms.FGoodsNo]float64{goodsNo: 199.99}); err != nil {
		t.Fatalf("seed: %v", err)
	}
	got, err := TradeWorldStore.ApplyImpact(ctx, serverId, port, goods, 100, +1, 199, 1000)
	if err != nil {
		t.Fatalf("ApplyImpact: %v", err)
	}
	if got != 200 {
		t.Fatalf("clamp to upper band: want 200, got %v", got)
	}
}

// TestApplyImpact_NoOpOnInvalidBand — an unset/inverted CMS band is a no-op (no panic, no
// write), mirroring the mean-reversion cycle's band guard.
func TestApplyImpact_NoOpOnInvalidBand(t *testing.T) {
	defer wredis.UseInMemoryHashBackendForTest()()
	prev := cvar.Var()
	cvar.SetVar(tImpactCvar())
	defer cvar.SetVar(prev)
	ctx := context.Background()

	const serverId cms.FServerId = 1
	const portNo cms.FPortNo = 990401
	const goodsNo cms.FGoodsNo = 990402
	port := &cms.FPortRow{No: portNo, TradePower: 50}
	// Inverted band (upper < lower) — skip.
	goods := &cms.FGoodsRow{No: goodsNo, IsTradable: true, BasePrice: 1000,
		LowerLimitPricePercent: 200, UpperLimitPricePercent: 50}

	if _, err := TradeWorldStore.ApplyImpact(ctx, serverId, port, goods, 100, +1, 100, 1000); err != nil {
		t.Fatalf("ApplyImpact invalid band: %v", err)
	}
	// Nothing written ⇒ still the default.
	if raw := TradeWorldStore.GetPercentRaw(ctx, serverId, portNo, goodsNo); raw != 100 {
		t.Fatalf("invalid band wrote a value: %v", raw)
	}
}

// measureBuyImpactDelta applies ONE buy impact to a FRESH (port, goods) field (start 100,
// band [50,200], side +1) and returns the resulting move (newPercent − 100). Each call MUST
// use a distinct goodsNo so the in-memory hash field starts absent (→ default 100) and the
// deltas are independent (the Lua accumulates, so reusing a field would compound). The band
// is wide and the trades are small, so the move is never edge-damped or clamped here.
func measureBuyImpactDelta(t *testing.T, ctx context.Context, serverId cms.FServerId,
	port *cms.FPortRow, goodsNo cms.FGoodsNo, basePrice, count, ccu int32) float64 {
	t.Helper()
	goods := &cms.FGoodsRow{
		No: goodsNo, IsTradable: true, BasePrice: basePrice,
		LowerLimitPricePercent: 50, UpperLimitPricePercent: 200,
	}
	np, err := TradeWorldStore.ApplyImpact(ctx, serverId, port, goods, count, +1, 100, ccu)
	if err != nil {
		t.Fatalf("ApplyImpact(goods %d): %v", int(goodsNo), err)
	}
	return np - 100
}

// TestImpactDevBp_CcuFactorEffect — impactDevBp (the magnitude divisor) rises with the CCU
// factor (a busier server stabilizes more) and equals the pivot S at ccuFactor == S with
// stability 0. Pure-function check (no Redis).
func TestImpactDevBp_CcuFactorEffect(t *testing.T) {
	const devSpreadBp, weightBp int32 = 30000, 7000
	// stability 0 ⇒ devBp == S; impactDevBp == S + (ccuFactor−S)*weight/S.
	if got := impactDevBp(0, 10000, devSpreadBp, weightBp); got != 10000 {
		t.Fatalf("ccuFactor ×1.0, stability 0: want 10000, got %d", got)
	}
	lo := impactDevBp(0, 5000, devSpreadBp, weightBp)  // 10000 + (5000-10000)*7000/10000 = 6500
	hi := impactDevBp(0, 20000, devSpreadBp, weightBp) // 10000 + (20000-10000)*7000/10000 = 17000
	if lo != 6500 {
		t.Fatalf("ccuFactor 5000: want 6500, got %d", lo)
	}
	if hi != 17000 {
		t.Fatalf("ccuFactor 20000: want 17000, got %d", hi)
	}
	if !(lo < 10000 && 10000 < hi) {
		t.Fatalf("impactDevBp not monotonic in ccuFactor: %d < 10000 < %d", lo, hi)
	}
}

// TestImpactCoreMagNotional_Scaling — the notional core scales LINEARLY with count and
// basePrice and INVERSELY with impactDevBp; count<=0 is 0.
func TestImpactCoreMagNotional_Scaling(t *testing.T) {
	const volBp, coinDepth int32 = 10000, 100000
	base := impactCoreMagNotional(100, 1000, 10000, volBp, coinDepth) // 1.0
	if math.Abs(base-1.0) > 1e-9 {
		t.Fatalf("canonical coreMag: want 1.0, got %v", base)
	}
	if got := impactCoreMagNotional(200, 1000, 10000, volBp, coinDepth); math.Abs(got-2*base) > 1e-9 {
		t.Fatalf("2x count: want %v, got %v", 2*base, got)
	}
	if got := impactCoreMagNotional(100, 2000, 10000, volBp, coinDepth); math.Abs(got-2*base) > 1e-9 {
		t.Fatalf("2x basePrice: want %v, got %v", 2*base, got)
	}
	if got := impactCoreMagNotional(100, 1000, 20000, volBp, coinDepth); math.Abs(got-base/2) > 1e-9 {
		t.Fatalf("2x impactDevBp: want %v, got %v", base/2, got)
	}
	if got := impactCoreMagNotional(0, 1000, 10000, volBp, coinDepth); got != 0 {
		t.Fatalf("count 0: want 0, got %v", got)
	}
}

// TestApplyImpact_DevelopedPortMovesLess — a higher Port.TradePower (more developed ⇒ higher
// stability ⇒ higher impactDevBp) yields a SMALLER per-trade 시세 move for the same trade.
// commerce defaults to level 1 (no seed), so TradePower is the sole stability driver here.
func TestApplyImpact_DevelopedPortMovesLess(t *testing.T) {
	defer wredis.UseInMemoryHashBackendForTest()()
	prev := cvar.Var()
	cvar.SetVar(tImpactCvar())
	defer cvar.SetVar(prev)
	ctx := context.Background()
	const serverId cms.FServerId = 1

	weakPort := &cms.FPortRow{No: 991001, TradePower: 1}     // stability 0
	strongPort := &cms.FPortRow{No: 991002, TradePower: 100} // stability high

	weak := measureBuyImpactDelta(t, ctx, serverId, weakPort, 991010, 1000, 100, 1000)
	strong := measureBuyImpactDelta(t, ctx, serverId, strongPort, 991011, 1000, 100, 1000)
	if !(strong < weak) {
		t.Fatalf("developed port should move less: weak(TP1)=%v, strong(TP100)=%v", weak, strong)
	}
	if weak <= 0 || strong <= 0 {
		t.Fatalf("both deltas must be positive: weak=%v strong=%v", weak, strong)
	}
}

// TestApplyImpact_HighCommerceMovesLess — a higher commerce level (seeded in the commerce
// Redis hash) raises stability and thus shrinks the per-trade move, even at TradePower 1.
// This is the phase-6 writer's future input; the test seeds it directly to prove the impact
// reads the LIVE commerce level (not a hardcoded lv1 assumption).
func TestApplyImpact_HighCommerceMovesLess(t *testing.T) {
	defer wredis.UseInMemoryHashBackendForTest()()
	prev := cvar.Var()
	cvar.SetVar(tImpactCvar())
	defer cvar.SetVar(prev)
	ctx := context.Background()
	const serverId cms.FServerId = 1

	lowPort := &cms.FPortRow{No: 991101, TradePower: 1}  // commerce defaults to 1
	highPort := &cms.FPortRow{No: 991102, TradePower: 1} // commerce seeded to 10 below
	if err := wredis.HSet(ctx, townCommerceKey(serverId, highPort.No), "level", "10"); err != nil {
		t.Fatalf("seed commerce: %v", err)
	}

	low := measureBuyImpactDelta(t, ctx, serverId, lowPort, 991110, 1000, 100, 1000)
	high := measureBuyImpactDelta(t, ctx, serverId, highPort, 991111, 1000, 100, 1000)
	if !(high < low) {
		t.Fatalf("high-commerce port should move less: lv1=%v, lv10=%v", low, high)
	}
}

// TestApplyImpact_CcuStabilizes — a higher server CCU raises the CCU factor → higher
// impactDevBp → SMALLER per-trade move; the factor saturates at the cvar min/max so CCU
// values past the clamp produce IDENTICAL moves (proving the clamp is honored).
func TestApplyImpact_CcuStabilizes(t *testing.T) {
	defer wredis.UseInMemoryHashBackendForTest()()
	prev := cvar.Var()
	cvar.SetVar(tImpactCvar())
	defer cvar.SetVar(prev)
	ctx := context.Background()
	const serverId cms.FServerId = 1
	port := &cms.FPortRow{No: 991201, TradePower: 1} // stability 0 so CCU is the sole driver

	dLowCcu := measureBuyImpactDelta(t, ctx, serverId, port, 991210, 1000, 100, 500)   // factor floor 5000
	dBase := measureBuyImpactDelta(t, ctx, serverId, port, 991211, 1000, 100, 1000)    // factor 10000
	dHighCcu := measureBuyImpactDelta(t, ctx, serverId, port, 991212, 1000, 100, 1500) // factor 15000
	if !(dHighCcu < dBase && dBase < dLowCcu) {
		t.Fatalf("higher CCU should move less: ccu500=%v ccu1000=%v ccu1500=%v", dLowCcu, dBase, dHighCcu)
	}

	// Min clamp: ccu 1 and ccu 500 both hit ccuMinFactorBp (5000) ⇒ identical move.
	dCcu1 := measureBuyImpactDelta(t, ctx, serverId, port, 991213, 1000, 100, 1)
	if math.Abs(dCcu1-dLowCcu) > 1e-9 {
		t.Fatalf("ccu min clamp: ccu1=%v should equal ccu500=%v", dCcu1, dLowCcu)
	}
	// Max clamp: ccu 2000 and ccu 99999 both hit ccuMaxFactorBp (20000) ⇒ identical move.
	dCcu2000 := measureBuyImpactDelta(t, ctx, serverId, port, 991214, 1000, 100, 2000)
	dCcuHuge := measureBuyImpactDelta(t, ctx, serverId, port, 991215, 1000, 100, 99999)
	if math.Abs(dCcu2000-dCcuHuge) > 1e-9 {
		t.Fatalf("ccu max clamp: ccu2000=%v should equal ccu99999=%v", dCcu2000, dCcuHuge)
	}
}

// TestApplyImpact_SublinearInCount — the log shape makes the move grow SUBLINEARLY in count:
// doubling the quantity adds LESS than double the 시세 move (so a whale trade can't spike it).
func TestApplyImpact_SublinearInCount(t *testing.T) {
	defer wredis.UseInMemoryHashBackendForTest()()
	prev := cvar.Var()
	cvar.SetVar(tImpactCvar())
	defer cvar.SetVar(prev)
	ctx := context.Background()
	const serverId cms.FServerId = 1
	port := &cms.FPortRow{No: 991301, TradePower: 1}

	d1 := measureBuyImpactDelta(t, ctx, serverId, port, 991310, 1000, 50, 1000)
	d2 := measureBuyImpactDelta(t, ctx, serverId, port, 991311, 1000, 100, 1000)
	if !(d2 > d1) {
		t.Fatalf("more quantity should move more: q50=%v q100=%v", d1, d2)
	}
	if !(d2 < 2*d1) {
		t.Fatalf("log shape must be sublinear: q100=%v should be < 2×q50=%v", d2, 2*d1)
	}
}

// TestApplyImpact_EdgeDampAndClamp — near the upper band edge the move is edge-damped
// (scaled by room/edgeStart) and can never push past the band; a buy seeded just under the
// ceiling lands exactly on it.
func TestApplyImpact_EdgeDampAndClamp(t *testing.T) {
	defer wredis.UseInMemoryHashBackendForTest()()
	prev := cvar.Var()
	cvar.SetVar(tImpactCvar())
	defer cvar.SetVar(prev)
	ctx := context.Background()
	const serverId cms.FServerId = 1
	const portNo cms.FPortNo = 991401
	port := &cms.FPortRow{No: portNo, TradePower: 1}
	goods := &cms.FGoodsRow{No: 991410, IsTradable: true, BasePrice: 1000,
		LowerLimitPricePercent: 50, UpperLimitPricePercent: 200}

	// Far from the edge (p=100, room 100 ≥ edgeStart 20): full, undamped move.
	full, _ := TradeWorldStore.ApplyImpact(ctx, serverId, port, goods, 100, +1, 100, 1000)
	fullDelta := full - 100

	// Near the edge (percentAtGate 195, room 5 < edgeStart 20): damped to fullDelta*5/20.
	// Use a fresh goods so the field starts at default; seed it to 195 first.
	goods2 := &cms.FGoodsRow{No: 991411, IsTradable: true, BasePrice: 1000,
		LowerLimitPricePercent: 50, UpperLimitPricePercent: 200}
	if err := TradeWorldStore.SetPortPercents(ctx, serverId, portNo, map[cms.FGoodsNo]float64{goods2.No: 195}); err != nil {
		t.Fatalf("seed 195: %v", err)
	}
	nearNew, _ := TradeWorldStore.ApplyImpact(ctx, serverId, port, goods2, 100, +1, 195, 1000)
	nearDelta := nearNew - 195
	wantNear := fullDelta * 5 / 20
	if math.Abs(nearDelta-wantNear) > 1e-9 {
		t.Fatalf("edge damp: want %v (full %v × 5/20), got %v", wantNear, fullDelta, nearDelta)
	}

	// Clamp: seed just under the ceiling; a buy lands exactly on the upper band, never past.
	goods3 := &cms.FGoodsRow{No: 991412, IsTradable: true, BasePrice: 1000,
		LowerLimitPricePercent: 50, UpperLimitPricePercent: 200}
	if err := TradeWorldStore.SetPortPercents(ctx, serverId, portNo, map[cms.FGoodsNo]float64{goods3.No: 199.99}); err != nil {
		t.Fatalf("seed 199.99: %v", err)
	}
	clamped, _ := TradeWorldStore.ApplyImpact(ctx, serverId, port, goods3, 100, +1, 199, 1000)
	if clamped != 200 {
		t.Fatalf("clamp to upper band: want 200, got %v", clamped)
	}
}
