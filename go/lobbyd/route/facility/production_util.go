package facility

import (
	"fs1/cms"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/world/witem"
	"time"
)

// computeTimeCount returns how many full production cycles have elapsed since
// `start`, i.e. floor((now - start)/durationSec). All time arguments are in
// UNIX SECONDS (the same epoch `timeop.UnixSecNow().Unix()` yields).
//
// It is the single shared settlement-arithmetic primitive: both
// changeProduction's "≥1 collectable cycle" guard and addProducedCount's
// timeCount derivation call it so the two paths can never disagree on the
// elapsed-cycle count.
//
// Invariants / edge cases (each is load-bearing — see facility-production plan
// AC-CP2 / AC-CP5 / AC-AP1):
//
//   - start.IsZero() ⇒ 0. A crewless facility has producing_start_dt == NULL,
//     which loads as the zero time.Time. Treating "no clock" as 0 elapsed cycles
//     (instead of computing now-0, an astronomically large count) is what lets
//     changeProduction proceed on an idle/crewless facility instead of being
//     spuriously blocked by its own collectable-cycle guard.
//   - durationSec <= 0 ⇒ 0. A zero/negative recipe duration would divide-by-zero
//     or produce nonsense; treat it as "nothing settle-able" rather than panic.
//   - now <= start.Unix() ⇒ 0. Clock skew or a just-stamped start yields no
//     elapsed cycle (the floor would otherwise go negative).
func computeTimeCount(start time.Time, durationSec int32, now int64) int32 {
	if start.IsZero() || durationSec <= 0 {
		return 0
	}
	elapsed := now - start.Unix()
	if elapsed <= 0 {
		return 0
	}
	return int32(elapsed / int64(durationSec))
}

// fProductionSettlement is the IO-free result of settling an addProducedCount.
// Pulling the decision out of the handler makes the core invariant (production_no
// stays non-zero while produced_count > 0) and the carry-vs-stop choice a single
// checked function (AC-INV / AC-AP4), independent of session/DB plumbing.
type fProductionSettlement struct {
	Produced         int32 // copies actually produced this settlement = min(timeCount, materialCount)
	NewProducedCount int32 // producedCountBefore + Produced
	// AdvanceClock distinguishes the two stop/continue outcomes. The caller guarantees
	// timeCount >= 1 AND materialCount >= 1 (both rejected upstream), so Produced is
	// always >= 1 and production_no is NEVER cleared here.
	//   - true  (materialCount >= timeCount, time-limited): carry start forward by
	//            duration*Produced; the crew stays; production keeps running.
	//   - false (materialCount <  timeCount, material-limited): materials are exhausted —
	//            the caller UNASSIGNS the facility's crew (the stop signal) while
	//            preserving production_no AND producing_start untouched (invariant).
	AdvanceClock bool
}

// settleProduction computes the addProducedCount settlement from the pre-state.
// producedCountBefore is the facility's current produced_count; timeCount and
// materialCount are the elapsed-cycle and material-affordable counts.
//
// Branch logic (plan AC-AP4):
//   - materialCount >= timeCount (time-limited, materials sufficient): produce
//     timeCount, carry the leftover sub-cycle (AdvanceClock), keep the recipe.
//   - materialCount < timeCount (material-limited, includes produced==0): produce
//     materialCount, stop the clock (NULL), and clear the recipe ONLY when the
//     resulting produced_count is 0 — preserving the invariant that production_no
//     stays non-zero while produced_count > 0 (AC-INV).
func settleProduction(producedCountBefore, timeCount, materialCount int32) fProductionSettlement {
	produced := timeCount
	if materialCount < produced {
		produced = materialCount
	}
	return fProductionSettlement{
		Produced:         produced,
		NewProducedCount: producedCountBefore + produced,
		AdvanceClock:     materialCount >= timeCount,
	}
}

// productionMaterialCount returns the largest N for which `inven` (a fn returning
// owned amount by ItemNo) can pay N copies of EVERY material in the recipe, i.e.
// min over materials of floor(owned/amount). A recipe with no materials yields
// the int32 max sentinel (unbounded → produced becomes timeCount, AC-AP2).
//
// amount per material defaults to 1 when missing/zero/negative (MaterialItemAmounts
// may be shorter than MaterialItemNos, and a 0 amount must not divide-by-zero —
// the buy.go:50-53 default). ownedByNo is injected so this is unit-testable
// without an inventory.
//
// ASSUMPTION: a recipe never lists the same material item_no twice. This loop treats
// MaterialItemNos index-by-index (no fold by distinct item_no), so a duplicated material
// would be counted as two independent constraints and over-count affordability — but the
// consume diff is still gated by witem.ValidateDiff downstream, so the worst case is a
// legitimate collect being rejected, never an over-grant. No current CMS recipe duplicates
// a material; the offline localbackend folds by distinct item_no. If a duplicate-material
// recipe is ever authored, fold here (and in the add_produced_count consume loop) to match.
func productionMaterialCount(prod *cms.FProductionRow, ownedByNo func(cms.FItemNo) int32) int32 {
	const unbounded = int32(1<<31 - 1)
	materialCount := unbounded
	for i, matItemNo := range prod.MaterialItemNos {
		amount := int32(1)
		if i < len(prod.MaterialItemAmounts) && prod.MaterialItemAmounts[i] > 0 {
			amount = prod.MaterialItemAmounts[i]
		}
		affordable := ownedByNo(matItemNo) / amount
		if affordable < materialCount {
			materialCount = affordable
		}
	}
	return materialCount
}

// hasPendingProduction reports whether a placed facility has uncollected OR
// immediately-collectable production output — the predicate that MUST gate any
// action which would strand that output (Keep takes the facility off-map;
// changeProduction re-points the recipe). It is true when EITHER:
//   - produced_count > 0 (already-settled output waiting for getProducedItems), OR
//   - the facility could settle >=1 cycle right now: a crew is assigned, a recipe is
//     set and resolvable, AND min(timeCount, materialCount) >= 1.
//
// This mirrors addProducedCount's THREE gating conditions (crew + elapsed time +
// materials). Time alone is NOT sufficient: a facility with elapsed time but no crew
// or no materials cannot actually produce (addProducedCount would reject it), so it
// must not be spuriously blocked.
//
// f.AssignedCrewNo is the derived view filled at crew/status; callers here run under
// ValidateStoreComplete so it is already current. inven is the user's inventory store
// (the ownedByNo closure is built
// internally via witem.GetStackable); now is unix sec.
func hasPendingProduction(f *genv.FFacilityItem, inven *genv.FInven, now int64) bool {
	if f.ProducedCount > 0 {
		return true
	}
	if f.AssignedCrewNo == 0 || f.ProductionNo == 0 {
		return false
	}
	prod, ok := cms.Production[f.ProductionNo]
	if !ok {
		return false
	}
	if computeTimeCount(f.ProducingStartTime, prod.DurationSec, now) < 1 {
		return false
	}
	// Build the inventory adapter here so callers pass the store, not a closure.
	ownedByNo := func(itemNo cms.FItemNo) int32 {
		if stackItem := witem.GetStackable(inven, itemNo); stackItem != nil {
			return int32(stackItem.GetAmount())
		}
		return 0
	}
	return productionMaterialCount(prod, ownedByNo) >= 1
}
