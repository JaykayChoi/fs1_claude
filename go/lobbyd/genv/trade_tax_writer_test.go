package genv

// Tests the 총독 tax WRITER (SetTaxPermille, US-06) and the percent-supplied price
// variants (US-07) against the in-memory wredis backend + synthetic cms.

import (
	"context"
	"testing"

	"fs1/common/wredis"
)

// TestSetTaxPermille_RoundTrip — a written tax is read back by GetTaxPermille.
func TestSetTaxPermille_RoundTrip(t *testing.T) {
	defer wredis.UseInMemoryHashBackendForTest()()
	ctx := context.Background()

	if err := TradeWorldStore.SetTaxPermille(ctx, tServerId, tPortHome, 120); err != nil {
		t.Fatalf("SetTaxPermille: %v", err)
	}
	if got := TradeWorldStore.GetTaxPermille(ctx, tServerId, tPortHome); got != 120 {
		t.Fatalf("tax round-trip: want 120, got %d", got)
	}
}

// TestSetTaxPermille_ClampsAboveMax — a value above MaxTaxPermille is stored clamped
// (the write-time upper-bound guard against customs/total overflow).
func TestSetTaxPermille_ClampsAboveMax(t *testing.T) {
	defer wredis.UseInMemoryHashBackendForTest()()
	ctx := context.Background()

	if err := TradeWorldStore.SetTaxPermille(ctx, tServerId, tPortHome, MaxTaxPermille+5000); err != nil {
		t.Fatalf("SetTaxPermille: %v", err)
	}
	if got := TradeWorldStore.GetTaxPermille(ctx, tServerId, tPortHome); got != MaxTaxPermille {
		t.Fatalf("tax over-max clamp: want %d, got %d", MaxTaxPermille, got)
	}
}

// TestSetTaxPermille_ClampsNegativeToZero — a negative write is clamped to 0 at write
// time (so the stored value is never a discount, independent of the read-side floor).
func TestSetTaxPermille_ClampsNegativeToZero(t *testing.T) {
	defer wredis.UseInMemoryHashBackendForTest()()
	ctx := context.Background()

	if err := TradeWorldStore.SetTaxPermille(ctx, tServerId, tPortHome, -250); err != nil {
		t.Fatalf("SetTaxPermille: %v", err)
	}
	if got := TradeWorldStore.GetTaxPermille(ctx, tServerId, tPortHome); got != 0 {
		t.Fatalf("tax negative clamp: want 0, got %d", got)
	}
}

// TestBuyTotalWithPercent_MatchesGetBuyTotal — the percent-supplied variant (US-07)
// returns exactly what GetBuyTotal returns when fed GetBuyTotal's own percent read,
// proving the buy.go single-read refactor is behavior-preserving.
func TestBuyTotalWithPercent_MatchesGetBuyTotal(t *testing.T) {
	defer seedTradeCms(t, 1000, 100, 100)()
	defer wredis.UseInMemoryHashBackendForTest()()
	ctx := context.Background()
	installTax(t, tPortHome, 100) // 10%

	const count int32 = 7
	percent := TradeWorldStore.GetPercent(ctx, tServerId, tPortHome, tGoodsA)
	viaPercent := TradeWorldStore.BuyTotalWithPercent(ctx, tServerId, tPortHome, tGoodsA, count, percent)
	viaRead := TradeWorldStore.GetBuyTotal(ctx, tServerId, tPortHome, tGoodsA, count)
	if viaPercent != viaRead {
		t.Fatalf("BuyTotalWithPercent must equal GetBuyTotal: with-percent %d, read %d", viaPercent, viaRead)
	}
}

// TestBuyPriceWithPercent_MatchesGetBuyPrice — same equivalence for the unit cost
// basis (the AverageCost path in buy.go).
func TestBuyPriceWithPercent_MatchesGetBuyPrice(t *testing.T) {
	defer seedTradeCms(t, 1000, 130, 100)()
	defer wredis.UseInMemoryHashBackendForTest()()
	ctx := context.Background()

	percent := TradeWorldStore.GetPercent(ctx, tServerId, tPortHome, tGoodsA)
	viaPercent := TradeWorldStore.BuyPriceWithPercent(tPortHome, tGoodsA, percent)
	viaRead := TradeWorldStore.GetBuyPrice(ctx, tServerId, tPortHome, tGoodsA)
	if viaPercent != viaRead {
		t.Fatalf("BuyPriceWithPercent must equal GetBuyPrice: with-percent %d, read %d", viaPercent, viaRead)
	}
}
