// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalFacilityBackend.cs#LocalFacilityBackend — change both sides
package facility

import (
	"fs1/cms"
	"fs1/common/timeop"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/wfacility"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"
	"time"

	"github.com/gin-gonic/gin"
)

// handleChangeProduction implements POST /secure/facility/changeProduction
// {facility_id, production_no}.
//
// It re-targets a placed facility's production recipe. It consumes NO materials
// (that happens later in addProducedCount) and grants nothing — its only effect
// is to set production_no and, when a crew is currently assigned, stamp
// producing_start_dt = now so the time-based settlement clock starts ticking.
//
// Guards (plan AC-CP1..CP5):
//   - same recipe already set → reject (no-op change is a client bug, AC-CP1).
//   - new recipe must exist and its FacilityNo must match this facility (AC-CP3).
//   - reject if there is uncollected output AND the requested recipe DIFFERS from the
//     one the output belongs to (produced_production_no): produced_count > 0, OR ≥1 full
//     cycle has already elapsed under the CURRENT recipe (switching now would silently
//     discard a collectable cycle — AC-CP2). Re-selecting the SAME recipe
//     (production_no == produced_production_no) is allowed — it resumes without stranding
//     the output. On a crewless facility the clock is NULL so computeTimeCount returns 0
//     and this guard passes (AC-CP5).
//
// production_no == 0 is the STOP request (생산 중단, sent by the production popup's
// 생산 중 / 생산 대기 button): clear the active recipe and the clock, keeping
// produced_production_no STICKY so any accrued produced_count stays collectable.
// Allowed regardless of pending output (stopping never strands it). The load-bearing
// invariant is on produced_production_no, NOT production_no: whenever produced_count > 0,
// produced_production_no must stay non-zero — both the stop branch and the new-recipe
// path preserve that.
//
// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalFacilityBackend.cs#ChangeProductionAsync — change both sides
func handleChangeProduction(c *gin.Context) {
	packet := &c2l.FFacilityChangeProduction{}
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

	// AC-CP1: requesting the recipe already set is a no-op the client should not
	// have sent — reject so callers cannot accidentally restamp the clock. (Also
	// rejects a redundant STOP, i.e. 0 on an already-stopped facility.)
	if packet.ProductionNo == f.ProductionNo {
		rtutil.JsonSerr(c, serr.CodeFacilityAlreadyProducing)
		return
	}

	// STOP branch (production_no == 0): clear the active recipe — production_no → 0,
	// producing_start → NULL — while keeping produced_production_no STICKY so any accrued
	// produced_count stays collectable. Allowed regardless of pending output (stopping does
	// not strand it). This is the 생산 중단 path; the new-recipe validation + output-uncollected
	// guard below apply ONLY to selecting a real recipe.
	if packet.ProductionNo == 0 {
		if err := wdb.SaveFacilityChangeProduction(s.UserId(), packet.FacilityId,
			cms.FProductionNo(0), f.ProducedProductionNo, time.Time{}); err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeFacilitySaveFailed, err)
			return
		}
		// Memory mirror (GO_RULE.md §API Coding Flow step 5). produced_production_no is left
		// untouched (sticky); the clock is cleared (zero == NULL).
		f.ProductionNo = cms.FProductionNo(0)
		f.ProducingStartTime = time.Time{}
		c.JSON(http.StatusOK, &l2c.FFacilityChangeProduction{
			Facility: wfacility.ToProtoFacility(f),
		})
		return
	}

	// AC-CP3: the requested recipe must exist AND be a recipe FOR THIS facility
	// kind (Production.FacilityNo == facility.No). A mismatched recipe would let a
	// facility produce another facility's items.
	newProd, ok := cms.Production[packet.ProductionNo]
	if !ok || newProd.FacilityNo != f.No {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	// assigned_crew_no is the DERIVED view of crews.assigned_id, filled at
	// crew/status (gated here by ValidateStoreComplete). The pending-production
	// gate AND the crew-presence clock stamp below read it directly.

	// Block when the CURRENT recipe has uncollected OR immediately-collectable output —
	// re-pointing the recipe now would silently strand it. Uses the shared
	// three-condition predicate (produced_count > 0, OR crew + recipe + elapsed time +
	// materials for >=1 cycle), NOT a time-only check: a facility with elapsed time but
	// no crew or no materials cannot actually produce (addProducedCount would reject
	// it), so it must not be spuriously blocked from changing recipe. An idle/crewless
	// facility passes (no crew → predicate false), preserving AC-CP5.
	// Re-selecting the SAME recipe that the pending output belongs to
	// (production_no == produced_production_no) is ALLOWED even with uncollected output:
	// it just resumes that recipe and restamps the clock, never stranding the output
	// (produced_production_no stays the same). Only switching to a DIFFERENT recipe while
	// output is pending is blocked.
	now := timeop.UnixSecNow().Unix()
	if packet.ProductionNo != f.ProducedProductionNo &&
		hasPendingProduction(f, s.Store().Inven, now) {
		rtutil.JsonSerr(c, serr.CodeFacilityOutputUncollected)
		return
	}

	// AC-CP4: stamp the production clock ONLY when a crew is assigned. A crewless
	// facility gets the recipe but a NULL clock (zero time) — production does not
	// advance until a crew is later assigned (handleAssignCrew stamps it then).
	start := time.Time{}
	if f.AssignedCrewNo != 0 {
		start = timeop.UnixSecNow()
	}

	// On a recipe change both production_no AND produced_production_no become the
	// new recipe: the facility is now producing it, and any output it accumulates
	// belongs to it. (changeProduction is blocked while produced_count > 0, so this
	// can never re-point produced_production_no away from still-uncollected output.)
	if err := wdb.SaveFacilityChangeProduction(s.UserId(), packet.FacilityId,
		packet.ProductionNo, packet.ProductionNo, start); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeFacilitySaveFailed, err)
		return
	}

	// Memory mirror (GO_RULE.md §API Coding Flow step 5): the next API in this
	// session builds its diff against in-memory state, so the Store must reflect
	// the DB write or a later call reads a stale recipe/clock.
	f.ProductionNo = packet.ProductionNo
	f.ProducedProductionNo = packet.ProductionNo
	f.ProducingStartTime = start

	c.JSON(http.StatusOK, &l2c.FFacilityChangeProduction{
		Facility: wfacility.ToProtoFacility(f),
	})
}
