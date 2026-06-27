package genv

import (
	"context"
	"testing"

	"fs1/cms"
	"fs1/common/wredis"
)

// Phase-3 buyableCount (구매 가능 수량 / 재입고) seam tests — the stock formula, the per-user
// restock-window bought tally, and the lazy window reset. The window/bought state lives in
// the in-memory wredis hash backend; the stock formula is pure. cms consts
// (TradeBuyableAmountCommerceLevelWeight=100, TradeGoodsRefillCycleSec=1800) are compile-time.

const (
	tbServerId cms.FServerId = 1
	tbUserId   cms.FUserId   = 4242
	tbPortNo   cms.FPortNo   = 992001
	tbItemNo   cms.FItemNo   = 992002
	tbGoodsNo  cms.FGoodsNo  = 992010
)

// TestComputeBuyableStock_CommerceLevelWeight — the stock formula scales the base by the
// commerce level: lv1 ⇒ ×1.0, each level above adds CommerceLevelWeight/1000 (=+10% at 100).
func TestComputeBuyableStock_CommerceLevelWeight(t *testing.T) {
	cases := []struct {
		base, level, want int32
	}{
		{100, 1, 100}, // lv1 → ×1.0
		{100, 2, 110}, // lv2 → ×1.1
		{100, 5, 140}, // lv5 → ×1.4
		{100, 10, 190}, // lv10 → ×1.9
		{55, 3, 66},   // floor(55 × 1200/1000) = floor(66.0) = 66
		{7, 2, 7},     // floor(7 × 1100/1000) = floor(7.7) = 7 (truncation)
	}
	for _, c := range cases {
		if got := computeBuyableStock(c.base, c.level); got != c.want {
			t.Errorf("computeBuyableStock(base=%d, lv=%d) = %d, want %d", c.base, c.level, got, c.want)
		}
	}
}

// seedBuyableCms installs a single (port, item, goods) market entry so GetBuyableCount can
// resolve goods→item→market row. base is the Market.BaseBuyableAmount under test. Returns a
// restore func.
func seedBuyableCms(t *testing.T, base int32) func() {
	t.Helper()
	goods := &cms.FGoodsRow{No: tbGoodsNo, ItemNo: tbItemNo, IsTradable: true, BasePrice: 100}
	itemRow := &cms.FItemRow{No: tbItemNo, GoodsNoRows: []*cms.FGoodsRow{goods}}
	market := &cms.FMarketRow{
		No: 992020, PortNo: tbPortNo, ItemNo: tbItemNo,
		BuyPricePercent: 100, BaseBuyableAmount: base, ItemNoRow: itemRow,
	}
	cms.Goods[goods.No] = goods
	cms.Item[tbItemNo] = itemRow
	prev := cms.MarketByPortItem
	cms.MarketByPortItem = map[cms.FPortNo]map[cms.FItemNo]*cms.FMarketRow{
		tbPortNo: {tbItemNo: market},
	}
	return func() {
		delete(cms.Goods, goods.No)
		delete(cms.Item, tbItemNo)
		cms.MarketByPortItem = prev
	}
}

// TestGetBuyableCount_StockMinusBought — remaining = stock − bought-this-window. lv1 default
// (no commerce hash) ⇒ stock == base. After buying 30 of a base-100 goods, 70 remain.
func TestGetBuyableCount_StockMinusBought(t *testing.T) {
	defer wredis.UseInMemoryHashBackendForTest()()
	defer seedBuyableCms(t, 100)()
	ctx := context.Background()
	const now int64 = 1_000_000

	if got := TradeStore.GetBuyableCount(ctx, tbServerId, tbUserId, tbPortNo, tbGoodsNo, now); got != 100 {
		t.Fatalf("fresh buyable: want 100, got %d", got)
	}
	if err := TradeStore.AddBought(ctx, tbServerId, tbUserId, tbPortNo, tbItemNo, 30, now); err != nil {
		t.Fatalf("AddBought: %v", err)
	}
	if got := TradeStore.GetBuyableCount(ctx, tbServerId, tbUserId, tbPortNo, tbGoodsNo, now); got != 70 {
		t.Fatalf("after buying 30: want 70 remaining, got %d", got)
	}
}

// TestGetBuyableCount_ZeroBaseSoldOut — BaseBuyableAmount 0 ⇒ stock 0 ⇒ remaining 0 (the
// goods is SOLD OUT / not buyable, never the old "unlimited"). Buying anything is impossible
// (the buy gate rejects count > 0).
func TestGetBuyableCount_ZeroBaseSoldOut(t *testing.T) {
	defer wredis.UseInMemoryHashBackendForTest()()
	defer seedBuyableCms(t, 0)()
	ctx := context.Background()
	const now int64 = 1_000_000

	if got := TradeStore.GetBuyableCount(ctx, tbServerId, tbUserId, tbPortNo, tbGoodsNo, now); got != 0 {
		t.Fatalf("zero-base goods: want 0 (sold out), got %d", got)
	}
}

// TestGetBuyableCount_NotInMarket — a goods not stocked at the port (no market row) is not
// buyable here ⇒ 0 (it can still appear in port_status for selling).
func TestGetBuyableCount_NotInMarket(t *testing.T) {
	defer wredis.UseInMemoryHashBackendForTest()()
	defer seedBuyableCms(t, 100)()
	ctx := context.Background()

	// A different goods/item the port does not stock.
	other := &cms.FGoodsRow{No: 992099, ItemNo: 992098, IsTradable: true, BasePrice: 50}
	cms.Goods[other.No] = other
	defer delete(cms.Goods, other.No)

	if got := TradeStore.GetBuyableCount(ctx, tbServerId, tbUserId, tbPortNo, other.No, 1_000_000); got != 0 {
		t.Fatalf("non-market goods: want 0, got %d", got)
	}
}

// TestAddBought_WindowReset — after the restock cycle elapses, the bought tally reads as 0
// (lazy expiry on read) and the next AddBought starts a fresh window.
func TestAddBought_WindowReset(t *testing.T) {
	defer wredis.UseInMemoryHashBackendForTest()()
	defer seedBuyableCms(t, 100)()
	ctx := context.Background()
	cycle := int64(cms.TradeGoodsRefillCycleSec)
	const t0 int64 = 1_000_000

	if err := TradeStore.AddBought(ctx, tbServerId, tbUserId, tbPortNo, tbItemNo, 40, t0); err != nil {
		t.Fatalf("AddBought t0: %v", err)
	}
	if got := TradeStore.GetBuyableCount(ctx, tbServerId, tbUserId, tbPortNo, tbGoodsNo, t0); got != 60 {
		t.Fatalf("within window: want 60, got %d", got)
	}

	// One full cycle later the window has expired → restocked (reads as bought 0 → 100).
	tNext := t0 + cycle + 1
	if got := TradeStore.GetBuyableCount(ctx, tbServerId, tbUserId, tbPortNo, tbGoodsNo, tNext); got != 100 {
		t.Fatalf("after restock window: want 100, got %d", got)
	}

	// A buy in the new window resets the tally and records only the new purchase.
	if err := TradeStore.AddBought(ctx, tbServerId, tbUserId, tbPortNo, tbItemNo, 10, tNext); err != nil {
		t.Fatalf("AddBought tNext: %v", err)
	}
	if got := TradeStore.GetBuyableCount(ctx, tbServerId, tbUserId, tbPortNo, tbGoodsNo, tNext); got != 90 {
		t.Fatalf("new window after buying 10: want 90, got %d", got)
	}
}

// TestAddBought_MultiCycleResetAnchor pins the whole-cycle reset-advance math (the part the
// architecture review flagged as unpinned): when MANY cycles have elapsed since the window
// anchor, AddBought advances `reset` by floor((now-reset)/cycle) WHOLE cycles — keeping the
// sub-cycle remainder — NOT to `now`. So the restock schedule does not drift and the new
// window still expires on the original cadence.
func TestAddBought_MultiCycleResetAnchor(t *testing.T) {
	defer wredis.UseInMemoryHashBackendForTest()()
	defer seedBuyableCms(t, 100)()
	ctx := context.Background()
	cycle := int64(cms.TradeGoodsRefillCycleSec)
	const t0 int64 = 1_000_000

	// First buy anchors the window at t0.
	if err := TradeStore.AddBought(ctx, tbServerId, tbUserId, tbPortNo, tbItemNo, 40, t0); err != nil {
		t.Fatalf("AddBought t0: %v", err)
	}

	// Jump 3 whole cycles + a partial remainder, then buy again. The window must advance to
	// EXACTLY t0 + 3*cycle (not to tLater), clear the old tally, and record only the new 10.
	tLater := t0 + 3*cycle + cycle/2
	if err := TradeStore.AddBought(ctx, tbServerId, tbUserId, tbPortNo, tbItemNo, 10, tLater); err != nil {
		t.Fatalf("AddBought tLater: %v", err)
	}
	st := readBoughtState(ctx, tbServerId, tbUserId, tbPortNo)
	if st.Reset != t0+3*cycle {
		t.Fatalf("reset anchor: want %d (t0 + 3 cycles, remainder kept), got %d", t0+3*cycle, st.Reset)
	}
	if got := st.Items[int32(tbItemNo)]; got != 10 {
		t.Fatalf("tally after multi-cycle restock: want 10 (old 40 cleared), got %d", got)
	}

	// remaining == 90 anywhere in the NEW window [t0+3*cycle, t0+4*cycle).
	if got := TradeStore.GetBuyableCount(ctx, tbServerId, tbUserId, tbPortNo, tbGoodsNo, tLater); got != 90 {
		t.Fatalf("within new window: want 90, got %d", got)
	}
	if got := TradeStore.GetBuyableCount(ctx, tbServerId, tbUserId, tbPortNo, tbGoodsNo, t0+4*cycle-1); got != 90 {
		t.Fatalf("just before next restock: want 90, got %d", got)
	}
	// At t0+4*cycle the new window has expired → restocked (reads bought 0 → 100).
	if got := TradeStore.GetBuyableCount(ctx, tbServerId, tbUserId, tbPortNo, tbGoodsNo, t0+4*cycle); got != 100 {
		t.Fatalf("at next restock boundary: want 100, got %d", got)
	}
}
