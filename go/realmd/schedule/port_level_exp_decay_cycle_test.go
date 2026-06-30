package schedule

// Tests the phase-6 PortLevel commerce-exp decay cycle (port_level_exp_decay_cycle.go) against the
// in-memory wredis backend + the synthetic Port graph from price_percent_mean_reversion_cycle_test.go
// (seedCycleCms: settlement port 1 + tcWalkPort 880005). Commerce is seeded/read through the
// EXPORTED genv.TownWorldStore.{SetCommerce,GetCommerce}; the exp→level table is seeded into
// cms.PortLevelArr.

import (
	"context"
	"testing"

	"fs1/cms"
	"fs1/common/wredis"
	"fs1/lobbyd/genv"
)

// seedDecayPortLevels installs the real CmsPortLevelTable thresholds (lv1..lv10) into
// cms.PortLevelArr and returns a restore func (local to the schedule test package).
func seedDecayPortLevels(t *testing.T) func() {
	t.Helper()
	prev := cms.PortLevelArr
	thresholds := []int32{0, 100, 300, 600, 1000, 1500, 2100, 2800, 3600, 4500}
	rows := make(cms.FPortLevelArr, 0, len(thresholds))
	for i, req := range thresholds {
		rows = append(rows, &cms.FPortLevelRow{No: cms.FPortLevelNo(i + 1), RequiredTotalExp: req})
	}
	cms.PortLevelArr = rows
	return func() { cms.PortLevelArr = prev }
}

// TestRunPortLevelExpDecayCycle_DecaysAndDropsLevel — one cycle decays the walk port's exp by
// ceil(exp×permille/1000) and recomputes a possibly-lower level; the settlement port (No 1) is
// EXCLUDED (never decayed). Walk port starts {lv6, exp1500}; permille 1 ⇒ dec ceil(1.5)=2 ⇒ exp1498,
// which is below the lv6 threshold (1500) ⇒ level drops to 5.
func TestRunPortLevelExpDecayCycle_DecaysAndDropsLevel(t *testing.T) {
	defer seedCycleCms(t, 100)()
	defer seedDecayPortLevels(t)()
	defer wredis.UseInMemoryHashBackendForTest()()
	ctx := context.Background()

	if err := genv.TownWorldStore.SetCommerce(ctx, tcServerId, tcWalkPort, 6, 1500); err != nil {
		t.Fatalf("seed walk commerce: %v", err)
	}
	// Settlement port also seeded — it must be left untouched (excluded from the cycle).
	if err := genv.TownWorldStore.SetCommerce(ctx, tcServerId, tcSettlePort, 5, 1000); err != nil {
		t.Fatalf("seed settle commerce: %v", err)
	}

	decayed, err := RunPortLevelExpDecayCycle(ctx, tcServerId, 1)
	if err != nil {
		t.Fatalf("decay cycle: %v", err)
	}
	if decayed != 1 {
		t.Fatalf("decayed count: want 1 (walk only), got %d", decayed)
	}

	w := genv.TownWorldStore.GetCommerce(ctx, tcServerId, tcWalkPort)
	if w.Exp != 1498 || w.Level != 5 {
		t.Fatalf("walk after decay: want {lv5 exp1498}, got {lv%d exp%d}", w.Level, w.Exp)
	}
	s := genv.TownWorldStore.GetCommerce(ctx, tcServerId, tcSettlePort)
	if s.Exp != 1000 || s.Level != 5 {
		t.Fatalf("settlement must be untouched: want {lv5 exp1000}, got {lv%d exp%d}", s.Level, s.Exp)
	}
}

// TestRunPortLevelExpDecayCycle_ZeroPermilleNoop — permille 0 (disabled/misconfigured) decays
// nothing.
func TestRunPortLevelExpDecayCycle_ZeroPermilleNoop(t *testing.T) {
	defer seedCycleCms(t, 100)()
	defer seedDecayPortLevels(t)()
	defer wredis.UseInMemoryHashBackendForTest()()
	ctx := context.Background()

	if err := genv.TownWorldStore.SetCommerce(ctx, tcServerId, tcWalkPort, 6, 1500); err != nil {
		t.Fatalf("seed: %v", err)
	}
	decayed, err := RunPortLevelExpDecayCycle(ctx, tcServerId, 0)
	if err != nil || decayed != 0 {
		t.Fatalf("permille 0: want (0, nil), got (%d, %v)", decayed, err)
	}
	w := genv.TownWorldStore.GetCommerce(ctx, tcServerId, tcWalkPort)
	if w.Exp != 1500 || w.Level != 6 {
		t.Fatalf("no-op decay: want {lv6 exp1500}, got {lv%d exp%d}", w.Level, w.Exp)
	}
}

// TestRunPortLevelExpDecayCycle_ZeroExpSkipped — a port already at exp 0 is skipped (no write, not
// counted) and stays at the floor level 1.
func TestRunPortLevelExpDecayCycle_ZeroExpSkipped(t *testing.T) {
	defer seedCycleCms(t, 100)()
	defer seedDecayPortLevels(t)()
	defer wredis.UseInMemoryHashBackendForTest()()
	ctx := context.Background()

	// No commerce written for the walk port ⇒ default {lv1, exp0}. Decay must skip it.
	decayed, err := RunPortLevelExpDecayCycle(ctx, tcServerId, 100)
	if err != nil || decayed != 0 {
		t.Fatalf("exp 0: want (0, nil), got (%d, %v)", decayed, err)
	}
	w := genv.TownWorldStore.GetCommerce(ctx, tcServerId, tcWalkPort)
	if w.Exp != 0 || w.Level != 1 {
		t.Fatalf("zero-exp port: want {lv1 exp0}, got {lv%d exp%d}", w.Level, w.Exp)
	}
}

// TestRunPortLevelExpDecayCycle_MultiCycleCompounds — running the cycle repeatedly compounds the
// decay (each cycle decays the ALREADY-decayed exp), so the exp strictly decreases each cycle until
// it converges toward 0 / level 1. exp 1000, permille 100 ⇒ 900 → 810 → 729.
func TestRunPortLevelExpDecayCycle_MultiCycleCompounds(t *testing.T) {
	defer seedCycleCms(t, 100)()
	defer seedDecayPortLevels(t)()
	defer wredis.UseInMemoryHashBackendForTest()()
	ctx := context.Background()

	if err := genv.TownWorldStore.SetCommerce(ctx, tcServerId, tcWalkPort, 5, 1000); err != nil {
		t.Fatalf("seed: %v", err)
	}
	for _, want := range []int32{900, 810, 729} {
		if _, err := RunPortLevelExpDecayCycle(ctx, tcServerId, 100); err != nil {
			t.Fatalf("decay cycle: %v", err)
		}
		if got := genv.TownWorldStore.GetCommerce(ctx, tcServerId, tcWalkPort).Exp; got != want {
			t.Fatalf("compound decay: want exp %d, got %d", want, got)
		}
	}
}

// TestRunPortLevelExpDecayCycle_FullPermilleZerosInOneCycle — permille 1000 (=1.0) decays the WHOLE
// exp in a single cycle (dec = ceil(exp×1000/1000) = exp), dropping the port to exp 0 / level 1.
func TestRunPortLevelExpDecayCycle_FullPermilleZerosInOneCycle(t *testing.T) {
	defer seedCycleCms(t, 100)()
	defer seedDecayPortLevels(t)()
	defer wredis.UseInMemoryHashBackendForTest()()
	ctx := context.Background()

	if err := genv.TownWorldStore.SetCommerce(ctx, tcServerId, tcWalkPort, 8, 2800); err != nil {
		t.Fatalf("seed: %v", err)
	}
	if _, err := RunPortLevelExpDecayCycle(ctx, tcServerId, 1000); err != nil {
		t.Fatalf("decay cycle: %v", err)
	}
	if w := genv.TownWorldStore.GetCommerce(ctx, tcServerId, tcWalkPort); w.Exp != 0 || w.Level != 1 {
		t.Fatalf("full-permille decay: want {lv1 exp0}, got {lv%d exp%d}", w.Level, w.Exp)
	}
}
