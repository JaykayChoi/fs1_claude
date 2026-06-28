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
