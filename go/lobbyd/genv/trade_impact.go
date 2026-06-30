package genv

import (
	"context"
	"math"
	"strconv"

	"fs1/cms"
	"fs1/common/wredis"
	"fs1/cvar"
)

// Trade 시세 — the 거래량 즉시 반영(trade impact, phase 4) writer + the SHARED 발전도/동접
// (stability / ccuFactor) math both trade-percent subsystems use.
//
// WHY THIS LIVES IN genv: ComputeStability/ComputeCcuFactor are needed by BOTH the
// realmd hourly mean-reversion cron (realmd/schedule) AND lobbyd's per-trade impact
// (route/trade applies it inline). realmd/schedule already imports genv (it drives
// genv.TradeWorldStore), and route/trade imports genv too, so genv is the one package below
// both consumers — hosting the shared pure math here lets each reuse it with no import
// cycle and no duplicated formula. realmd/schedule keeps thin forwarders for its phase-2
// call sites (price_percent_mean_reversion.go).
//
// The C# twin of this pure pipeline is FS1 TradeImpactCalculator.cs (the ungated calculator beside
// TradePriceCalculator — prose-mirrored, NOT serverparity-anchor-linked, the same convention the
// price math uses); its 발전도/동접 funcs mirror FS1 TradePricePercentMeanReversion.ComputeStability/
// ComputeCcuFactor. The ENFORCED parity anchors for the apply are the route pair
// (route/trade/{buy,sell}.go ↔ LocalTradeBackend.cs) the impact call rides on both sides.
//
// PARITY NOTE: the integer bp coefficients (stability, devBp, ccuFactor, impactDevBp) use
// truncate-toward-zero integer division — bit-identical across Go and C#. The magnitude
// (coreMag/shape/damp) is float64 and uses ln() — transcendental, NOT bit-identical across
// runtimes. That is fine: impact is applied on the AUTHORITY only (go applies its own,
// localbackend its own — independent worlds; the client never recomputes the delta, it
// receives the rounded percent), so only the formula SHAPE is parity-relevant, never the
// produced values (same as the mean reversion).

// impactScale is the fixed-point pivot S (= ×1.0) for all bp coefficients (10000 == 1.0).
const impactScale int64 = 10000

// ComputeStability maps a port's commerce level (C, 1..10) and Port.TradePower (T, 1..100)
// to a 0..1000 stability score: higher = a more developed port whose 시세 both recovers
// toward 100 FASTER (mean reversion) and moves LESS per trade (impact, via a larger
// impactDevBp). linear = weighted average of the two normalized axes; synergy = their
// product (rewards ports strong on BOTH); stability = weighted blend of linear + synergy.
// All weights are the phase-2 tradePricePercent cvar (commerceWeight/tradePowerWeight,
// synLinWeight/synSynWeight) — shared by the mean reversion and the impact.
func ComputeStability(commerceLevel, tradePower, commerceWeight, tradePowerWeight, synLinWeight, synSynWeight int32) int32 {
	cNorm := clampI32((commerceLevel-1)*1000/9, 0, 1000) // C in [1,10] -> [0,1000]
	tNorm := clampI32((tradePower-1)*1000/99, 0, 1000)   // T in [1,100] -> [0,1000]

	linWeightSum := commerceWeight + tradePowerWeight
	if linWeightSum == 0 {
		linWeightSum = 1 // defensive: a 0/0 cvar must not divide-by-zero
	}
	linear := (commerceWeight*cNorm + tradePowerWeight*tNorm) / linWeightSum

	synergy := cNorm * tNorm / 1000

	synWeightSum := synLinWeight + synSynWeight
	if synWeightSum == 0 {
		synWeightSum = 1
	}
	return (synLinWeight*linear + synSynWeight*synergy) / synWeightSum
}

// ComputeCcuFactor maps the server's current CCU to a basis-point multiplier (10000 ==
// ×1.0 at ccuBase), sloped by ccuSlopeBp per unit of relative CCU deviation, clamped to
// [ccuMinFactorBp, ccuMaxFactorBp]. Shared by the mean reversion (scales the recovery
// push) and the impact (scales impactDevBp — a busier server absorbs trades, so a higher
// CCU yields a larger impactDevBp and thus a SMALLER per-trade move). localbackend is
// single-player so it passes CCU == ccuBase ⇒ exactly 10000 (×1.0).
func ComputeCcuFactor(ccu, ccuBase, ccuSlopeBp, ccuMinFactorBp, ccuMaxFactorBp int32) int32 {
	base := int64(ccuBase)
	if base == 0 {
		base = 1 // defensive divide-by-zero guard (cvar misconfig)
	}
	// int64 intermediate: (ccu-ccuBase)*ccuSlopeBp overflows int32 at a per-server CCU of
	// ~215k (with ccuSlopeBp 10000). The factor saturates at ccuMaxFactorBp far below that,
	// so this only matters for a hypothetical very-popular server — but widen so an extreme
	// population can never wrap the intermediate to a wrong (lower) factor.
	factor := int64(10000) + int64(ccu-ccuBase)*int64(ccuSlopeBp)/base
	if factor < int64(ccuMinFactorBp) {
		return ccuMinFactorBp
	}
	if factor > int64(ccuMaxFactorBp) {
		return ccuMaxFactorBp
	}
	return int32(factor)
}

// impactDevBp is the 발전도 × 동접 stabilization coefficient (bp) the impact magnitude
// divides by — a more developed / busier port has a LARGER value and thus a smaller
// per-trade move. Mirror of trade_impact.html devBpOf + impactDevBpOf(weight):
//
//	devBp       = S + stability*devSpreadBp/1000
//	raw         = devBp*ccuFactor/S
//	impactDevBp = S + (raw-S)*devImpactWeightBp/S      # weight 완화 (10000 == 완화없음)
//
// int64 truncate-toward-zero throughout (matches the HTML idiv = Math.trunc and the C#
// long math) so the coefficient is bit-identical across runtimes.
func impactDevBp(stability, ccuFactor, devSpreadBp, devImpactWeightBp int32) int32 {
	devBp := impactScale + int64(stability)*int64(devSpreadBp)/1000
	raw := devBp * int64(ccuFactor) / impactScale
	return int32(impactScale + (raw-impactScale)*int64(devImpactWeightBp)/impactScale)
}

// impactCoreMagNotional is the 거래대금(notional) core magnitude in %p (the raw, pre-shape,
// pre-damp positive move size) — mirror of trade_impact.html coreMagOf('notional'):
//
//	coreMag = count*basePrice*volBp / (coinDepth*impactDevBp)
//
// float64 (NOT rounded) so a sub-1%p move accumulates into the stored double instead of
// truncating to 0. Left-associative product then one divide, matching the JS expression.
func impactCoreMagNotional(count, basePrice, impactDevBp, volBp, coinDepth int32) float64 {
	if count <= 0 {
		return 0
	}
	return float64(count) * float64(basePrice) * float64(volBp) / (float64(coinDepth) * float64(impactDevBp))
}

// impactShapeLog applies the 로그(log) 거래량 곡선 to the core magnitude — mirror of
// trade_impact.html shapeMag('log'): sc = max(1e-6, shapeScale); shaped = sc*ln(1 + m/sc).
// Below shapeScale it is ~linear; above it the move grows only logarithmically so a huge
// single trade cannot spike the 시세 proportionally.
func impactShapeLog(coreMag float64, shapeScale int32) float64 {
	if coreMag <= 0 {
		return 0
	}
	sc := math.Max(1e-6, float64(shapeScale))
	return sc * math.Log(1+coreMag/sc)
}

// impactDampEdge applies the 밴드 가장자리(edge) 위치 감쇠 + room clamp — mirror of
// trade_impact.html dampMag('edge'): room = side>0 ? upper-p : p-lower; if room<=0 no move;
// when the remaining room is under edgeStart the move is scaled down proportionally; the
// final move is clamped to room so one trade can never overshoot the band edge. p is the
// 시세 percent at apply time (the gate-read int is precise enough for the room/edge calc).
func impactDampEdge(shaped, p float64, side, lower, upper, edgeStart int32) float64 {
	var room float64
	if side > 0 {
		room = float64(upper) - p
	} else {
		room = p - float64(lower)
	}
	if room <= 0 {
		return 0
	}
	mag := shaped
	if room < float64(edgeStart) {
		mag = shaped * room / float64(edgeStart)
	}
	if mag > room {
		mag = room
	}
	return mag
}

// ApplyImpact moves one (port, goods) 시세 percent by ONE trade's 거래량 즉시 반영 (phase 4)
// and returns the new percent. A buy (side +1) raises the 시세, a sell (side -1) lowers it,
// proportional to `count` through the pipeline above (stability → impactDevBp → notional
// core → log shape → edge damp), accumulated as a DOUBLE into the stored percent.
//
// ATOMICITY: lobbyd is the SECOND writer of tradePricePercents (the realmd mean-reversion
// cron is the first), so the read→add→clamp→write runs as ONE atomic Lua step
// (wredis.HAccumulateClampFloat) — the delta is computed here in Go and the script only
// accumulates+clamps, so the formula lives in exactly one place. Called BEST-EFFORT
// post-commit by the buy/sell handlers (a failure only skips the 시세 move; the trade's
// gold/cargo already committed), mirroring the post-commit AddBought.
//
// `percentAtGate` is the percent the handler already read for pricing (reused for the
// edge-damp room so no second read is needed); `ccu` is the live server CCU the handler
// supplies (server.GetCcu — genv may not import the L5 social layer). A nil cvar snapshot,
// an unknown port/goods, a non-positive count, or an unset/inverted band is a no-op.
func (this *FTradeWorldStore) ApplyImpact(ctx context.Context, serverId cms.FServerId, port *cms.FPortRow, goods *cms.FGoodsRow, count, side, percentAtGate, ccu int32) (float64, error) {
	if port == nil || goods == nil || count <= 0 || side == 0 {
		return 0, nil
	}
	lower := goods.LowerLimitPricePercent
	upper := goods.UpperLimitPricePercent
	// Misconfigured/zero band guard (mirror the mean-reversion cycle): an unset/inverted
	// band has no meaningful 시세 movement — skip rather than write a nonsense value.
	if lower <= 0 || upper < lower {
		return 0, nil
	}
	cv := cvar.Var()
	if cv == nil {
		return 0, nil // cvar.Load not called (e.g. a unit test without config) — no-op.
	}
	tp := cv.TradePricePercent
	ti := cv.TradePricePercent.Impact

	commerce := TownWorldStore.GetCommerce(ctx, serverId, port.No) // commerce re-homed to the town domain (town.go)
	stability := ComputeStability(commerce.Level, port.TradePower,
		int32(tp.CommerceWeight), int32(tp.TradePowerWeight), int32(tp.SynLinWeight), int32(tp.SynSynWeight))
	ccuFactor := ComputeCcuFactor(ccu,
		int32(tp.CcuBase), int32(tp.CcuSlopeBp), int32(tp.CcuMinFactorBp), int32(tp.CcuMaxFactorBp))
	idb := impactDevBp(stability, ccuFactor, int32(ti.DevSpreadBp), int32(ti.DevImpactWeightBp))

	core := impactShapeLog(
		impactCoreMagNotional(count, goods.BasePrice, idb, int32(ti.VolBp), int32(ti.CoinDepth)),
		int32(ti.ShapeScale))
	mag := impactDampEdge(core, float64(percentAtGate), side, lower, upper, int32(ti.EdgeStartPercent))

	// 교역 이벤트(phase 5) impact 보정 — applies ONLY to a NOT-in-market goods (buy is market-restricted
	// at the handler, so a not-in-market goods is reachable only via SELL). Shortage → skip the 시세
	// move entirely (selling a 품귀 goods the port doesn't stock has no price effect); Glut → over-apply
	// by the cvar bp multiplier (과잉 비시장 매도 과적용). in-market goods are UNCHANGED here — impact is a 시세
	// move, and the in-market Shortage↓ / Glut↑ effect is the buyableCount stock change in
	// applyEventBuyableMod (trade_bought.go), NOT a 시세 move.
	// S5 (timescale): while the event is active the mean-reversion override re-rolls this 시세 into the
	// event band every tick, so this impact effect persists at most until the next tick (≤10 min). It
	// is NOT pointless — it is the immediate inter-tick feedback (directionally consistent: the Glut
	// band 60–90 and a sell both push the price down); do not delete it as "washed".
	if _, inMarket := homeMarketRow(port.No, goods.ItemNo); !inMarket {
		switch this.GetEvent(ctx, serverId, port.No, goods.No) {
		case cms.TradeEventTypeShortage:
			return float64(percentAtGate), nil // 품귀 + 비시장: 시세 변화 없음 (skip the atomic write)
		case cms.TradeEventTypeGlut:
			// over-apply: scale mag by the cvar bp multiplier (20000 == ×2.0). The band clamp in
			// HAccumulateClampFloat still applies, so this fills the remaining room faster, never
			// overshoots the band edge.
			mag = mag * float64(tp.Schedule.TradeEvent.Glut.ImpactMultBp) / float64(impactScale)
		}
	}

	if mag <= 0 {
		// No room / zero magnitude — nothing to move; skip the atomic write entirely.
		return float64(percentAtGate), nil
	}

	delta := float64(side) * mag
	return wredis.HAccumulateClampFloat(ctx, tradePricePercentsKey(serverId, port.No),
		strconv.Itoa(int(goods.No)), delta, float64(lower), float64(upper), float64(defaultPricePercent))
}
