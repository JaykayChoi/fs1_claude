package facility

import (
	"fs1/cms"
	"fs1/lobbyd/genv"
	"testing"
	"time"
)

// TestComputeTimeCount covers the elapsed-cycle arithmetic and its load-bearing
// edge cases (AC-CP2 / AC-CP5 / AC-AP1): zero start ⇒ 0 (crewless/idle facility),
// zero/negative duration ⇒ 0, clock skew ⇒ 0, and the floor division otherwise.
func TestComputeTimeCount(t *testing.T) {
	base := time.Unix(1_000_000, 0)
	tests := []struct {
		name        string
		start       time.Time
		durationSec int32
		now         int64
		want        int32
	}{
		{"zero start (crewless ⇒ NULL clock) returns 0", time.Time{}, 60, base.Unix() + 99999, 0},
		{"zero duration returns 0 (no divide-by-zero)", base, 0, base.Unix() + 100, 0},
		{"negative duration returns 0", base, -10, base.Unix() + 100, 0},
		{"now before start returns 0", base, 60, base.Unix() - 5, 0},
		{"now equals start returns 0", base, 60, base.Unix(), 0},
		{"sub-cycle elapsed returns 0", base, 60, base.Unix() + 59, 0},
		{"exactly one cycle returns 1", base, 60, base.Unix() + 60, 1},
		{"floors to 2 with leftover", base, 60, base.Unix() + 150, 2},
	}
	for _, tt := range tests {
		t.Run(tt.name, func(t *testing.T) {
			if got := computeTimeCount(tt.start, tt.durationSec, tt.now); got != tt.want {
				t.Errorf("computeTimeCount(%v,%d,%d) = %d, want %d",
					tt.start, tt.durationSec, tt.now, got, tt.want)
			}
		})
	}
}

// TestSettleProduction covers the new stop-model settlement shape:
// produced = min(timeCount, materialCount), NewProducedCount = before + produced,
// and AdvanceClock = (materialCount >= timeCount). The redesigned settlement NEVER
// clears production_no (the AC-INV "production_no is never zeroed" guarantee is now
// structural — settleProduction has no ClearProductionNo field at all), and the
// caller guarantees timeCount >= 1 AND materialCount >= 1, so Produced is always
// >= 1 on every reachable call.
//
//   - AdvanceClock true  (materialCount >= timeCount, time-limited): produced =
//     timeCount; the caller carries producing_start forward.
//   - AdvanceClock false (materialCount <  timeCount, material-limited): produced =
//     materialCount; the caller sets production_no = 0 (stop) and leaves the clock
//     untouched. The crew is NOT unassigned (new stop model).
func TestSettleProduction(t *testing.T) {
	tests := []struct {
		name             string
		before           int32
		timeCount        int32
		materialCount    int32
		wantProduced     int32
		wantNewCount     int32
		wantAdvanceClock bool
	}{
		// Time-limited: materials cover all elapsed cycles → carry clock.
		{"time-limited from zero", 0, 3, 10, 3, 3, true},
		{"time-limited equal counts", 0, 5, 5, 5, 5, true},
		{"time-limited adds to existing", 2, 4, 9, 4, 6, true},
		{"unbounded materials (no-material recipe)", 0, 7, 1<<31 - 1, 7, 7, true},
		// Material-limited: fewer materials than time → stop (crew unassigned by caller).
		{"material-limited, residual produced", 0, 5, 3, 3, 3, false},
		{"material-limited adds to existing", 2, 5, 1, 1, 3, false},
		{"material-limited, single cycle affordable", 0, 5, 1, 1, 1, false},
	}
	for _, tt := range tests {
		t.Run(tt.name, func(t *testing.T) {
			got := settleProduction(tt.before, tt.timeCount, tt.materialCount)
			if got.Produced != tt.wantProduced {
				t.Errorf("Produced = %d, want %d", got.Produced, tt.wantProduced)
			}
			if got.NewProducedCount != tt.wantNewCount {
				t.Errorf("NewProducedCount = %d, want %d", got.NewProducedCount, tt.wantNewCount)
			}
			if got.AdvanceClock != tt.wantAdvanceClock {
				t.Errorf("AdvanceClock = %v, want %v", got.AdvanceClock, tt.wantAdvanceClock)
			}
			// Stop-model invariant: on every reachable call (caller guarantees
			// timeCount >= 1 AND materialCount >= 1) Produced is >= 1, so the
			// settlement never silently no-ops.
			if got.Produced < 1 {
				t.Errorf("Produced = %d, want >= 1 (caller guarantees both counts >= 1)", got.Produced)
			}
		})
	}
}

// TestHasPendingProduction covers the shared three-condition gating predicate used
// by handleKeep and handleChangeProduction: a facility is "pending" (and therefore
// blocked from Keep / changeProduction) when EITHER produced_count > 0, OR it could
// settle >= 1 cycle right now (crew assigned AND recipe valid AND
// min(timeCount, materialCount) >= 1). Time alone is NOT sufficient — a facility
// with elapsed time but no crew or no materials is NOT pending.
func TestHasPendingProduction(t *testing.T) {
	// Inject a self-contained recipe so the predicate's cms.Production lookup
	// resolves without a full CMS load (this package has no TestMain). Recipe needs
	// one material (item 7777 x1) and a 60s duration.
	const recipeNo = cms.FProductionNo(987654)
	const matNo = cms.FItemNo(7777)
	cms.Production[recipeNo] = &cms.FProductionRow{
		No:                  recipeNo,
		MaterialItemNos:     []cms.FItemNo{matNo},
		MaterialItemAmounts: []int32{1},
		DurationSec:         60,
	}
	defer delete(cms.Production, recipeNo)

	base := time.Unix(1_000_000, 0)
	// now is one full cycle past base → computeTimeCount == 1 for a clock at base.
	now := base.Unix() + 60

	// invenWith builds an inventory holding `amount` of the recipe material so the
	// internally-built ownedByNo closure (witem.GetStackable) can read it. amount 0
	// means the stack is absent (cannot afford even one cycle).
	invenWith := func(amount int) *genv.FInven {
		inven := genv.NewInventory()
		if amount > 0 {
			inven.MapByItemNo[matNo] = &genv.FStackItem{Amount: amount}
		}
		return inven
	}
	invenHas := invenWith(10) // pays the material
	invenNone := invenWith(0) // cannot afford even one cycle

	tests := []struct {
		name  string
		f     genv.FFacilityItem
		inven *genv.FInven
		want  bool
	}{
		{
			name:  "produced_count > 0 is pending (already-settled output)",
			f:     genv.FFacilityItem{ProducedCount: 1},
			inven: invenNone,
			want:  true,
		},
		{
			name:  "crewless is not pending",
			f:     genv.FFacilityItem{ProductionNo: recipeNo, AssignedCrewNo: 0, ProducingStartTime: base},
			inven: invenHas,
			want:  false,
		},
		{
			name:  "no recipe is not pending",
			f:     genv.FFacilityItem{ProductionNo: 0, AssignedCrewNo: 1, ProducingStartTime: base},
			inven: invenHas,
			want:  false,
		},
		{
			name:  "recipe absent from CMS is not pending",
			f:     genv.FFacilityItem{ProductionNo: cms.FProductionNo(111111), AssignedCrewNo: 1, ProducingStartTime: base},
			inven: invenHas,
			want:  false,
		},
		{
			name:  "elapsed time < 1 cycle is not pending",
			f:     genv.FFacilityItem{ProductionNo: recipeNo, AssignedCrewNo: 1, ProducingStartTime: time.Unix(now, 0)},
			inven: invenHas,
			want:  false,
		},
		{
			name:  "elapsed cycle but no materials is not pending",
			f:     genv.FFacilityItem{ProductionNo: recipeNo, AssignedCrewNo: 1, ProducingStartTime: base},
			inven: invenNone,
			want:  false,
		},
		{
			name:  "all conditions met is pending",
			f:     genv.FFacilityItem{ProductionNo: recipeNo, AssignedCrewNo: 1, ProducingStartTime: base},
			inven: invenHas,
			want:  true,
		},
	}
	for _, tt := range tests {
		t.Run(tt.name, func(t *testing.T) {
			f := tt.f
			if got := hasPendingProduction(&f, tt.inven, now); got != tt.want {
				t.Errorf("hasPendingProduction = %v, want %v", got, tt.want)
			}
		})
	}
}

// TestProductionMaterialCount covers AC-AP2: min over materials of floor(owned/amount),
// the empty-materials unbounded case, the missing-amount default-to-1, and the
// MaterialItemAmounts-shorter-than-MaterialItemNos real case (no divide-by-zero).
func TestProductionMaterialCount(t *testing.T) {
	owned := func(m map[cms.FItemNo]int32) func(cms.FItemNo) int32 {
		return func(no cms.FItemNo) int32 { return m[no] }
	}

	t.Run("no materials returns unbounded", func(t *testing.T) {
		prod := &cms.FProductionRow{}
		if got := productionMaterialCount(prod, owned(nil)); got != 1<<31-1 {
			t.Errorf("got %d, want unbounded(%d)", got, int32(1<<31-1))
		}
	})

	t.Run("single material floor division", func(t *testing.T) {
		prod := &cms.FProductionRow{
			MaterialItemNos:     []cms.FItemNo{100},
			MaterialItemAmounts: []int32{3},
		}
		// owned 10 / amount 3 = 3
		if got := productionMaterialCount(prod, owned(map[cms.FItemNo]int32{100: 10})); got != 3 {
			t.Errorf("got %d, want 3", got)
		}
	})

	t.Run("min across multiple materials", func(t *testing.T) {
		prod := &cms.FProductionRow{
			MaterialItemNos:     []cms.FItemNo{100, 200},
			MaterialItemAmounts: []int32{2, 5},
		}
		// 100: 20/2=10 ; 200: 12/5=2 → min 2
		got := productionMaterialCount(prod, owned(map[cms.FItemNo]int32{100: 20, 200: 12}))
		if got != 2 {
			t.Errorf("got %d, want 2", got)
		}
	})

	t.Run("amounts shorter than nos defaults to 1 (no divide-by-zero)", func(t *testing.T) {
		// Mirrors facility No=1: mats=[1], amts=[]. amount defaults to 1.
		prod := &cms.FProductionRow{
			MaterialItemNos:     []cms.FItemNo{1},
			MaterialItemAmounts: []int32{},
		}
		// owned 7 / amount 1 = 7
		if got := productionMaterialCount(prod, owned(map[cms.FItemNo]int32{1: 7})); got != 7 {
			t.Errorf("got %d, want 7", got)
		}
	})

	t.Run("zero amount treated as 1", func(t *testing.T) {
		prod := &cms.FProductionRow{
			MaterialItemNos:     []cms.FItemNo{100},
			MaterialItemAmounts: []int32{0},
		}
		if got := productionMaterialCount(prod, owned(map[cms.FItemNo]int32{100: 4})); got != 4 {
			t.Errorf("got %d, want 4", got)
		}
	})

	t.Run("insufficient material yields 0", func(t *testing.T) {
		prod := &cms.FProductionRow{
			MaterialItemNos:     []cms.FItemNo{100},
			MaterialItemAmounts: []int32{5},
		}
		if got := productionMaterialCount(prod, owned(map[cms.FItemNo]int32{100: 2})); got != 0 {
			t.Errorf("got %d, want 0", got)
		}
	})
}
