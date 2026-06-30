package schedule

// Tests the phase-6 PortLevel exp-decay per-server HANDLER (port_level_exp_decay_job.go's
// runPortLevelExpDecayForServer) end-to-end through the REAL handler: stamp-driven downtime
// catch-up, first-run anchoring, and the cvar permille read. Decay is deterministic (no RNG), so
// the catch-up is asserted on EXACT compounded exp values. Reuses the synthetic Port graph
// (seedCycleCms / tcWalkPort) + the PortLevel thresholds (seedDecayPortLevels) and the shared
// mustSched / cvar-staging pattern from price_percent_catchup_test.go.

import (
	"context"
	"testing"
	"time"

	"fs1/common/wredis"
	"fs1/cvar"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/wdb"
)

// decayCvar returns a cvar with ONLY the phase-6 decay permille set (the handler reads nothing
// else). permille 100 (=0.1) gives a visible, exactly-computable per-cycle drop.
func decayCvar(permille int) cvar.FConfigVar {
	return cvar.FConfigVar{Town: cvar.FTownCvar{
		PortLevelExpDecay: cvar.FPortLevelExpDecayCvar{Permille: permille},
	}}
}

// TestRunPortLevelExpDecayForServer_CatchesUpMissedCycles — a stamp 24h (3×8h intervals) in the
// past makes ONE fire apply 3 compounded decay cycles, dropping the seeded exp STRICTLY further
// than a single-fire (8h-ago stamp) run, and advancing the stamp to now. Decay is deterministic so
// the exact values are asserted: exp 1000, permille 100 ⇒ 1 cycle 900; 3 cycles 900→810→729.
func TestRunPortLevelExpDecayForServer_CatchesUpMissedCycles(t *testing.T) {
	defer seedCycleCms(t, 100)()
	defer seedDecayPortLevels(t)()
	defer wredis.UseInMemoryHashBackendForTest()()

	prevCvar := cvar.Var()
	cv := decayCvar(100)
	cvar.SetVar(&cv)
	defer cvar.SetVar(prevCvar)

	ctx := context.Background()
	sched := mustSched(t, "@every 8h")
	now := time.Date(2026, 1, 1, 0, 0, 0, 0, time.Local)
	srv := &wdb.FServer{ServerId: tcServerId, Population: 1000}

	// runOnce seeds exp 1000 + the stamp `hoursAgo` before now, runs ONE fire, and returns the
	// decayed exp + the new stamp.
	runOnce := func(hoursAgo int) (exp int32, stamp int64) {
		if err := genv.TownWorldStore.SetCommerce(ctx, tcServerId, tcWalkPort, 5, 1000); err != nil {
			t.Fatalf("seed commerce: %v", err)
		}
		if err := genv.TownWorldStore.SetTownExpDecayLastAdvanced(ctx, tcServerId,
			now.Add(-time.Duration(hoursAgo)*time.Hour).Unix()); err != nil {
			t.Fatalf("seed stamp: %v", err)
		}
		if err := runPortLevelExpDecayForServer(srv, sched, now); err != nil {
			t.Fatalf("handler: %v", err)
		}
		c := genv.TownWorldStore.GetCommerce(ctx, tcServerId, tcWalkPort)
		return c.Exp, genv.TownWorldStore.GetTownExpDecayLastAdvanced(ctx, tcServerId)
	}

	oneExp, oneStamp := runOnce(8)  // 1 cycle due  ⇒ 900
	threeExp, threeStamp := runOnce(24) // 3 cycles due ⇒ 729

	if oneExp != 900 {
		t.Fatalf("1-cycle decay: want exp 900, got %d", oneExp)
	}
	if threeExp != 729 {
		t.Fatalf("3-cycle decay: want exp 729 (900→810→729), got %d", threeExp)
	}
	if threeExp >= oneExp {
		t.Fatalf("catch-up applied no extra decay: three=%d should be < one=%d", threeExp, oneExp)
	}
	if oneStamp != now.Unix() || threeStamp != now.Unix() {
		t.Fatalf("stamp not advanced to now: one=%d three=%d now=%d", oneStamp, threeStamp, now.Unix())
	}
}

// TestRunPortLevelExpDecayForServer_FirstRunAnchors — no stamp present ⇒ the handler anchors the
// stamp to now and runs exactly ONE cycle (no retro-decay against a never-stamped server).
func TestRunPortLevelExpDecayForServer_FirstRunAnchors(t *testing.T) {
	defer seedCycleCms(t, 100)()
	defer seedDecayPortLevels(t)()
	defer wredis.UseInMemoryHashBackendForTest()()

	prevCvar := cvar.Var()
	cv := decayCvar(100)
	cvar.SetVar(&cv)
	defer cvar.SetVar(prevCvar)

	ctx := context.Background()
	sched := mustSched(t, "@every 8h")
	now := time.Date(2026, 1, 1, 0, 0, 0, 0, time.Local)
	srv := &wdb.FServer{ServerId: tcServerId, Population: 1000}

	if err := genv.TownWorldStore.SetCommerce(ctx, tcServerId, tcWalkPort, 5, 1000); err != nil {
		t.Fatalf("seed commerce: %v", err)
	}
	// No stamp set ⇒ absent ⇒ first run: anchor + exactly one cycle (1000 → 900).
	if err := runPortLevelExpDecayForServer(srv, sched, now); err != nil {
		t.Fatalf("handler: %v", err)
	}
	if c := genv.TownWorldStore.GetCommerce(ctx, tcServerId, tcWalkPort); c.Exp != 900 {
		t.Fatalf("first-run: want one cycle exp 900, got %d", c.Exp)
	}
	if stamp := genv.TownWorldStore.GetTownExpDecayLastAdvanced(ctx, tcServerId); stamp != now.Unix() {
		t.Fatalf("first-run stamp = %d, want now %d (anchored)", stamp, now.Unix())
	}
}

// TestRunPortLevelExpDecayForServer_ZeroPermilleNoop — permille 0 (disabled) leaves the exp
// untouched even with many cycles due, but STILL advances the stamp (so it does not perpetually
// re-run the same window once decay is re-enabled).
func TestRunPortLevelExpDecayForServer_ZeroPermilleNoop(t *testing.T) {
	defer seedCycleCms(t, 100)()
	defer seedDecayPortLevels(t)()
	defer wredis.UseInMemoryHashBackendForTest()()

	prevCvar := cvar.Var()
	cv := decayCvar(0)
	cvar.SetVar(&cv)
	defer cvar.SetVar(prevCvar)

	ctx := context.Background()
	sched := mustSched(t, "@every 8h")
	now := time.Date(2026, 1, 1, 0, 0, 0, 0, time.Local)
	srv := &wdb.FServer{ServerId: tcServerId, Population: 1000}

	if err := genv.TownWorldStore.SetCommerce(ctx, tcServerId, tcWalkPort, 5, 1000); err != nil {
		t.Fatalf("seed commerce: %v", err)
	}
	if err := genv.TownWorldStore.SetTownExpDecayLastAdvanced(ctx, tcServerId,
		now.Add(-24*time.Hour).Unix()); err != nil {
		t.Fatalf("seed stamp: %v", err)
	}
	if err := runPortLevelExpDecayForServer(srv, sched, now); err != nil {
		t.Fatalf("handler: %v", err)
	}
	if c := genv.TownWorldStore.GetCommerce(ctx, tcServerId, tcWalkPort); c.Exp != 1000 || c.Level != 5 {
		t.Fatalf("permille 0: want untouched {lv5 exp1000}, got {lv%d exp%d}", c.Level, c.Exp)
	}
	if stamp := genv.TownWorldStore.GetTownExpDecayLastAdvanced(ctx, tcServerId); stamp != now.Unix() {
		t.Fatalf("permille 0 must still advance stamp: got %d, want now %d", stamp, now.Unix())
	}
}
