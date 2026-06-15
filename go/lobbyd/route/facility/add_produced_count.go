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

	// Settle: produced = min(timeCount, materialCount) (>= 1), the per-material spends,
	// and the carry-vs-stop clock model — the shared IO-free core (also used by the
	// facility/status batch path, so this arithmetic lives in exactly one place).
	settle := buildFacilitySettlement(f, prod, timeCount, materialCount)

	// Build the consume diff for the materials actually spent. The GetStackable nil-check
	// keeps the single-facility CodeInsufficientItem toast path: materialCount accounting
	// guaranteed sufficiency, so an absent stack here means a concurrent drain — fail safe.
	itemDiff := genv.NewItemDiff()
	for _, spend := range settle.Spends {
		stackItem := witem.GetStackable(s.Store().Inven, spend.ItemNo)
		if stackItem == nil {
			rtutil.JsonSerr(c, serr.CodeInsufficientItem)
			return
		}
		witem.ConsumeStackItemToDiff(stackItem, int(spend.Amount), itemDiff)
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

	if err := wdb.SaveFacilityAddProducedCount(s.UserId(), packet.FacilityId,
		settle.NewProducedCount, settle.NewProductionNo, settle.NewProducingStart, itemDiff); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeFacilitySaveFailed, err)
		return
	}

	// Apply the consume diff to the in-memory inventory (no-op for an empty diff).
	witem.ApplyToInventory(s, itemDiff)

	// Memory mirror (GO_RULE.md §API Coding Flow step 5). production_no is the
	// post-settlement recipe (0 on the material-limited stop); produced_production_no
	// is untouched (sticky).
	f.ProducedCount = settle.NewProducedCount
	f.ProductionNo = settle.NewProductionNo
	f.ProducingStartTime = settle.NewProducingStart

	// NO GetItem accumulation hook (AC-AP5): this API only CONSUMES materials; the
	// produced items are granted later by getProducedItems, which hooks then.
	c.JSON(http.StatusOK, &l2c.FFacilityAddProducedCount{
		Facility: wfacility.ToProtoFacility(f),
		ItemDiff: witem.ItemDiffToProtoItems(s, itemDiff),
	})
}
