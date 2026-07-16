// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalFacilityBackend.cs#LocalFacilityBackend — change both sides
package facility

import (
	"fs1/cms"
	"fs1/common/timeop"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/wfacility"
	"fs1/lobbyd/world/wfleet"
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
//
// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalFacilityBackend.cs#AddProducedCountAsync — change both sides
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
	// Friend-help boost window for this facility (the SIDE table read; a missing row is a zero
	// window == no boost). settleBoosted counts elapsed cycles at the reduced rate inside the window
	// and returns the exact post-settlement producing_start (boostedNewStart) so the clock never
	// drifts — for an unboosted facility it is byte-identical to computeTimeCount + the constant advance.
	boost, err := wdb.LoadFacilityHelpBoost(s.UserId(), packet.FacilityId)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}
	timeCount, boostedNewStart := settleBoosted(f.ProducingStartTime, prod.DurationSec,
		boost.BoostStartTime, boost.ExpireTime, now)
	if timeCount < 1 {
		rtutil.JsonSerr(c, serr.CodeFacilityNotReady)
		return
	}

	// materialCount = max N such that owned >= N * amount[i] for EVERY material
	// (AC-AP2). Computed by the multiplication/division form with amount>=1, never
	// dividing by a zero amount. Empty-materials → unbounded sentinel → produced =
	// timeCount. ownedByNo counts itemstore PLUS the FirstFleet's 선창 (cargo) when
	// docked at the homestead (cargo fallback), so cargo extends how many cycles can
	// settle; the actual consume below draws itemstore-first then cargo for the shortfall.
	fleet := wfleet.FirstFleet(s.Store())
	docked := fleet != nil && wfleet.IsFirstFleetDockedAtHomestead(s.Store())
	ownedByNo := func(itemNo cms.FItemNo) int32 {
		base := int32(0)
		if stackItem := witem.GetStackable(s.Store().Inven, itemNo); stackItem != nil {
			base = int32(stackItem.GetAmount())
		}
		if docked {
			base += int32(genv.CargoAmountByNo(fleet.Cargo, itemNo))
		}
		return base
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
	settle := buildFacilitySettlement(f, prod, timeCount, materialCount, boostedNewStart)

	// Build the consume diff for the materials actually spent, itemstore-first then the
	// 선창 (cargo) shortfall when docked — the same cargo fallback ownedByNo counted above.
	// materialCount accounting already guaranteed combined sufficiency, so the helper
	// never marks an insufficiency here; ValidateDiff still runs (storage gate parity).
	needByNo := make(map[cms.FItemNo]int64, len(settle.Spends))
	for _, spend := range settle.Spends {
		needByNo[spend.ItemNo] += int64(spend.Amount)
	}
	itemDiff, newCargo, cargoChanged := witem.ConsumeWithCargoFallback(s.Store(), needByNo)
	// Validate the accumulated consume diff ONCE (insufficient-item / storage gate).
	// ValidateOptionalDiff (NOT ValidateDiff): when the 선창 cargo covered the ENTIRE settle
	// cost (invPart==0), itemDiff is empty yet valid — ValidateDiff would reject it as
	// CodeUnavailable. ValidateOptionalDiff keeps the storage gate + insufficiency path, and
	// is skipped entirely for a material-free recipe (no diff to validate).
	if len(prod.MaterialItemNos) > 0 {
		if err := witem.ValidateOptionalDiff(c, s, itemDiff); err != nil {
			rtutil.JsonSerrFull(c, err)
			return
		}
	}

	// FirstFleet idx for the cargo UPDATE (only used when cargoChanged).
	var fleetIdx cms.FDefaultFleetNo
	if fleet != nil {
		fleetIdx = fleet.Idx
	}

	if err := wdb.SaveFacilityAddProducedCount(s.UserId(), packet.FacilityId,
		settle.NewProducedCount, settle.NewProductionNo, settle.NewProducingStart, itemDiff,
		fleetIdx, newCargo, cargoChanged); err != nil {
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
	if cargoChanged && fleet != nil {
		fleet.Cargo = newCargo
	}

	// NO GetItem accumulation hook (AC-AP5): this API only CONSUMES materials; the
	// produced items are granted later by getProducedItems, which hooks then.
	out := &l2c.FFacilityAddProducedCount{
		Facility: wfacility.ToProtoFacility(f),
		ItemDiff: witem.ItemDiffToProtoItems(s, itemDiff),
	}
	setFacilityRespFleet(&out.Fleet, fleet, firstFleetShips(s.Store()), cargoChanged)
	c.JSON(http.StatusOK, out)
}
