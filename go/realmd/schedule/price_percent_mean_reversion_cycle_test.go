package schedule

// Tests the per-server mean-reversion cycle (price_percent_mean_reversion_cycle.go)
// against the in-memory wredis backend + a synthetic Port/Goods graph. Proves: (a)
// ports recover toward 100 over repeated cycles, (b) the settlement port (portNo 1) is
// excluded, (c) misconfigured-band goods are skipped.
//
// The 시세 store seam stays in genv, so this test seeds/reads through the EXPORTED
// genv.TradeWorldStore (SetPortPercents to seed, GetPercent to assert) rather than reaching
// into genv's unexported Redis-key helper.

import (
	"context"
	"testing"

	"fs1/cms"
	"fs1/common/wredis"
	"fs1/cvar"
	"fs1/lobbyd/genv"
)

const (
	tcServerId   cms.FServerId = 1
	tcItem       cms.FItemNo   = 880010
	tcSettlePort cms.FPortNo   = 1      // settlement — MUST be excluded from the cycle
	tcWalkPort   cms.FPortNo   = 880005 // a normal port (No >= 2) that IS mean-reverted
	tcGoodsBand  cms.FGoodsNo  = 880200 // tradable goods with a valid band
	tcGoodsNoBnd cms.FGoodsNo  = 880201 // tradable goods with an INVALID band (skipped)
)

// cycleCvar returns canonical per-hour reference tuning values for the cycle/catch-up tests —
// independent of the shipped scaled cvar (default_cvar.yml carries the ÷√6-scaled values). These
// tests pin the formula SHAPE with chosen values, so they need not track the shipped cvar numbers.
func cycleCvar() cvar.FTradePricePercentCvar {
	return cvar.FTradePricePercentCvar{
		CommerceWeight: 60, TradePowerWeight: 40, SynLinWeight: 70, SynSynWeight: 30,
		CcuBase: 1000, CcuSlopeBp: 10000, CcuMinFactorBp: 5000, CcuMaxFactorBp: 20000,
		Schedule: cvar.FTradePriceScheduleCvar{
			Cron: "0 * * * *",
			MeanReversion: cvar.FMeanReversionCvar{
				StepSize: 5, ProbBase: 55, ProbDistDiv: 2, ProbPortBonus: 30, ProbPCap: 92, ProbStepAsym: 4000, ProbAsymCapBp: 9000,
			},
		},
	}
}

// restoreGoods / restorePort restore one cms map entry to its prior value (or delete it
// if there was none) — local to this package's test (the genv originals are not exported).
func restoreGoods(no cms.FGoodsNo, prev *cms.FGoodsRow) {
	if prev == nil {
		delete(cms.Goods, no)
	} else {
		cms.Goods[no] = prev
	}
}

func restorePort(no cms.FPortNo, prev *cms.FPortRow) {
	if prev == nil {
		delete(cms.Port, no)
	} else {
		cms.Port[no] = prev
	}
}

// seedCycleCms installs a Port/Goods graph for the cycle test and returns a restore
// func. tcGoodsBand has band [50,200]; tcGoodsNoBnd has an unset band (skipped).
func seedCycleCms(t *testing.T, tradePower int32) func() {
	t.Helper()

	gBand := &cms.FGoodsRow{No: tcGoodsBand, ItemNo: tcItem, IsTradable: true, BasePrice: 100,
		LowerLimitPricePercent: 50, UpperLimitPricePercent: 200}
	gNoBnd := &cms.FGoodsRow{No: tcGoodsNoBnd, ItemNo: tcItem, IsTradable: true, BasePrice: 100,
		LowerLimitPricePercent: 0, UpperLimitPricePercent: 0} // invalid band → skipped

	settle := &cms.FPortRow{No: tcSettlePort, TradePower: tradePower}
	walk := &cms.FPortRow{No: tcWalkPort, TradePower: tradePower}

	prevGoodsArr := cms.GoodsArr
	prevPortArr := cms.PortArr
	prevGBand := cms.Goods[tcGoodsBand]
	prevGNoBnd := cms.Goods[tcGoodsNoBnd]
	prevSettle := cms.Port[tcSettlePort]
	prevWalk := cms.Port[tcWalkPort]

	cms.GoodsArr = cms.FGoodsArr{gBand, gNoBnd}
	cms.PortArr = cms.FPortArr{settle, walk}
	cms.Goods[tcGoodsBand] = gBand
	cms.Goods[tcGoodsNoBnd] = gNoBnd
	cms.Port[tcSettlePort] = settle
	cms.Port[tcWalkPort] = walk

	return func() {
		cms.GoodsArr = prevGoodsArr
		cms.PortArr = prevPortArr
		restoreGoods(tcGoodsBand, prevGBand)
		restoreGoods(tcGoodsNoBnd, prevGNoBnd)
		restorePort(tcSettlePort, prevSettle)
		restorePort(tcWalkPort, prevWalk)
	}
}

// TestRunMeanReversionCycle_RecoversTowardPivot — a percent far from 100 at the mean-reversion
// port drifts back toward 100 over repeated cycles; stays within the band.
func TestRunMeanReversionCycle_RecoversTowardPivot(t *testing.T) {
	defer seedCycleCms(t, 100)() // TradePower 100 ⇒ meaningful stability/bias
	defer wredis.UseInMemoryHashBackendForTest()()
	ctx := context.Background()
	cv := cycleCvar()

	// Seed the mean-reversion port's band goods far above the pivot (190, within [50,200]).
	if err := genv.TradeWorldStore.SetPortPercents(ctx, tcServerId, tcWalkPort,
		map[cms.FGoodsNo]float64{tcGoodsBand: 190}); err != nil {
		t.Fatalf("seed percent: %v", err)
	}

	rng := NewRng(7)
	for range 500 {
		if _, err := RunMeanReversionCycle(ctx, tcServerId, int32(cv.CcuBase), cv, rng, nil); err != nil {
			t.Fatalf("cycle: %v", err)
		}
	}

	got := genv.TradeWorldStore.GetPercent(ctx, tcServerId, tcWalkPort, tcGoodsBand)
	if got > 150 {
		t.Fatalf("recovery: want percent drifted toward 100 (<=150) after 500 cycles, got %d", got)
	}
	if got < 50 || got > 200 {
		t.Fatalf("recovery: percent %d escaped band [50,200]", got)
	}
}

// TestRunMeanReversionCycle_ExcludesSettlementPort — portNo 1 is never written: a
// sentinel percent seeded there is unchanged after many cycles.
func TestRunMeanReversionCycle_ExcludesSettlementPort(t *testing.T) {
	defer seedCycleCms(t, 100)()
	defer wredis.UseInMemoryHashBackendForTest()()
	ctx := context.Background()
	cv := cycleCvar()

	if err := genv.TradeWorldStore.SetPortPercents(ctx, tcServerId, tcSettlePort,
		map[cms.FGoodsNo]float64{tcGoodsBand: 177}); err != nil {
		t.Fatalf("seed settlement sentinel: %v", err)
	}

	rng := NewRng(7)
	for range 50 {
		if _, err := RunMeanReversionCycle(ctx, tcServerId, int32(cv.CcuBase), cv, rng, nil); err != nil {
			t.Fatalf("cycle: %v", err)
		}
	}

	if got := genv.TradeWorldStore.GetPercent(ctx, tcServerId, tcSettlePort, tcGoodsBand); got != 177 {
		t.Fatalf("settlement port must be excluded: sentinel 177 changed to %d", got)
	}
}

// TestRunMeanReversionCycle_SkipsInvalidBandGoods — a goods with an unset band is never
// written (it would otherwise be clamped to a nonsense value).
func TestRunMeanReversionCycle_SkipsInvalidBandGoods(t *testing.T) {
	defer seedCycleCms(t, 100)()
	defer wredis.UseInMemoryHashBackendForTest()()
	ctx := context.Background()
	cv := cycleCvar()

	rng := NewRng(7)
	for range 50 {
		if _, err := RunMeanReversionCycle(ctx, tcServerId, int32(cv.CcuBase), cv, rng, nil); err != nil {
			t.Fatalf("cycle: %v", err)
		}
	}

	// The invalid-band goods stays at the read default (100) — never moved/written.
	if got := genv.TradeWorldStore.GetPercent(ctx, tcServerId, tcWalkPort, tcGoodsNoBnd); got != 100 {
		t.Fatalf("invalid-band goods must be skipped: want default 100, got %d", got)
	}
}
