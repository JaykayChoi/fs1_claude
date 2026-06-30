package genv

// DB-free, Redis-free unit tests for the trade price seam (FTradeWorldStore). The genv
// test TestMain does NOT call cms.Init, so these tests SEED the cms package tables
// (Goods/Port/MarketByPortItem/GoodsIndexByNo) directly with a tiny synthetic
// graph and restore them afterward. The 시세 percent defaults to 100 unless a test
// installs the in-memory wredis hash backend.

import (
	"context"
	"strconv"
	"testing"

	"fs1/cms"
	"fs1/common/wredis"
)

// Synthetic CMS ids well outside any real CMS range so seeding cannot collide.
const (
	tServerId  cms.FServerId = 1
	tPortHome  cms.FPortNo   = 880001 // a market (home) port for tItemA
	tPortAway  cms.FPortNo   = 880002 // a port WITHOUT tItemA in its market
	tItemA     cms.FItemNo   = 880010
	tGoodsA    cms.FGoodsNo  = 880100
	tGoodsB    cms.FGoodsNo  = 880101 // second goods of tItemA (1:N)
)

// seedTradeCms installs a synthetic CMS graph into the cms package globals and
// returns a restore func. The graph: item tItemA → goods {tGoodsA, tGoodsB};
// tPortHome's market offers tItemA at buyPricePercent; tPortAway has no market.
// SellPricePercents for tPortHome is a dense matrix row indexed by GoodsIndexByNo.
func seedTradeCms(t *testing.T, basePriceA, buyPricePercent, sellPercentA int32) (restore func()) {
	t.Helper()

	gA := &cms.FGoodsRow{No: tGoodsA, ItemNo: tItemA, IsTradable: true, BasePrice: basePriceA}
	gB := &cms.FGoodsRow{No: tGoodsB, ItemNo: tItemA, IsTradable: true, BasePrice: basePriceA}
	item := &cms.FItemRow{No: tItemA, GoodsNoRows: []*cms.FGoodsRow{gA, gB}}
	gA.ItemNoRow = item
	gB.ItemNoRow = item

	market := &cms.FMarketRow{No: 880020, PortNo: tPortHome, ItemNo: tItemA, BuyPricePercent: buyPricePercent, ItemNoRow: item}

	// GoodsArr positions: tGoodsA at index 0, tGoodsB at index 1. SellPricePercents
	// must be a dense row long enough to cover both indices.
	homePort := &cms.FPortRow{No: tPortHome, SellPricePercents: []int32{sellPercentA, 100}}
	awayPort := &cms.FPortRow{No: tPortAway, SellPricePercents: []int32{sellPercentA, 100}}

	// Snapshot prior state.
	prevGoodsArr := cms.GoodsArr
	prevGoodsA := cms.Goods[tGoodsA]
	prevGoodsB := cms.Goods[tGoodsB]
	prevItem := cms.Item[tItemA]
	prevPortHome := cms.Port[tPortHome]
	prevPortAway := cms.Port[tPortAway]
	prevMarketByPort := cms.MarketByPortItem
	prevGoodsIdx := cms.GoodsIndexByNo

	cms.GoodsArr = cms.FGoodsArr{gA, gB}
	cms.Goods[tGoodsA] = gA
	cms.Goods[tGoodsB] = gB
	cms.Item[tItemA] = item
	cms.Port[tPortHome] = homePort
	cms.Port[tPortAway] = awayPort
	cms.MarketByPortItem = map[cms.FPortNo]map[cms.FItemNo]*cms.FMarketRow{
		tPortHome: {tItemA: market},
	}
	cms.GoodsIndexByNo = map[cms.FGoodsNo]int{tGoodsA: 0, tGoodsB: 1}

	return func() {
		cms.GoodsArr = prevGoodsArr
		restoreGoods(tGoodsA, prevGoodsA)
		restoreGoods(tGoodsB, prevGoodsB)
		restoreItem(tItemA, prevItem)
		restorePort(tPortHome, prevPortHome)
		restorePort(tPortAway, prevPortAway)
		cms.MarketByPortItem = prevMarketByPort
		cms.GoodsIndexByNo = prevGoodsIdx
	}
}

func restoreGoods(no cms.FGoodsNo, prev *cms.FGoodsRow) {
	if prev == nil {
		delete(cms.Goods, no)
	} else {
		cms.Goods[no] = prev
	}
}

func restoreItem(no cms.FItemNo, prev *cms.FItemRow) {
	if prev == nil {
		delete(cms.Item, no)
	} else {
		cms.Item[no] = prev
	}
}

func restorePort(no cms.FPortNo, prev *cms.FPortRow) {
	if prev == nil {
		delete(cms.Port, no)
	} else {
		cms.Port[no] = prev
	}
}

// TestGetBuyPrice_BasePriceWhenAllHundred — percent=100 & BuyPricePercent=100 ⇒
// buyPrice == BasePrice (no rounding, no overflow).
func TestGetBuyPrice_BasePriceWhenAllHundred(t *testing.T) {
	defer seedTradeCms(t, 1234, 100, 100)()
	got := TradeWorldStore.GetBuyPrice(context.Background(), tServerId, tPortHome, tGoodsA)
	if got != 1234 {
		t.Fatalf("buyPrice all-100: want 1234, got %d", got)
	}
}

// TestGetBuyPrice_PerPortModifier — 80 vs 130 ⇒ ceil(BasePrice×0.8) vs ceil(×1.3).
func TestGetBuyPrice_PerPortModifier(t *testing.T) {
	// BasePrice 100, BuyPricePercent 80 ⇒ ceil(100*100*80/10000) = ceil(80) = 80.
	restore := seedTradeCms(t, 100, 80, 100)
	if got := TradeWorldStore.GetBuyPrice(context.Background(), tServerId, tPortHome, tGoodsA); got != 80 {
		t.Fatalf("buyPrice 80%%: want 80, got %d", got)
	}
	restore()

	// BasePrice 100, BuyPricePercent 130 ⇒ ceil(100*100*130/10000) = ceil(130) = 130.
	defer seedTradeCms(t, 100, 130, 100)()
	if got := TradeWorldStore.GetBuyPrice(context.Background(), tServerId, tPortHome, tGoodsA); got != 130 {
		t.Fatalf("buyPrice 130%%: want 130, got %d", got)
	}
}

// TestGetBuyPrice_CeilRounding — a fractional buy price rounds UP.
func TestGetBuyPrice_CeilRounding(t *testing.T) {
	// BasePrice 3, BuyPricePercent 50 ⇒ 3*100*50/10000 = 15000/10000 = 1.5 ⇒ ceil = 2.
	defer seedTradeCms(t, 3, 50, 100)()
	if got := TradeWorldStore.GetBuyPrice(context.Background(), tServerId, tPortHome, tGoodsA); got != 2 {
		t.Fatalf("buyPrice ceil(1.5): want 2, got %d", got)
	}
}

// TestGetSellPrice_FloorRounding — a fractional sell price rounds DOWN (at a
// non-home port so no buyback distorts the floor under test).
func TestGetSellPrice_FloorRounding(t *testing.T) {
	// BasePrice 3, SellPricePercent 50, away (no buyback) ⇒ 3*100*50/10000 = 1.5 ⇒ floor = 1.
	defer seedTradeCms(t, 3, 100, 50)()
	if got := TradeWorldStore.GetSellPrice(context.Background(), tServerId, tPortAway, tGoodsA); got != 1 {
		t.Fatalf("sellPrice floor(1.5): want 1, got %d", got)
	}
}

// TestGetSellPrice_BuybackAtHomePort — at the goods' home port the sell price is
// ×TradeLocalGoodsBuybackPermille/1000 (×0.5); away there is no buyback.
func TestGetSellPrice_BuybackAtHomePort(t *testing.T) {
	defer seedTradeCms(t, 1000, 100, 100)()
	ctx := context.Background()

	// Away: floor(1000*100*100/10000) = 1000, no buyback.
	if got := TradeWorldStore.GetSellPrice(ctx, tServerId, tPortAway, tGoodsA); got != 1000 {
		t.Fatalf("sellPrice away: want 1000, got %d", got)
	}
	// Home: 1000 × 500/1000 = 500.
	wantHome := int32(1000 * cms.TradeLocalGoodsBuybackPermille / 1000)
	if got := TradeWorldStore.GetSellPrice(ctx, tServerId, tPortHome, tGoodsA); got != wantHome {
		t.Fatalf("sellPrice home (buyback): want %d, got %d", wantHome, got)
	}
}

// TestGetSellPrice_PerPortMatrix — different SellPricePercents ⇒ different sell
// prices, PLUS the clamp-then-buyback case: a home port with an OUT-OF-RANGE
// index clamps the percent to 100 BEFORE applying the buyback.
func TestGetSellPrice_PerPortMatrix(t *testing.T) {
	ctx := context.Background()

	// Distinct percents away (no buyback): 70 vs 120.
	restore := seedTradeCms(t, 100, 100, 70)
	if got := TradeWorldStore.GetSellPrice(ctx, tServerId, tPortAway, tGoodsA); got != 70 {
		t.Fatalf("sellPrice 70%%: want 70, got %d", got)
	}
	restore()
	restore = seedTradeCms(t, 100, 100, 120)
	if got := TradeWorldStore.GetSellPrice(ctx, tServerId, tPortAway, tGoodsA); got != 120 {
		t.Fatalf("sellPrice 120%%: want 120, got %d", got)
	}
	restore()

	// Clamp-then-buyback: home port whose SellPricePercents is TOO SHORT to index
	// tGoodsB (index 1) ⇒ clamp to 100, THEN buyback. BasePrice 1000 ⇒
	// floor(1000*100*100/10000) = 1000, × 500/1000 = 500.
	defer seedTradeCms(t, 1000, 100, 100)()
	// Shrink the home port's matrix to length 1 so tGoodsB (idx 1) is out of range.
	cms.Port[tPortHome].SellPricePercents = []int32{999} // idx 0 only; idx 1 OOR
	wantClamped := int32(1000 * cms.TradeLocalGoodsBuybackPermille / 1000)
	if got := TradeWorldStore.GetSellPrice(ctx, tServerId, tPortHome, tGoodsB); got != wantClamped {
		t.Fatalf("sellPrice clamp-then-buyback: want %d (clamp⇒100 then ×0.5), got %d", wantClamped, got)
	}
}

// TestGetPercent_AbsentDefaultsTo100 — an absent hash field (in-memory backend
// installed but empty) ⇒ 100.
func TestGetPercent_AbsentDefaultsTo100(t *testing.T) {
	defer wredis.UseInMemoryHashBackendForTest()()
	if got := TradeWorldStore.GetPercent(context.Background(), tServerId, tPortHome, tGoodsA); got != 100 {
		t.Fatalf("absent percent: want 100, got %d", got)
	}
}

// TestGetPercent_NilClientDefaultsTo100 — no backend installed and wredis.Init not
// called (Client() == nil) ⇒ 100.
func TestGetPercent_NilClientDefaultsTo100(t *testing.T) {
	if wredis.Client() != nil {
		t.Skip("a real wredis client is initialized in this env; nil-client path not exercised")
	}
	if got := TradeWorldStore.GetPercent(context.Background(), tServerId, tPortHome, tGoodsA); got != 100 {
		t.Fatalf("nil-client percent: want 100, got %d", got)
	}
}

// TestGetPercent_WriteThenRead_RoundTrip — write a non-100 field with the FROZEN
// encoding (key=tradePricePercents:{serverId}:{portNo}, field=<goodsNo decimal>,
// value=<percent decimal>) and read it back through the seam ⇒ that value. This
// exercises the encoding contract in phase 1 (the go mirror of the localbackend
// round-trip).
func TestGetPercent_WriteThenRead_RoundTrip(t *testing.T) {
	defer wredis.UseInMemoryHashBackendForTest()()
	ctx := context.Background()

	key := tradePricePercentsKey(tServerId, tPortHome)
	field := strconv.Itoa(int(tGoodsA))
	if err := wredis.HSet(ctx, key, field, "137"); err != nil {
		t.Fatalf("HSet round-trip: %v", err)
	}

	if got := TradeWorldStore.GetPercent(ctx, tServerId, tPortHome, tGoodsA); got != 137 {
		t.Fatalf("round-trip percent: want 137, got %d", got)
	}
	// A goods NOT written still defaults to 100 (per-field, not per-key).
	if got := TradeWorldStore.GetPercent(ctx, tServerId, tPortHome, tGoodsB); got != 100 {
		t.Fatalf("unwritten field percent: want 100, got %d", got)
	}
}

// TestGetPercent_WriteThenRead_AffectsPrice — a written percent feeds into the
// buy/sell math (proves GetPercent is actually consumed by the price formula, not
// just read in isolation).
func TestGetPercent_WriteThenRead_AffectsPrice(t *testing.T) {
	defer seedTradeCms(t, 100, 100, 100)()
	defer wredis.UseInMemoryHashBackendForTest()()
	ctx := context.Background()

	key := tradePricePercentsKey(tServerId, tPortHome)
	if err := wredis.HSet(ctx, key, strconv.Itoa(int(tGoodsA)), "200"); err != nil {
		t.Fatalf("HSet: %v", err)
	}
	// percent 200 ⇒ ceil(100*200*100/10000) = 200.
	if got := TradeWorldStore.GetBuyPrice(ctx, tServerId, tPortHome, tGoodsA); got != 200 {
		t.Fatalf("buyPrice with percent 200: want 200, got %d", got)
	}
}

// installTax writes the per-port 총독 trade tax (천분율) into the in-memory wredis hash
// using the FROZEN encoding (key=tradeTaxPermille:{serverId}, field=<portNo decimal>,
// value=<permille decimal>). The caller must have installed an in-memory hash backend
// (wredis.UseInMemoryHashBackendForTest) first.
func installTax(t *testing.T, portNo cms.FPortNo, permille int32) {
	t.Helper()
	err := wredis.HSet(context.Background(), tradeTaxPermilleKey(tServerId),
		strconv.Itoa(int(portNo)), strconv.Itoa(int(permille)))
	if err != nil {
		t.Fatalf("install tax: %v", err)
	}
}

// TestGetTaxPermille_AbsentDefaultsTo0 — an absent tax field (in-memory backend
// installed but empty) ⇒ 0 (untaxed).
func TestGetTaxPermille_AbsentDefaultsTo0(t *testing.T) {
	defer wredis.UseInMemoryHashBackendForTest()()
	if got := TradeWorldStore.GetTaxPermille(context.Background(), tServerId, tPortHome); got != 0 {
		t.Fatalf("absent tax: want 0, got %d", got)
	}
}

// TestGetTaxPermille_NilClientDefaultsTo0 — no backend + wredis.Init not called ⇒ 0.
func TestGetTaxPermille_NilClientDefaultsTo0(t *testing.T) {
	if wredis.Client() != nil {
		t.Skip("a real wredis client is initialized in this env; nil-client path not exercised")
	}
	if got := TradeWorldStore.GetTaxPermille(context.Background(), tServerId, tPortHome); got != 0 {
		t.Fatalf("nil-client tax: want 0, got %d", got)
	}
}

// TestGetTaxPermille_NegativeClampsToZero — a malformed NEGATIVE tax in Redis is clamped
// to 0 (untaxed) so it can never discount a buy or bonus a sell.
func TestGetTaxPermille_NegativeClampsToZero(t *testing.T) {
	defer wredis.UseInMemoryHashBackendForTest()()
	installTax(t, tPortHome, -500)
	if got := TradeWorldStore.GetTaxPermille(context.Background(), tServerId, tPortHome); got != 0 {
		t.Fatalf("negative tax clamp: want 0, got %d", got)
	}
}

// TestGetBuyPrice_NoTaxInUnit — the per-unit display helper is PRE-TAX: installing a
// 총독 tax MUST NOT change GetBuyPrice (tax now lives only in GetBuyTotal). Pre-tax 1000
// stays 1000 with or without a tax field present.
func TestGetBuyPrice_NoTaxInUnit(t *testing.T) {
	defer seedTradeCms(t, 1000, 100, 100)()
	defer wredis.UseInMemoryHashBackendForTest()()
	ctx := context.Background()

	if got := TradeWorldStore.GetBuyPrice(ctx, tServerId, tPortHome, tGoodsA); got != 1000 {
		t.Fatalf("buyPrice pre-tax no-field: want 1000, got %d", got)
	}
	// Installing a tax does NOT affect the pre-tax unit helper.
	installTax(t, tPortHome, 100)
	if got := TradeWorldStore.GetBuyPrice(ctx, tServerId, tPortHome, tGoodsA); got != 1000 {
		t.Fatalf("buyPrice pre-tax with-tax-field: want 1000 (tax NOT in unit), got %d", got)
	}
}

// TestGetSellPrice_NoTaxInUnit — the per-unit display helper is PRE-TAX: installing a
// 총독 tax MUST NOT change GetSellPrice (customs now lives only in GetSellTotal). Away
// port (no buyback) so the pre-tax 5000 is exact.
func TestGetSellPrice_NoTaxInUnit(t *testing.T) {
	defer seedTradeCms(t, 5000, 100, 100)()
	defer wredis.UseInMemoryHashBackendForTest()()
	ctx := context.Background()

	if got := TradeWorldStore.GetSellPrice(ctx, tServerId, tPortAway, tGoodsA); got != 5000 {
		t.Fatalf("sellPrice pre-tax no-field: want 5000, got %d", got)
	}
	installTax(t, tPortAway, 100)
	if got := TradeWorldStore.GetSellPrice(ctx, tServerId, tPortAway, tGoodsA); got != 5000 {
		t.Fatalf("sellPrice pre-tax with-tax-field: want 5000 (customs NOT in unit), got %d", got)
	}
}

// TestGetBuyTotal_Count1EqualsUnit — with no tax, GetBuyTotal(count=1) must equal the
// pre-tax unit price GetBuyPrice (the total formula is the unit formula at count=1).
func TestGetBuyTotal_Count1EqualsUnit(t *testing.T) {
	defer seedTradeCms(t, 1234, 100, 100)()
	defer wredis.UseInMemoryHashBackendForTest()()
	ctx := context.Background()

	unit := TradeWorldStore.GetBuyPrice(ctx, tServerId, tPortHome, tGoodsA)
	total := TradeWorldStore.GetBuyTotal(ctx, tServerId, tPortHome, tGoodsA, 1)
	if total != unit {
		t.Fatalf("buyTotal(1) no-tax: want unit %d, got %d", unit, total)
	}
	if total != 1234 {
		t.Fatalf("buyTotal(1) all-100: want 1234, got %d", total)
	}
}

// TestGetBuyTotal_QuantityInsideRounding — quantity is INSIDE the pre-tax ceil, so a
// fractional unit price makes buyTotal DIFFER from ceil(unit)×count.
// BasePrice 3, BuyPricePercent 50 ⇒ unit 3*50/100 = 1.5 ⇒ ceil(unit) = 2.
// count 3: ceil(unit)×count = 2×3 = 6, but ceil(3*100*50*3/10000) = ceil(4.5) = 5. So 5 ≠ 6.
func TestGetBuyTotal_QuantityInsideRounding(t *testing.T) {
	defer seedTradeCms(t, 3, 50, 100)()
	defer wredis.UseInMemoryHashBackendForTest()()
	ctx := context.Background()

	unit := TradeWorldStore.GetBuyPrice(ctx, tServerId, tPortHome, tGoodsA) // ceil(1.5) = 2
	if unit != 2 {
		t.Fatalf("setup: want unit 2, got %d", unit)
	}
	const count int32 = 3
	total := TradeWorldStore.GetBuyTotal(ctx, tServerId, tPortHome, tGoodsA, count)
	if total != 5 {
		t.Fatalf("buyTotal quantity-inside-ceil: want ceil(4.5)=5, got %d", total)
	}
	if total == unit*count {
		t.Fatalf("buyTotal must DIFFER from ceil(unit)*count (%d), got %d", unit*count, total)
	}
}

// TestGetBuyTotal_TaxOnTotal — tax is applied ONCE on the pre-tax total.
// Worked example: Base 1000, percent 100, BPP 100, count 1, tax 100 (10%) ⇒ buyTotal 1100.
// Also covers count>1: preTax = 1000*3 = 3000 ⇒ floor(3000*1100/1000) = 3300.
func TestGetBuyTotal_TaxOnTotal(t *testing.T) {
	defer seedTradeCms(t, 1000, 100, 100)()
	defer wredis.UseInMemoryHashBackendForTest()()
	ctx := context.Background()

	installTax(t, tPortHome, 100) // 10%
	if got := TradeWorldStore.GetBuyTotal(ctx, tServerId, tPortHome, tGoodsA, 1); got != 1100 {
		t.Fatalf("buyTotal worked example (1100): want 1100, got %d", got)
	}
	if got := TradeWorldStore.GetBuyTotal(ctx, tServerId, tPortHome, tGoodsA, 3); got != 3300 {
		t.Fatalf("buyTotal count 3 tax 10%%: want floor(3000*1100/1000)=3300, got %d", got)
	}
}

// TestGetSellTotal_Count1EqualsUnit — with no tax, GetSellTotal(count=1) must equal the
// pre-tax unit price GetSellPrice. Uses the away port (no buyback) so the value is exact.
func TestGetSellTotal_Count1EqualsUnit(t *testing.T) {
	defer seedTradeCms(t, 1234, 100, 100)()
	defer wredis.UseInMemoryHashBackendForTest()()
	ctx := context.Background()

	unit := TradeWorldStore.GetSellPrice(ctx, tServerId, tPortAway, tGoodsA)
	total := TradeWorldStore.GetSellTotal(ctx, tServerId, tPortAway, tGoodsA, 1)
	if total != unit {
		t.Fatalf("sellTotal(1) no-tax: want unit %d, got %d", unit, total)
	}
	if total != 1234 {
		t.Fatalf("sellTotal(1) all-100 away: want 1234, got %d", total)
	}
}

// TestGetSellTotal_QuantityInsideRounding — quantity is INSIDE the pre-tax floor, so a
// fractional unit price makes sellTotal DIFFER from floor(unit)×count.
// BasePrice 3, SellPricePercent 50, away ⇒ unit 3*50/100 = 1.5 ⇒ floor(unit) = 1.
// count 3: floor(unit)×count = 1×3 = 3, but floor(3*100*50*3/10000) = floor(4.5) = 4. So 4 ≠ 3.
func TestGetSellTotal_QuantityInsideRounding(t *testing.T) {
	defer seedTradeCms(t, 3, 100, 50)()
	defer wredis.UseInMemoryHashBackendForTest()()
	ctx := context.Background()

	unit := TradeWorldStore.GetSellPrice(ctx, tServerId, tPortAway, tGoodsA) // floor(1.5) = 1
	if unit != 1 {
		t.Fatalf("setup: want unit 1, got %d", unit)
	}
	const count int32 = 3
	total := TradeWorldStore.GetSellTotal(ctx, tServerId, tPortAway, tGoodsA, count)
	if total != 4 {
		t.Fatalf("sellTotal quantity-inside-floor: want floor(4.5)=4, got %d", total)
	}
	if total == unit*count {
		t.Fatalf("sellTotal must DIFFER from floor(unit)*count (%d), got %d", unit*count, total)
	}
}

// TestGetSellTotal_CustomsTaxWorkedExample — the user's worked 4750 example.
// Base 5000, sellPercent 100, away, count 1, factor 500, tax 100 (10%) ⇒
// s 5000, customs floor(5000*500*100/1000000) = 250 ⇒ sellTotal 4750.
func TestGetSellTotal_CustomsTaxWorkedExample(t *testing.T) {
	defer seedTradeCms(t, 5000, 100, 100)()
	defer wredis.UseInMemoryHashBackendForTest()()
	ctx := context.Background()

	installTax(t, tPortAway, 100) // 10%
	customs := int32(5000) * cms.TradeSellCustomsValueFactorPermille * 100 / 1_000_000
	want := int32(5000) - customs
	if got := TradeWorldStore.GetSellTotal(ctx, tServerId, tPortAway, tGoodsA, 1); got != want {
		t.Fatalf("sellTotal customs: want %d (5000-%d), got %d", want, customs, got)
	}
	if cms.TradeSellCustomsValueFactorPermille == 500 && want != 4750 {
		t.Fatalf("worked example invariant: factor 500 + tax 10%% must yield 4750, got %d", want)
	}
}

// TestGetSellTotal_ClampedToZero — a 총독 setting factor × tax > 1_000_000 would make the
// customs exceed the sell value; sellTotal MUST clamp to 0, never go negative. With the
// production factor 500, customs = s only when tax = 2000 (200%); a tax of 3000 makes
// customs > s ⇒ clamp 0.
func TestGetSellTotal_ClampedToZero(t *testing.T) {
	defer seedTradeCms(t, 1000, 100, 100)()
	defer wredis.UseInMemoryHashBackendForTest()()
	ctx := context.Background()

	// s = 1000 (away). customs = floor(1000 * factor * tax / 1_000_000). To exceed 1000
	// with factor 500 we need tax such that 1000*500*tax/1e6 > 1000 ⇒ tax > 2000.
	installTax(t, tPortAway, 3000)
	if got := TradeWorldStore.GetSellTotal(ctx, tServerId, tPortAway, tGoodsA, 1); got != 0 {
		t.Fatalf("sellTotal clamp: want 0 (customs > value), got %d", got)
	}
}

// TestGoodsIndexMapping — GoodsIndexByNo selects the correct SellPricePercents
// slot (tGoodsA→slot0, tGoodsB→slot1 carry different percents).
func TestGoodsIndexMapping(t *testing.T) {
	defer seedTradeCms(t, 100, 100, 60)()
	// Give slot 1 (tGoodsB) a distinct percent 90; slot 0 (tGoodsA) is 60 from seed.
	cms.Port[tPortAway].SellPricePercents = []int32{60, 90}
	ctx := context.Background()

	// Away port (no buyback): tGoodsA uses slot 0 (60) ⇒ floor(100*100*60/10000)=60.
	if got := TradeWorldStore.GetSellPrice(ctx, tServerId, tPortAway, tGoodsA); got != 60 {
		t.Fatalf("goods index A (slot 0=60): want 60, got %d", got)
	}
	// tGoodsB uses slot 1 (90) ⇒ floor(100*100*90/10000)=90.
	if got := TradeWorldStore.GetSellPrice(ctx, tServerId, tPortAway, tGoodsB); got != 90 {
		t.Fatalf("goods index B (slot 1=90): want 90, got %d", got)
	}
}
