package facility

import (
	"fs1/cms"
	"testing"
)

// TestFacilityExpPerCycle is the GO half of the SERVER-PARITY shared golden vector
// (xp-level plan AC-A6 / US-004). The Unity LocalFacility runner asserts the SAME
// hand-computed values for the SAME inputs — the two harnesses are isolated and cannot
// cross-check, so parity holds only if BOTH assert identical numbers. With const = 0.1
// the per-recipe unit exp is floor(durationSec × 0.1):
//   - dur=120 → floor(12.0) = 12
//   - dur=125 → floor(12.5) = 12  (proves the per-unit value is FLOORED, not 12.5)
func TestFacilityExpPerCycle(t *testing.T) {
	// Guard the golden numbers against a future const retune: they are only valid for 0.1.
	if cms.UserExpPerProductionSec != 0.1 {
		t.Fatalf("golden vector assumes UserExpPerProductionSec == 0.1, got %v — "+
			"this is a const RETUNE, not a code bug: update the golden values in this test (and the "+
			"Unity RunLocalFacilityTests mirror) to match the new constant", cms.UserExpPerProductionSec)
	}

	cases := []struct {
		name        string
		durationSec int32
		want        int64
	}{
		{"min duration 120 → 12", 120, 12},
		{"125 floors to 12 (not 12.5)", 125, 12},
		{"zero duration → 0", 0, 0},
	}
	for _, tc := range cases {
		t.Run(tc.name, func(t *testing.T) {
			if got := facilityExpPerCycle(tc.durationSec); got != tc.want {
				t.Fatalf("facilityExpPerCycle(%d) = %d, want %d", tc.durationSec, got, tc.want)
			}
		})
	}
}

// TestFacilityExpSingleHarvest mirrors get_produced_items.go's per-unit-floor → integer
// ×cyclesToGrant fold (AC-A2/A4). The unit exp is floored ONCE, then integer-multiplied by
// the clamped cycle count.
func TestFacilityExpSingleHarvest(t *testing.T) {
	if cms.UserExpPerProductionSec != 0.1 {
		t.Fatalf("golden vector assumes UserExpPerProductionSec == 0.1, got %v — "+
			"this is a const RETUNE, not a code bug: update the golden values in this test (and the "+
			"Unity RunLocalFacilityTests mirror) to match the new constant", cms.UserExpPerProductionSec)
	}

	cases := []struct {
		name          string
		durationSec   int32
		cyclesToGrant int32
		want          int64
	}{
		{"dur=120, cycles=5 → 60", 120, 5, 60},
		{"dur=125, cycles=2 → 24 (floor first, NOT 12.5×2=25)", 125, 2, 24},
		{"zero cycles → zero exp", 120, 0, 0},
	}
	for _, tc := range cases {
		t.Run(tc.name, func(t *testing.T) {
			got := facilityExpPerCycle(tc.durationSec) * int64(tc.cyclesToGrant)
			if got != tc.want {
				t.Fatalf("exp(dur=%d, cycles=%d) = %d, want %d", tc.durationSec, tc.cyclesToGrant, got, tc.want)
			}
		})
	}
}

// TestFacilityExpAggregation mirrors get_all_produced_items.go's cross-facility integer
// aggregation (AC-A3): each facility's unit exp floored, ×its own cycle count, then summed.
// Facility A dur=120 cyc=5 (60) + facility B dur=120 cyc=3 (36) → 96.
func TestFacilityExpAggregation(t *testing.T) {
	if cms.UserExpPerProductionSec != 0.1 {
		t.Fatalf("golden vector assumes UserExpPerProductionSec == 0.1, got %v — "+
			"this is a const RETUNE, not a code bug: update the golden values in this test (and the "+
			"Unity RunLocalFacilityTests mirror) to match the new constant", cms.UserExpPerProductionSec)
	}

	facilities := []struct {
		durationSec   int32
		cyclesToGrant int32
	}{
		{120, 5}, // 12 × 5 = 60
		{120, 3}, // 12 × 3 = 36
	}

	var totalExp int64
	for _, f := range facilities {
		totalExp += facilityExpPerCycle(f.durationSec) * int64(f.cyclesToGrant)
	}

	const want int64 = 96
	if totalExp != want {
		t.Fatalf("aggregated exp = %d, want %d", totalExp, want)
	}
}
