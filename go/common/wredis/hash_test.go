package wredis

import (
	"context"
	"strconv"
	"testing"
)

// hgetFloat reads a field through the in-memory backend and parses it as a float — a tiny
// test helper so the assertions read the stored value the way the production read path does.
func hgetFloat(t *testing.T, key, field string) float64 {
	t.Helper()
	raw, err := HGet(context.Background(), key, field)
	if err != nil {
		t.Fatalf("HGet(%s,%s): %v", key, field, err)
	}
	v, perr := strconv.ParseFloat(raw, 64)
	if perr != nil {
		t.Fatalf("HGet(%s,%s) value %q not a float: %v", key, field, raw, perr)
	}
	return v
}

// TestHAccumulateClampFloat_DefaultAddClamp — the single-field impact writer: an absent field
// defaults to def then adds; additive across calls; clamps to [lo, hi] both ends.
func TestHAccumulateClampFloat_DefaultAddClamp(t *testing.T) {
	defer UseInMemoryHashBackendForTest()()
	ctx := context.Background()
	const key, field = "tradePricePercents:1:5", "12"

	// Absent field defaults to 100 then adds +5 → 105.
	got, err := HAccumulateClampFloat(ctx, key, field, 5, 50, 200, 100)
	if err != nil || got != 105 {
		t.Fatalf("absent+5: got %v err %v, want 105", got, err)
	}
	// Additive: 105 - 7 → 98.
	if got, _ = HAccumulateClampFloat(ctx, key, field, -7, 50, 200, 100); got != 98 {
		t.Fatalf("additive: got %v, want 98", got)
	}
	// Clamp hi: 98 + 1000 → 200.
	if got, _ = HAccumulateClampFloat(ctx, key, field, 1000, 50, 200, 100); got != 200 {
		t.Fatalf("clamp hi: got %v, want 200", got)
	}
	// Clamp lo: 200 - 1000 → 50.
	if got, _ = HAccumulateClampFloat(ctx, key, field, -1000, 50, 200, 100); got != 50 {
		t.Fatalf("clamp lo: got %v, want 50", got)
	}
}

// TestHAccumulateClampFloatBatch_AtomicMultiField — the cron writeback: applies several fields'
// deltas in one call, each defaulting/adding/clamping against its own band independently.
func TestHAccumulateClampFloatBatch_AtomicMultiField(t *testing.T) {
	defer UseInMemoryHashBackendForTest()()
	ctx := context.Background()
	const key = "tradePricePercents:1:5"

	// Seed one field; leave the other absent (defaults to 100 inside the batch).
	if err := HSet(ctx, key, "12", "130"); err != nil {
		t.Fatalf("seed: %v", err)
	}
	err := HAccumulateClampFloatBatch(ctx, key, []FAccumClampItem{
		{Field: "12", Delta: -3, Lo: 50, Hi: 200},   // 130 - 3 → 127
		{Field: "99", Delta: 5, Lo: 50, Hi: 150},    // absent→100 + 5 → 105
		{Field: "77", Delta: 1000, Lo: 50, Hi: 140}, // absent→100 + 1000 → clamp 140
	}, 100)
	if err != nil {
		t.Fatalf("batch: %v", err)
	}
	if v := hgetFloat(t, key, "12"); v != 127 {
		t.Fatalf("field 12: got %v, want 127", v)
	}
	if v := hgetFloat(t, key, "99"); v != 105 {
		t.Fatalf("field 99: got %v, want 105", v)
	}
	if v := hgetFloat(t, key, "77"); v != 140 {
		t.Fatalf("field 77: got %v, want 140 (clamped)", v)
	}
}

// TestImpactCronCompose_NoLostUpdate — the phase-4 lost-update fix. The cron's per-goods write is
// now an additive DELTA (HAccumulateClampFloatBatch), so an impact write (HAccumulateClampFloat)
// landing between the cron's read and its apply is COMPOSED with, not clobbered. This reproduces
// the exact interleaving the old absolute-HMSET cron would have lost.
func TestImpactCronCompose_NoLostUpdate(t *testing.T) {
	defer UseInMemoryHashBackendForTest()()
	ctx := context.Background()
	const key, field = "tradePricePercents:1:5", "12"

	// Stored 시세 = 130. The cron READS 130 and decides a recovery step next=127 (delta -3),
	// computed from that read — exactly as RunMeanReversionCycle does.
	if err := HSet(ctx, key, field, "130"); err != nil {
		t.Fatalf("seed: %v", err)
	}
	const cur, next = 130.0, 127.0
	cronDelta := next - cur // -3

	// BETWEEN the cron's read and its apply, a user buy raises the 시세 by +5 (atomic).
	if got, _ := HAccumulateClampFloat(ctx, key, field, 5, 50, 200, 100); got != 135 {
		t.Fatalf("impact: got %v, want 135", got)
	}

	// The cron now applies its DELTA (not the absolute 127): 135 + (-3) → 132. The buy's +5
	// SURVIVES. (The old absolute HMSET would have written 127, silently losing the +5.)
	if err := HAccumulateClampFloatBatch(ctx, key,
		[]FAccumClampItem{{Field: field, Delta: cronDelta, Lo: 50, Hi: 200}}, 100); err != nil {
		t.Fatalf("cron batch: %v", err)
	}
	if v := hgetFloat(t, key, field); v != 132 {
		t.Fatalf("compose: got %v, want 132 (135 + buy survived + cron -3); a 127 here = lost update", v)
	}
}

// TestHAccumulateClampFloatBatch_Empty — a nil/empty batch is a no-op (no error, no write).
func TestHAccumulateClampFloatBatch_Empty(t *testing.T) {
	defer UseInMemoryHashBackendForTest()()
	if err := HAccumulateClampFloatBatch(context.Background(), "k", nil, 100); err != nil {
		t.Fatalf("empty batch: %v", err)
	}
}
