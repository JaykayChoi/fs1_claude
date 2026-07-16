package facility

import (
	"fs1/cms"
	"testing"
	"time"
)

// TestSettleBoosted covers the friend-help boost primitive (ADR A′). It assumes the CMS constant
// FriendHelpDurationReductionPermille = 100 (10% faster), so a 100s normal cycle boosts to 90s.
// Each case asserts BOTH the cycle count and the exact newStart (the zero-drift guarantee).
func TestSettleBoosted(t *testing.T) {
	if cms.FriendHelpDurationReductionPermille != 100 {
		t.Skipf("test tuned for reduction 100‰, got %d", cms.FriendHelpDurationReductionPermille)
	}
	const dur = int32(100) // normal cycle 100s → boosted 90s
	start := time.Unix(1_000_000, 0)
	off := func(sec int64) int64 { return start.Unix() + sec } // absolute now = start + sec
	noWin := time.Time{}

	// 1. No boost window ⇒ byte-identical to computeTimeCount + the classic constant advance.
	if n, ns := settleBoosted(start, dur, noWin, noWin, off(550)); n != 5 || ns.Unix() != off(500) {
		t.Errorf("no-boost = (%d, +%d), want (5, +500)", n, ns.Unix()-start.Unix())
	}
	if n, _ := settleBoosted(start, dur, noWin, noWin, off(550)); n != computeTimeCount(start, dur, off(550)) {
		t.Error("no-boost cycle count must equal computeTimeCount")
	}

	// 2. Whole span inside the window ⇒ every cycle boosted (90s): floor(550/90)=6, newStart +540.
	if n, ns := settleBoosted(start, dur, start, start.Add(10000*time.Second), off(550)); n != 6 || ns.Unix() != off(540) {
		t.Errorf("full-boost = (%d, +%d), want (6, +540)", n, ns.Unix()-start.Unix())
	}

	// 3. Retroactive-boost PREVENTION: boost starts 300s AFTER producing_start. The first 3 cycles
	//    (starts 0,100,200 < boostStart) run NORMAL; cycles from 300 run boosted. Expect 3 normal +
	//    2 boosted = 5, newStart +480. If the window lacked a start bound this would over-boost.
	if n, ns := settleBoosted(start, dur, start.Add(300*time.Second), start.Add(10000*time.Second), off(550)); n != 5 || ns.Unix() != off(480) {
		t.Errorf("retro-prevention = (%d, +%d), want (5, +480)", n, ns.Unix()-start.Unix())
	}

	// 4. Offline gap straddling boostExpire: window [start, start+200). Cycles starting <200 boosted
	//    (0,90,180 → 3), then normal (270,370 → 2). Total 5, newStart +470.
	straddleStart := start
	straddleExpire := start.Add(200 * time.Second)
	n, ns := settleBoosted(start, dur, straddleStart, straddleExpire, off(550))
	if n != 5 || ns.Unix() != off(470) {
		t.Errorf("straddle = (%d, +%d), want (5, +470)", n, ns.Unix()-start.Unix())
	}

	// 5. Zero drift: re-settling from the returned newStart with the SAME window and now yields 0
	//    additional cycles (no double count on the next settle — the AC the plan calls out).
	if n2, _ := settleBoosted(ns, dur, straddleStart, straddleExpire, off(550)); n2 != 0 {
		t.Errorf("drift: re-settle from newStart gave %d cycles, want 0", n2)
	}

	// 6. Boost entirely in the future ⇒ all cycles normal (boost never reached before now).
	if n, ns := settleBoosted(start, dur, start.Add(100000*time.Second), start.Add(200000*time.Second), off(550)); n != 5 || ns.Unix() != off(500) {
		t.Errorf("future-boost = (%d, +%d), want (5, +500)", n, ns.Unix()-start.Unix())
	}

	// 7. Boost already expired before producing_start ⇒ all normal.
	if n, _ := settleBoosted(start, dur, start.Add(-1000*time.Second), start.Add(-500*time.Second), off(550)); n != 5 {
		t.Errorf("expired-boost cycles = %d, want 5", n)
	}

	// 8. Degenerate guards: zero start, non-positive duration, now<=start ⇒ (0, start).
	if n, ns := settleBoosted(time.Time{}, dur, noWin, noWin, off(550)); n != 0 || !ns.IsZero() {
		t.Errorf("zero-start = (%d, %v), want (0, zero)", n, ns)
	}
	if n, _ := settleBoosted(start, 0, noWin, noWin, off(550)); n != 0 {
		t.Errorf("zero-duration cycles = %d, want 0", n)
	}
	if n, ns := settleBoosted(start, dur, noWin, noWin, start.Unix()); n != 0 || !ns.Equal(start) {
		t.Errorf("now==start = (%d, +%d), want (0, +0)", n, ns.Unix()-start.Unix())
	}

	// 9. Perf/DoS guard: a long offline gap with a tiny fast recipe must return quickly (O(1) — the
	//    three segments are division, never a per-cycle loop). 10 years at 1s cycles = ~315M cycles.
	tenYears := int64(10 * 365 * 24 * 3600)
	if n, _ := settleBoosted(start, 1, start.Add(time.Hour), start.Add(3*time.Hour), off(tenYears)); n <= 0 {
		t.Errorf("long-gap cycles = %d, want > 0 (and must be instant)", n)
	}
}
