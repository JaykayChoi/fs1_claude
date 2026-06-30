package genv

// go <-> localbackend numeric PARITY test. It reads the shared, independently
// hand-computed fixture (testdata/trade_price_parity.json) and asserts the go seam
// reproduces every expect* column: the PRE-TAX unit helpers (GetBuyPrice/GetSellPrice
// → expectBuyUnitPreTax/expectSellUnitPreTax) AND the TAX-INCLUDED totals for `count`
// (GetBuyTotal/GetSellTotal → expectBuyTotal/expectSellTotal). The localbackend twin
// (FS1 RunLocalTradeTests LocalTrade_ParityFixture) reads the SAME file and asserts
// identical math, so the two runtimes are proven to agree down to the int32-overflow
// boundary row and the count-inside-rounding rows. The expect columns are NEVER emitted
// by the seam — they are hand-computed in the JSON's per-row arithmetic comments.

import (
	"context"
	"encoding/json"
	"os"
	"path/filepath"
	"runtime"
	"strconv"
	"testing"

	"fs1/cms"
	"fs1/common/wredis"
)

// tParityCtx is the request-scoped context the parity test threads into the seam.
func tParityCtx() context.Context { return context.Background() }

// installPercentAndTax installs a fresh in-memory hash backend and writes, using the
// FROZEN encodings, BOTH the per-(port,goods) 시세 percent for tGoodsA AND the per-port
// 총독 tax — at the home port (buy is always evaluated there) and the sell port — so the
// seam reads them through the REAL HGet paths for whichever port a fixture row exercises.
// A 0 taxPermille writes no tax field (the seam then defaults it to 0 == untaxed).
func installPercentAndTax(t *testing.T, isHome bool, percent, taxPermille int32) (restore func()) {
	t.Helper()
	restore = wredis.UseInMemoryHashBackendForTest()
	field := strconv.Itoa(int(tGoodsA))
	val := strconv.Itoa(int(percent))
	for _, port := range []cms.FPortNo{tPortHome, parityPort(isHome)} {
		if err := wredis.HSet(context.Background(), tradePricePercentsKey(tServerId, port), field, val); err != nil {
			restore()
			t.Fatalf("install percent: %v", err)
		}
		if taxPermille != 0 {
			if err := wredis.HSet(context.Background(), tradeTaxPermilleKey(tServerId), strconv.Itoa(int(port)), strconv.Itoa(int(taxPermille))); err != nil {
				restore()
				t.Fatalf("install tax: %v", err)
			}
		}
	}
	return restore
}

type fParityRow struct {
	Name                  string `json:"name"`
	BasePrice             int32  `json:"basePrice"`
	Percent               int32  `json:"percent"`
	BuyPricePercent       int32  `json:"buyPricePercent"`
	SellPricePercent      int32  `json:"sellPricePercent"`
	BuybackPermille       int32  `json:"buybackPermille"`
	TaxPermille           int32  `json:"taxPermille"`
	CustomsFactorPermille int32  `json:"customsFactorPermille"`
	IsHome                bool   `json:"isHome"`
	Count                 int32  `json:"count"`
	ExpectBuyUnitPreTax   int32  `json:"expectBuyUnitPreTax"`
	ExpectSellUnitPreTax  int32  `json:"expectSellUnitPreTax"`
	ExpectBuyTotal        int32  `json:"expectBuyTotal"`
	ExpectSellTotal       int32  `json:"expectSellTotal"`
}

type fParityFile struct {
	Fixtures []fParityRow `json:"fixtures"`
}

func parityFixturePath(t *testing.T) string {
	t.Helper()
	_, thisFile, _, ok := runtime.Caller(0)
	if !ok {
		t.Fatal("runtime.Caller(0) failed — cannot resolve fixture path")
	}
	return filepath.Join(filepath.Dir(thisFile), "testdata", "trade_price_parity.json")
}

// TestTradePriceParityFixture drives every fixture row through the real go seam by
// seeding a synthetic CMS graph that yields the row's inputs, then asserts all four
// expect columns: the PRE-TAX unit helpers AND the tax-included totals for `count`.
//
// The fixture's buybackPermille (500) equals cms.TradeLocalGoodsBuybackPermille and its
// customsFactorPermille (500) equals cms.TradeSellCustomsValueFactorPermille (the
// production constants); we assert both invariants so a CMS const change does not
// silently invalidate the fixture.
func TestTradePriceParityFixture(t *testing.T) {
	raw, err := os.ReadFile(parityFixturePath(t))
	if err != nil {
		t.Fatalf("read parity fixture: %v", err)
	}
	var file fParityFile
	if err := json.Unmarshal(raw, &file); err != nil {
		t.Fatalf("parse parity fixture: %v", err)
	}
	if len(file.Fixtures) == 0 {
		t.Fatal("parity fixture has no rows")
	}

	for _, row := range file.Fixtures {
		t.Run(row.Name, func(t *testing.T) {
			if row.BuybackPermille != cms.TradeLocalGoodsBuybackPermille {
				t.Fatalf("fixture buybackPermille %d != cms.TradeLocalGoodsBuybackPermille %d — fixture is stale",
					row.BuybackPermille, cms.TradeLocalGoodsBuybackPermille)
			}
			if row.CustomsFactorPermille != cms.TradeSellCustomsValueFactorPermille {
				t.Fatalf("fixture customsFactorPermille %d != cms.TradeSellCustomsValueFactorPermille %d — fixture is stale",
					row.CustomsFactorPermille, cms.TradeSellCustomsValueFactorPermille)
			}

			restore := seedParityRow(t, row)
			defer restore()

			ctx := tParityCtx()

			// BUY is always evaluated at the market (home) port — a buy only happens
			// where the goods is offered, so BuyPricePercent (a Market field) is always
			// in play. SELL is evaluated at the home port when isHome (buyback applies)
			// or the away port otherwise (no buyback) — the row's isHome toggles which.
			sellPort := parityPort(row.IsHome)

			// PRE-TAX unit helpers (display/parity) — no tax, count-agnostic.
			if got := TradeWorldStore.GetBuyPrice(ctx, tServerId, tPortHome, tGoodsA); got != row.ExpectBuyUnitPreTax {
				t.Fatalf("buyUnitPreTax: want %d, got %d", row.ExpectBuyUnitPreTax, got)
			}
			if got := TradeWorldStore.GetSellPrice(ctx, tServerId, sellPort, tGoodsA); got != row.ExpectSellUnitPreTax {
				t.Fatalf("sellUnitPreTax: want %d, got %d", row.ExpectSellUnitPreTax, got)
			}

			// TAX-INCLUDED totals for `count` — quantity inside the pre-tax rounding,
			// tax applied once on the total.
			if got := TradeWorldStore.GetBuyTotal(ctx, tServerId, tPortHome, tGoodsA, row.Count); got != row.ExpectBuyTotal {
				t.Fatalf("buyTotal(count=%d): want %d, got %d", row.Count, row.ExpectBuyTotal, got)
			}
			if got := TradeWorldStore.GetSellTotal(ctx, tServerId, sellPort, tGoodsA, row.Count); got != row.ExpectSellTotal {
				t.Fatalf("sellTotal(count=%d): want %d, got %d", row.Count, row.ExpectSellTotal, got)
			}
		})
	}
}

// parityPort selects the home (market) port or the away port depending on whether
// the row exercises the home-port buyback.
func parityPort(isHome bool) cms.FPortNo {
	if isHome {
		return tPortHome
	}
	return tPortAway
}

// seedParityRow installs a synthetic CMS graph that makes the seam produce the
// fixture row's inputs: BasePrice on tGoodsA, BuyPricePercent on the home-port
// market row, the per-(port,goods) percent via the in-memory hash backend, and the
// SellPricePercent on BOTH ports. The Parity_SellPercentClampedTo100 row is
// special: it shrinks the port's SellPricePercents so tGoodsA's index is OUT OF
// RANGE, forcing the seam to clamp to 100 (which the fixture's sellPricePercent=100
// reflects) — pinning the clamp-then-buyback order.
func seedParityRow(t *testing.T, row fParityRow) (restore func()) {
	t.Helper()

	// seedTradeCms sets BasePrice / BuyPricePercent / SellPricePercent(slot 0) and
	// wires the home-port market membership. Percent is applied separately via the
	// hash backend below.
	restoreCms := seedTradeCms(t, row.BasePrice, row.BuyPricePercent, row.SellPricePercent)

	// Apply the per-(port,goods) 시세 percent AND the per-port 총독 tax through the REAL
	// HGet paths so the seam reads them exactly as in production.
	restoreRedis := installPercentAndTax(t, row.IsHome, row.Percent, row.TaxPermille)

	if row.Name == "Parity_SellPercentClampedTo100" {
		// Force tGoodsA's SellPricePercents index out of range so the seam clamps to
		// 100. tGoodsA is at index 0, so an empty slice makes idx 0 out of range.
		cms.Port[tPortHome].SellPricePercents = []int32{}
		cms.Port[tPortAway].SellPricePercents = []int32{}
	}

	return func() {
		restoreRedis()
		restoreCms()
	}
}
