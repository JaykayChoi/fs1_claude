package schedule

import (
	"context"
	"testing"
	"time"

	"fs1/cms"
	"fs1/common/wredis"
	"fs1/cvar"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/wdb"

	"github.com/robfig/cron/v3"
)

// catchupCycles is the downtime catch-up core: given the recompute schedule, the last-advanced
// stamp, and now, it returns how many cycles this fire runs and the new stamp. These tests pin
// the steady-state (1 cycle), first-run anchor, multi-fire catch-up after downtime, and the cap.
// Times are at 10-minute boundaries in time.Local (cron.ParseStandard schedules in Local).

func mustSched(t *testing.T, spec string) cron.Schedule {
	t.Helper()
	s, err := cron.ParseStandard(spec)
	if err != nil {
		t.Fatalf("parse %q: %v", spec, err)
	}
	return s
}

// First run (absent stamp = 0): anchor to now, run exactly one cycle — no retro-advance.
func TestCatchupCycles_FirstRunAnchors(t *testing.T) {
	sched := mustSched(t, "*/10 * * * *")
	now := time.Date(2026, 1, 1, 12, 0, 0, 0, time.Local)

	cycles, newStamp := catchupCycles(sched, 0, now, maxCatchupCycles)
	if cycles != 1 {
		t.Fatalf("first-run cycles = %d, want 1", cycles)
	}
	if newStamp != now.Unix() {
		t.Fatalf("first-run newStamp = %d, want now %d", newStamp, now.Unix())
	}
}

// A stamp in the FUTURE (backward wall-clock step: NTP correction, VM migration, hand-edit)
// re-anchors like a first run — one cycle, stamp = now. Without the re-anchor every fire
// would yield 0 cycles WITHOUT rewriting the stamp, freezing the job until real time passes
// the stale stamp (no self-recovery).
func TestCatchupCycles_FutureStampReanchors(t *testing.T) {
	sched := mustSched(t, "*/10 * * * *")
	now := time.Date(2026, 1, 1, 12, 0, 0, 0, time.Local)

	for _, ahead := range []time.Duration{time.Second, time.Hour, 48 * time.Hour} {
		last := now.Add(ahead)
		cycles, newStamp := catchupCycles(sched, last.Unix(), now, maxCatchupCycles)
		if cycles != 1 {
			t.Fatalf("future stamp (+%v) cycles = %d, want 1 (re-anchor)", ahead, cycles)
		}
		if newStamp != now.Unix() {
			t.Fatalf("future stamp (+%v) newStamp = %d, want now %d (must REWRITE the stamp)",
				ahead, newStamp, now.Unix())
		}
	}
}

// Steady state: exactly one 10-min slot elapsed since the last stamp ⇒ one cycle.
func TestCatchupCycles_SteadyStateOne(t *testing.T) {
	sched := mustSched(t, "*/10 * * * *")
	now := time.Date(2026, 1, 1, 12, 0, 0, 0, time.Local)
	last := now.Add(-10 * time.Minute)

	cycles, newStamp := catchupCycles(sched, last.Unix(), now, maxCatchupCycles)
	if cycles != 1 {
		t.Fatalf("steady cycles = %d, want 1", cycles)
	}
	if newStamp != now.Unix() {
		t.Fatalf("steady newStamp = %d, want %d", newStamp, now.Unix())
	}
}

// Downtime: realmd was down ~1h, so 6 ten-minute fires were missed; one fire catches all up and
// the stamp lands on the latest missed slot (== now here, which is itself a slot).
func TestCatchupCycles_DowntimeCatchesUpMissed(t *testing.T) {
	sched := mustSched(t, "*/10 * * * *")
	now := time.Date(2026, 1, 1, 12, 0, 0, 0, time.Local)
	last := now.Add(-60 * time.Minute) // 11:00 → slots 11:10..12:00 = 6

	cycles, newStamp := catchupCycles(sched, last.Unix(), now, maxCatchupCycles)
	if cycles != 6 {
		t.Fatalf("downtime cycles = %d, want 6", cycles)
	}
	if newStamp != now.Unix() {
		t.Fatalf("downtime newStamp = %d, want %d", newStamp, now.Unix())
	}
}

// A very long outage is capped at maxCatchupCycles, and the stamp advances by ONLY the applied
// cycles (so it still trails now — the next fire continues the catch-up, nothing is dropped).
func TestCatchupCycles_CapsLongOutage(t *testing.T) {
	sched := mustSched(t, "*/10 * * * *")
	now := time.Date(2026, 1, 1, 12, 0, 0, 0, time.Local)
	// Far enough back that the due count exceeds the cap.
	last := now.Add(-time.Duration(maxCatchupCycles+100) * 10 * time.Minute)

	cycles, newStamp := catchupCycles(sched, last.Unix(), now, maxCatchupCycles)
	if cycles != maxCatchupCycles {
		t.Fatalf("capped cycles = %d, want %d", cycles, maxCatchupCycles)
	}
	// Stamp advanced by exactly cap*10min from last → still well before now (leftover deferred).
	wantStamp := last.Add(time.Duration(maxCatchupCycles) * 10 * time.Minute).Unix()
	if newStamp != wantStamp {
		t.Fatalf("capped newStamp = %d, want %d", newStamp, wantStamp)
	}
	if newStamp >= now.Unix() {
		t.Fatalf("capped newStamp %d should still trail now %d", newStamp, now.Unix())
	}
}

// End-to-end through the REAL per-server handler (runTradePricePercentForServer): a stamp 6
// intervals (60 min) in the past makes ONE fire apply 6 catch-up cycles, reverting the seeded
// percent STRICTLY further toward 100 than a single-fire (10-min-ago stamp) run, and advancing
// the stamp to now. Drives the in-memory wredis + the synthetic Port/Goods graph; the global cvar
// is set so the handler's cvar.Var() read sees the staged tuning.
func TestRunTradePricePercentForServer_CatchesUpMissedCycles(t *testing.T) {
	defer seedCycleCms(t, 100)()
	defer wredis.UseInMemoryHashBackendForTest()()

	prevCvar := cvar.Var()
	cvar.SetVar(&cvar.FConfigVar{TradePricePercent: cycleCvar()})
	defer cvar.SetVar(prevCvar)

	ctx := context.Background()
	sched := mustSched(t, "*/10 * * * *")
	now := time.Date(2026, 1, 1, 12, 0, 0, 0, time.Local)
	srv := &wdb.FServer{ServerId: tcServerId, Population: int(cycleCvar().CcuBase)}

	// Fresh-seed the percent at 190 and the stamp `minutesAgo` before now, then run ONE fire.
	// The same `now` for both runs ⇒ the same wall-clock RNG seed, so the 6-cycle run's first
	// cycle is identical to the 1-cycle run's only cycle — the extra 5 cycles are the catch-up.
	runOnce := func(minutesAgo int) (percent int32, stamp int64) {
		if err := genv.TradeWorldStore.SetPortPercents(ctx, tcServerId, tcWalkPort,
			map[cms.FGoodsNo]float64{tcGoodsBand: 190}); err != nil {
			t.Fatalf("seed percent: %v", err)
		}
		if err := genv.TradeWorldStore.SetTradePricePercentLastAdvanced(ctx, tcServerId,
			now.Add(-time.Duration(minutesAgo)*time.Minute).Unix()); err != nil {
			t.Fatalf("seed stamp: %v", err)
		}
		if err := runTradePricePercentForServer(srv, sched, now); err != nil {
			t.Fatalf("handler: %v", err)
		}
		return genv.TradeWorldStore.GetPercent(ctx, tcServerId, tcWalkPort, tcGoodsBand),
			genv.TradeWorldStore.GetTradePricePercentLastAdvanced(ctx, tcServerId)
	}

	onePct, oneStamp := runOnce(10) // 1 cycle due
	sixPct, sixStamp := runOnce(60) // 6 cycles due

	if onePct >= 190 || sixPct >= 190 {
		t.Fatalf("expected reversion below seed 190: one=%d six=%d", onePct, sixPct)
	}
	if sixPct < 50 || sixPct > 200 {
		t.Fatalf("six-cycle percent %d escaped band [50,200]", sixPct)
	}
	if sixPct >= onePct {
		t.Fatalf("catch-up applied no extra reversion: six=%d should be < one=%d", sixPct, onePct)
	}
	// Both fires land the stamp on now (a 10-min boundary): the 10-min-ago case's single slot and
	// the 60-min-ago case's sixth slot both coincide with now.
	if oneStamp != now.Unix() || sixStamp != now.Unix() {
		t.Fatalf("stamp not advanced to now: one=%d six=%d now=%d", oneStamp, sixStamp, now.Unix())
	}
}

// End-to-end first run: NO stamp present ⇒ the handler anchors the stamp to now and runs exactly
// one cycle (no retro-advance against a brand-new / never-stamped server).
func TestRunTradePricePercentForServer_FirstRunAnchors(t *testing.T) {
	defer seedCycleCms(t, 100)()
	defer wredis.UseInMemoryHashBackendForTest()()

	prevCvar := cvar.Var()
	cvar.SetVar(&cvar.FConfigVar{TradePricePercent: cycleCvar()})
	defer cvar.SetVar(prevCvar)

	ctx := context.Background()
	sched := mustSched(t, "*/10 * * * *")
	now := time.Date(2026, 1, 1, 12, 0, 0, 0, time.Local)
	srv := &wdb.FServer{ServerId: tcServerId, Population: int(cycleCvar().CcuBase)}

	if err := genv.TradeWorldStore.SetPortPercents(ctx, tcServerId, tcWalkPort,
		map[cms.FGoodsNo]float64{tcGoodsBand: 190}); err != nil {
		t.Fatalf("seed percent: %v", err)
	}
	// No stamp set ⇒ absent ⇒ first run.
	if err := runTradePricePercentForServer(srv, sched, now); err != nil {
		t.Fatalf("handler: %v", err)
	}
	if stamp := genv.TradeWorldStore.GetTradePricePercentLastAdvanced(ctx, tcServerId); stamp != now.Unix() {
		t.Fatalf("first-run stamp = %d, want now %d (anchored, one cycle)", stamp, now.Unix())
	}
}
