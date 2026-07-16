package friend

import (
	"fs1/cms"
	"testing"
	"time"
)

// TestComputeHelpBoostWindow pins the boost-window accumulation formula the client + localbackend
// twin MUST mirror (LocalFriendBackend + the SettleBoosted seam):
//   - fresh streak: boostStart = now, newExpire = now + FriendHelpBuffUnitSec.
//   - active top-up under the cap: boostStart UNCHANGED, newExpire = prevExpire + Unit.
//   - active top-up that would exceed the cap: newExpire clamped to now + FriendHelpBuffMaxSec.
func TestComputeHelpBoostWindow(t *testing.T) {
	now := time.Unix(1_700_000_000, 0)
	unit := time.Duration(cms.FriendHelpBuffUnitSec) * time.Second
	maxCap := now.Add(time.Duration(cms.FriendHelpBuffMaxSec) * time.Second)

	// (1) No prior boost (both zero) → fresh streak.
	start, expire := computeHelpBoostWindow(time.Time{}, time.Time{}, now)
	if !start.Equal(now) || !expire.Equal(now.Add(unit)) {
		t.Fatalf("fresh: got start=%v expire=%v, want start=%v expire=%v",
			start, expire, now, now.Add(unit))
	}

	// (2) Expired boost (prevExpire <= now) → fresh streak, prior start ignored.
	prevStart := now.Add(-100 * time.Hour)
	prevExpire := now.Add(-time.Second)
	start, expire = computeHelpBoostWindow(prevStart, prevExpire, now)
	if !start.Equal(now) || !expire.Equal(now.Add(unit)) {
		t.Fatalf("expired: got start=%v expire=%v, want fresh start=%v expire=%v",
			start, expire, now, now.Add(unit))
	}

	// (3) Active top-up under the cap: start unchanged, expiry advances by one Unit.
	origStart := now.Add(-500 * time.Second)
	activeExpire := now.Add(1000 * time.Second)
	start, expire = computeHelpBoostWindow(origStart, activeExpire, now)
	if !start.Equal(origStart) {
		t.Fatalf("active top-up: start changed: got %v, want %v (streak start unchanged)", start, origStart)
	}
	if !expire.Equal(activeExpire.Add(unit)) {
		t.Fatalf("active top-up: got expire=%v, want %v", expire, activeExpire.Add(unit))
	}

	// (4) Active top-up that would exceed the cap → clamped to now + Max.
	nearCapExpire := now.Add(time.Duration(cms.FriendHelpBuffMaxSec-1000) * time.Second)
	start, expire = computeHelpBoostWindow(origStart, nearCapExpire, now)
	if !start.Equal(origStart) {
		t.Fatalf("cap top-up: start changed: got %v, want %v", start, origStart)
	}
	if !expire.Equal(maxCap) {
		t.Fatalf("cap top-up: got expire=%v, want clamped %v", expire, maxCap)
	}
}

// TestFriendHelpAcceptThreshold documents the derived accept threshold (Max − Unit = 28800): a help
// is rejected (CodeFriendHelpBoostFull) only when the facility's remaining boost EXCEEDS this. The
// client mirrors the same derivation (no constant).
func TestFriendHelpAcceptThreshold(t *testing.T) {
	got := int64(cms.FriendHelpBuffMaxSec - cms.FriendHelpBuffUnitSec)
	if got != 28800 {
		t.Fatalf("accept threshold = %d, want 28800 (Max %d − Unit %d)",
			got, cms.FriendHelpBuffMaxSec, cms.FriendHelpBuffUnitSec)
	}
}

// TestEffectiveDailyCount checks the reset-boundary logic: a counter stamped before the current
// boundary has lapsed (reads 0); one stamped at/after it stands; a zero time (no row) reads 0.
func TestEffectiveDailyCount(t *testing.T) {
	boundary := time.Unix(1_700_000_000, 0)

	if got := effectiveDailyCount(5, boundary.Add(-time.Second), boundary); got != 0 {
		t.Fatalf("lapsed counter should read 0, got %d", got)
	}
	if got := effectiveDailyCount(5, boundary, boundary); got != 5 {
		t.Fatalf("counter stamped at the boundary should stand, got %d", got)
	}
	if got := effectiveDailyCount(5, boundary.Add(time.Hour), boundary); got != 5 {
		t.Fatalf("counter stamped after the boundary should stand, got %d", got)
	}
	if got := effectiveDailyCount(0, time.Time{}, boundary); got != 0 {
		t.Fatalf("no row (zero time) should read 0, got %d", got)
	}
}

// TestCurrentDailyResetBoundary verifies the boundary invariant: boundary <= now < boundary+24h and
// the boundary is aligned to the reset hour (minute/second zero).
func TestCurrentDailyResetBoundary(t *testing.T) {
	now := time.Date(2026, 7, 16, 14, 30, 0, 0, time.Local)
	b := currentDailyResetBoundary(now)
	if b.After(now) {
		t.Fatalf("boundary %v must not be after now %v", b, now)
	}
	if !now.Before(b.Add(24 * time.Hour)) {
		t.Fatalf("now %v must be before boundary+24h (%v)", now, b.Add(24*time.Hour))
	}
	if b.Minute() != 0 || b.Second() != 0 {
		t.Fatalf("boundary %v must be aligned to the hour", b)
	}
}
