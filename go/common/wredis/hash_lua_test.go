package wredis

import (
	"context"
	"testing"

	"github.com/alicebob/miniredis/v2"
)

// TestAccumClampScripts_RealLua runs the ACTUAL Lua scripts (accumClampScript +
// accumClampBatchScript) against an in-process miniredis through the real go-redis client —
// NOT the in-memory hash mirror. This is the only path that exercises the Go↔Lua ARGV
// contract end to end, so an arg-packing mismatch (e.g. omitting `field`, which makes the
// single-field impact writer a silent no-op against real Redis while the mirror-based tests
// still pass) fails here. No Docker / external Redis needed.
func TestAccumClampScripts_RealLua(t *testing.T) {
	mr, err := miniredis.Run()
	if err != nil {
		t.Fatalf("miniredis.Run: %v", err)
	}
	defer mr.Close()

	if err := Init(&FConfig{Addr: mr.Addr()}); err != nil {
		t.Fatalf("wredis.Init(miniredis): %v", err)
	}
	defer Close()

	// Make sure the real-client path is taken (no in-memory backend installed).
	if hashBackend() != nil {
		t.Fatal("in-memory hash backend unexpectedly installed — this test must hit the real Lua")
	}

	ctx := context.Background()
	const key, field = "tradePricePercents:1:5", "12"

	// --- single-field impact writer (accumClampScript) ---

	// Absent field defaults to 100, +5 → 105. (Fails if `field` is not passed as ARGV[1]:
	// the script would HGET a field named by the delta string and the arithmetic would be
	// wrong / error — the exact C1 regression this test guards.)
	got, err := HAccumulateClampFloat(ctx, key, field, 5, 50, 200, 100)
	if err != nil {
		t.Fatalf("single absent+5 (real Lua): %v", err)
	}
	if got != 105 {
		t.Fatalf("single absent+5: got %v, want 105", got)
	}
	// It must have written THE field we asked for (not some delta-named field).
	if raw, herr := HGet(ctx, key, field); herr != nil || raw == "" {
		t.Fatalf("single did not write field %q (arg-packing bug?): raw=%q err=%v", field, raw, herr)
	}
	// Additive over the live value + clamp hi.
	if got, _ = HAccumulateClampFloat(ctx, key, field, 1000, 50, 200, 100); got != 200 {
		t.Fatalf("single clamp hi: got %v, want 200", got)
	}
	// Clamp lo.
	if got, _ = HAccumulateClampFloat(ctx, key, field, -1000, 50, 200, 100); got != 50 {
		t.Fatalf("single clamp lo: got %v, want 50", got)
	}
	// Corrupt stored value falls back to default (not a script error).
	if err := HSet(ctx, key, field, "garbage"); err != nil {
		t.Fatalf("seed corrupt: %v", err)
	}
	if got, err = HAccumulateClampFloat(ctx, key, field, 7, 50, 200, 100); err != nil || got != 107 {
		t.Fatalf("single corrupt→default+7: got %v err %v, want 107", got, err)
	}

	// --- batched cron writer (accumClampBatchScript) ---

	mr.FlushAll()
	if err := HSet(ctx, key, field, "130"); err != nil {
		t.Fatalf("seed 130: %v", err)
	}
	err = HAccumulateClampFloatBatch(ctx, key, []FAccumClampItem{
		{Field: field, Delta: -3, Lo: 50, Hi: 200},  // 130-3 → 127
		{Field: "99", Delta: 5, Lo: 50, Hi: 150},    // absent→100+5 → 105
		{Field: "77", Delta: 1000, Lo: 50, Hi: 140}, // absent→100+1000 → clamp 140
	}, 100)
	if err != nil {
		t.Fatalf("batch (real Lua): %v", err)
	}
	if v := hgetFloat(t, key, field); v != 127 {
		t.Fatalf("batch field 12: got %v, want 127", v)
	}
	if v := hgetFloat(t, key, "99"); v != 105 {
		t.Fatalf("batch field 99: got %v, want 105", v)
	}
	if v := hgetFloat(t, key, "77"); v != 140 {
		t.Fatalf("batch field 77: got %v, want 140 (clamped)", v)
	}

	// --- cron↔impact compose through REAL Lua: an impact write between the cron's read and
	//     its apply is preserved (the phase-4 lost-update fix). ---
	mr.FlushAll()
	if err := HSet(ctx, key, field, "130"); err != nil {
		t.Fatalf("seed 130: %v", err)
	}
	// impact buy +5 (single script) lands first → 135.
	if got, _ = HAccumulateClampFloat(ctx, key, field, 5, 50, 200, 100); got != 135 {
		t.Fatalf("compose impact +5: got %v, want 135", got)
	}
	// cron applies its DELTA (next 127 − cur 130 = −3) over the live 135 → 132 (buy survives).
	if err := HAccumulateClampFloatBatch(ctx, key,
		[]FAccumClampItem{{Field: field, Delta: -3, Lo: 50, Hi: 200}}, 100); err != nil {
		t.Fatalf("compose cron delta: %v", err)
	}
	if v := hgetFloat(t, key, field); v != 132 {
		t.Fatalf("compose: got %v, want 132 (impact +5 survived cron −3); 127 here = lost update", v)
	}
}

// TestTieredIntScripts_RealLua runs the ACTUAL tiered-int Lua scripts
// (addClampIntTierScript + decayPermilleTierScript) against miniredis through the real
// go-redis client — the only path exercising the Go↔Lua ARGV packing and the integer
// reply decoding end to end (the genv commerce tests run on the in-memory mirror).
func TestTieredIntScripts_RealLua(t *testing.T) {
	mr, err := miniredis.Run()
	if err != nil {
		t.Fatalf("miniredis.Run: %v", err)
	}
	defer mr.Close()

	if err := Init(&FConfig{Addr: mr.Addr()}); err != nil {
		t.Fatalf("wredis.Init(miniredis): %v", err)
	}
	defer Close()

	if hashBackend() != nil {
		t.Fatal("in-memory hash backend unexpectedly installed — this test must hit the real Lua")
	}

	ctx := context.Background()
	const key = "townCommerce:1:880005"
	cuts := []FTierCut{{Tier: 1, MinValue: 0}, {Tier: 2, MinValue: 100}, {Tier: 3, MinValue: 300}}

	// --- addClampIntTierScript ---

	// Absent value floors to lo(0), +150 → 150, tier 2; BOTH fields written.
	tier, v, err := HAddClampIntTier(ctx, key, "exp", "level", 150, 0, 4500, 1, cuts)
	if err != nil {
		t.Fatalf("add absent+150: %v", err)
	}
	if tier != 2 || v != 150 {
		t.Fatalf("add absent+150: got tier=%d v=%d, want tier=2 v=150", tier, v)
	}
	if raw, herr := HGet(ctx, key, "exp"); herr != nil || raw != "150" {
		t.Fatalf("value field not written: raw=%q err=%v", raw, herr)
	}
	if raw, herr := HGet(ctx, key, "level"); herr != nil || raw != "2" {
		t.Fatalf("tier field not written: raw=%q err=%v", raw, herr)
	}
	// Clamp hi + top tier.
	if tier, v, _ = HAddClampIntTier(ctx, key, "exp", "level", 100000, 0, 4500, 1, cuts); tier != 3 || v != 4500 {
		t.Fatalf("add clamp hi: got tier=%d v=%d, want tier=3 v=4500", tier, v)
	}
	// A stored value below lo (hand-edited negative) floors to lo BEFORE the add.
	if err := HSet(ctx, key, "exp", "-50"); err != nil {
		t.Fatalf("seed negative: %v", err)
	}
	if tier, v, _ = HAddClampIntTier(ctx, key, "exp", "level", 30, 0, 4500, 1, cuts); tier != 1 || v != 30 {
		t.Fatalf("add negative-floor+30: got tier=%d v=%d, want tier=1 v=30", tier, v)
	}
	// Corrupt stored value falls back to lo.
	if err := HSet(ctx, key, "exp", "garbage"); err != nil {
		t.Fatalf("seed corrupt: %v", err)
	}
	if tier, v, _ = HAddClampIntTier(ctx, key, "exp", "level", 120, 0, 4500, 1, cuts); tier != 2 || v != 120 {
		t.Fatalf("add corrupt→lo+120: got tier=%d v=%d, want tier=2 v=120", tier, v)
	}

	// --- decayPermilleTierScript ---

	mr.FlushAll()
	// Absent value: no-op, decayed=false, NOTHING materialized.
	tier, v, decayed, err := HDecayPermilleTier(ctx, key, "exp", "level", 100, 1, cuts)
	if err != nil {
		t.Fatalf("decay absent: %v", err)
	}
	if decayed || tier != 1 || v != 0 {
		t.Fatalf("decay absent: got tier=%d v=%d decayed=%v, want 1/0/false", tier, v, decayed)
	}
	if _, herr := HGet(ctx, key, "exp"); herr == nil {
		t.Fatal("decay no-op must not materialize the value field")
	}
	// Seed 1000, 100‰ ⇒ −ceil(1000×0.1)=−100 ⇒ 900, tier 3, decayed.
	if err := HSet(ctx, key, "exp", "1000"); err != nil {
		t.Fatalf("seed 1000: %v", err)
	}
	if tier, v, decayed, _ = HDecayPermilleTier(ctx, key, "exp", "level", 100, 1, cuts); !decayed || tier != 3 || v != 900 {
		t.Fatalf("decay 1000@100‰: got tier=%d v=%d decayed=%v, want 3/900/true", tier, v, decayed)
	}
	if raw, herr := HGet(ctx, key, "level"); herr != nil || raw != "3" {
		t.Fatalf("decay tier field not written: raw=%q err=%v", raw, herr)
	}
	// Ceil keeps decay >= 1 (3 @ 1‰ ⇒ −1 ⇒ 2), and the floor is 0 (5 @ 1000‰ ⇒ 0).
	if err := HSet(ctx, key, "exp", "3"); err != nil {
		t.Fatalf("seed 3: %v", err)
	}
	if _, v, decayed, _ = HDecayPermilleTier(ctx, key, "exp", "level", 1, 1, cuts); !decayed || v != 2 {
		t.Fatalf("decay 3@1‰: got v=%d decayed=%v, want 2/true", v, decayed)
	}
	if err := HSet(ctx, key, "exp", "5"); err != nil {
		t.Fatalf("seed 5: %v", err)
	}
	if tier, v, decayed, _ = HDecayPermilleTier(ctx, key, "exp", "level", 1000, 1, cuts); !decayed || tier != 1 || v != 0 {
		t.Fatalf("decay 5@1000‰: got tier=%d v=%d decayed=%v, want 1/0/true", tier, v, decayed)
	}

	// --- compose: add lands between decays and survives (the shared-hash contract) ---
	mr.FlushAll()
	if err := HSet(ctx, key, "exp", "300"); err != nil {
		t.Fatalf("seed 300: %v", err)
	}
	if _, v, _, _ = HDecayPermilleTier(ctx, key, "exp", "level", 100, 1, cuts); v != 270 {
		t.Fatalf("compose decay: got v=%d, want 270", v)
	}
	if _, v, _ = HAddClampIntTier(ctx, key, "exp", "level", 300, 0, 4500, 1, cuts); v != 570 {
		t.Fatalf("compose add over live: got v=%d, want 570 (270+300)", v)
	}
}
