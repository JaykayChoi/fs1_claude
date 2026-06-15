package facility

import (
	"fs1/cms"
	"fs1/common/timeop"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/wfacility"
	"fs1/lobbyd/world/witem"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"
	"time"

	"github.com/gin-gonic/gin"
)

// handleAddProducedCount implements POST /secure/facility/addProducedCount
// {facility_id}.
//
// It settles elapsed production time into produced_count, consuming the recipe's
// materials. The amount actually produced is min(timeCount, materialCount):
//   - timeCount     = floor((now - producing_start_dt) / duration_sec)
//   - materialCount = the largest N for which the inventory can pay N copies of
//     every material; unbounded (so produced = timeCount) when the recipe has no
//     materials.
//
// It does NOT grant the produced items (that is getProducedItems) and therefore
// does NOT fire the GetItem accumulation hook (consumption only — plan AC-AP5).
// It returns the consumed-material itemdiff only (no crew change).
//
// Stop model: on the material-exhausted branch production_no is set to 0
// (production stops) but produced_production_no is left UNTOUCHED — it is sticky and
// preserves the recipe the accumulated produced_count belongs to, so getProducedItems
// can still grant the right products after the active recipe stopped. The crew is
// never unassigned here.
func handleAddProducedCount(c *gin.Context) {
	packet := &c2l.FFacilityAddProducedCount{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	facility := s.Store().Facility

	f, ok := facility.MapByFacilityId[packet.FacilityId]
	if !ok {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	if f.State != cms.FacilityStatePlaced {
		rtutil.JsonSerr(c, serr.CodeFacilityNotPlaced)
		return
	}

	// A recipe must be set and resolvable; without one there is nothing to settle.
	if f.ProductionNo == 0 {
		rtutil.JsonSerr(c, serr.CodeFacilityNoRecipe)
		return
	}
	prod, ok := cms.Production[f.ProductionNo]
	if !ok {
		rtutil.JsonSerr(c, serr.CodeFacilityNoRecipe)
		return
	}

	// AssignedCrewNo is the DERIVED view of crews.assigned_id, filled at
	// crew/status (gated here by ValidateStoreComplete). Only a crewed facility
	// produces; a crewless one has a NULL clock and cannot settle.
	if f.AssignedCrewNo == 0 {
		rtutil.JsonSerr(c, serr.CodeFacilityNoCrew)
		return
	}

	// AC-AP1: there must be at least one full elapsed cycle to settle. A NULL/zero
	// clock or sub-cycle elapsed time yields timeCount 0 → reject (nothing to do).
	now := timeop.UnixSecNow().Unix()
	timeCount := computeTimeCount(f.ProducingStartTime, prod.DurationSec, now)
	if timeCount < 1 {
		rtutil.JsonSerr(c, serr.CodeFacilityNotReady)
		return
	}

	// materialCount = max N such that inventory >= N * amount[i] for EVERY material
	// (AC-AP2). Computed by the multiplication/division form with amount>=1, never
	// dividing by a zero amount. Empty-materials → unbounded sentinel → produced =
	// timeCount. ownedByNo is the inventory adapter (0 when the stack is absent).
	ownedByNo := func(itemNo cms.FItemNo) int32 {
		if stackItem := witem.GetStackable(s.Store().Inven, itemNo); stackItem != nil {
			return int32(stackItem.GetAmount())
		}
		return 0
	}
	materialCount := productionMaterialCount(prod, ownedByNo)

	// Production needs materials as well as time. If the inventory cannot pay even one
	// full cycle (materialCount < 1), there is nothing to settle — reject exactly like
	// the sub-cycle timeCount guard above. After this guard produced is always >= 1
	// (timeCount >= 1 AND materialCount >= 1), so the consume/settle paths below never
	// run with produced == 0.
	if materialCount < 1 {
		rtutil.JsonSerr(c, serr.CodeInsufficientItem)
		return
	}

	// Settle: produced = min(timeCount, materialCount) (>= 1) + the carry-vs-stop
	// decision (AdvanceClock) — IO-free helper.
	settlement := settleProduction(f.ProducedCount, timeCount, materialCount)
	produced := settlement.Produced

	// Build the consume diff for the materials actually spent (produced copies of each).
	itemDiff := genv.NewItemDiff()
	for i, matItemNo := range prod.MaterialItemNos {
		// Re-derive the per-material amount (default 1; index-range guarded —
		// MaterialItemAmounts may be shorter than MaterialItemNos). Matches
		// productionMaterialCount.
		amount := int32(1)
		if i < len(prod.MaterialItemAmounts) && prod.MaterialItemAmounts[i] > 0 {
			amount = prod.MaterialItemAmounts[i]
		}
		stackItem := witem.GetStackable(s.Store().Inven, matItemNo)
		if stackItem == nil {
			// materialCount accounting guaranteed sufficiency; an absent stack here
			// means the count was wrong (or concurrent drain) — fail safe.
			rtutil.JsonSerr(c, serr.CodeInsufficientItem)
			return
		}
		witem.ConsumeStackItemToDiff(stackItem, int(produced*amount), itemDiff)
	}
	// Validate the accumulated consume diff ONCE (insufficient-item / storage gate).
	// Skipped only for a material-free recipe (empty diff — ValidateDiff would treat
	// it as an error, mirroring buy.go's len-guarded ValidateDiff).
	if len(prod.MaterialItemNos) > 0 {
		if err := witem.ValidateDiff(c, s, itemDiff); err != nil {
			rtutil.JsonSerrFull(c, err)
			return
		}
	}

	newProducedCount := settlement.NewProducedCount

	// Stop model. The two outcomes (the crew is NEVER touched here — material
	// exhaust is signalled by production_no = 0, not by unassigning the crew):
	//   - time-limited (AdvanceClock): materials covered every elapsed cycle. Carry
	//     producing_start forward by duration*produced; production_no stays the
	//     current recipe — production keeps running.
	//   - material-limited: materials exhausted before all elapsed cycles. Set
	//     production_no = 0 (production stops) while leaving producing_start UNTOUCHED
	//     (pass the current value — neither advanced nor NULLed). produced_production_no
	//     is sticky and is NOT written, so getProducedItems can still grant the right
	//     products for the produced_count accumulated under the now-stopped recipe.
	newStart := f.ProducingStartTime
	newProductionNo := f.ProductionNo
	if settlement.AdvanceClock {
		newStart = f.ProducingStartTime.Add(time.Duration(prod.DurationSec) * time.Duration(produced) * time.Second)
	} else {
		newProductionNo = cms.FProductionNo(0)
	}

	if err := wdb.SaveFacilityAddProducedCount(s.UserId(), packet.FacilityId,
		newProducedCount, newProductionNo, newStart, itemDiff); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeFacilitySaveFailed, err)
		return
	}

	// Apply the consume diff to the in-memory inventory (no-op for an empty diff).
	witem.ApplyToInventory(s, itemDiff)

	// Memory mirror (GO_RULE.md §API Coding Flow step 5). production_no is the
	// post-settlement recipe (0 on the material-limited stop); produced_production_no
	// is untouched.
	f.ProducedCount = newProducedCount
	f.ProductionNo = newProductionNo
	f.ProducingStartTime = newStart

	// NO GetItem accumulation hook (AC-AP5): this API only CONSUMES materials; the
	// produced items are granted later by getProducedItems, which hooks then.
	c.JSON(http.StatusOK, &l2c.FFacilityAddProducedCount{
		Facility: wfacility.ToProtoFacility(f),
		ItemDiff: witem.ItemDiffToProtoItems(s, itemDiff),
	})
}
