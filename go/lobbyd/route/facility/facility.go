// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalFacilityBackend.cs#LocalFacilityBackend — change both sides
package facility

import (
	"fs1/cms"
	"fs1/common/timeop"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/wcrew"
	"fs1/lobbyd/world/wfacility"
	"fs1/lobbyd/world/wfleet"
	"fs1/lobbyd/world/witem"
	"fs1/proto/c2l"
	"fs1/proto/co"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"
	"slices"

	"github.com/gin-gonic/gin"
)

func Route(secure *gin.RouterGroup) {
	secure.POST("/facility/status", handleStatus)
	secure.POST("/facility/keep", handleKeep)
	secure.POST("/facility/move", handleMove)
	secure.POST("/facility/buy", handleBuy)
	secure.POST("/facility/levelUpStorage", handleLevelUpStorage)
	secure.POST("/facility/assignCrew", handleAssignCrew)
	secure.POST("/facility/changeProduction", handleChangeProduction)
	secure.POST("/facility/addProducedCount", handleAddProducedCount)
	secure.POST("/facility/getProducedItems", handleGetProducedItems)
	secure.POST("/facility/getAllProducedItems", handleGetAllProducedItems)
}

// handleStatus serves facility/status. HISTORICALLY a pure read (load→cache→respond), it is now
// ALSO a WRITE path: it settles elapsed production for EVERY placed, production-capable facility in
// one pass (a batch addProducedCount) so a returning client need not fire many per-facility
// addProducedCount calls on reconnect. It follows the GO_RULE write flow (build merged consume diff
// → save DB → mirror memory → respond). It is idempotent and retriable: a second call right after
// the first settles nothing (each just-settled facility now has timeCount<1 on the time-limited
// branch or production_no=0 on the material-limited branch). It CONSUMES materials only — it does
// NOT grant produced items (that stays getProducedItems) and fires NO GetItem accumulation hook.
//
// FORCED LOGIN ORDER: item/status and crew/status MUST precede facility/status. The settlement needs
// the Inven store (to consume materials) and the derived AssignedCrewNo (from the loaded crew store).
// The client login sweep (RemotePostLoginGameStateLoader) guarantees this; if either store is nil we
// reject with CodeInvalidState — the sanctioned store-not-loaded use per GO_RULE error convention.
//
// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalFacilityBackend.cs#LoadAndPublishAsync — change both sides
func handleStatus(c *gin.Context) {
	s := session.Default(c)

	facility := s.Store().Facility
	if facility == nil {
		loaded, err := wdb.LoadFacility(s.UserId())
		if err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeFacilityLoadFailed, err)
			return
		}
		s.Store().Facility = loaded
		facility = loaded
	}

	// Batch-settlement preconditions (see FORCED LOGIN ORDER above). Inven is required to consume
	// materials; Crew backs the derived AssignedCrewNo. handleStatus lazy-loads only Facility itself,
	// so this targeted nil-guard (not ValidateStoreComplete) is the precondition this path needs.
	if s.Store().Inven == nil || s.Store().Crew == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidState)
		return
	}

	// assigned_crew_no is a derived view of crews.assigned_id. Derive it from the already-loaded
	// crew store BEFORE settling — settleAllFacilities reads f.AssignedCrewNo for production-capability.
	wfacility.DeriveAssignedCrew(s.Store().Facility, s.Store().Crew)

	now := timeop.UnixSecNow().Unix()
	settled, mergedDiff, newCargo, cargoChanged := settleAllFacilities(s, now)

	// FirstFleet for the cargo UPDATE idx + memory mirror + response. cargoChanged is
	// only ever true when settled>0 (cargo is drawn only during a settle), so a nil
	// fleet here implies cargoChanged==false.
	fleet := wfleet.FirstFleet(s.Store())

	if len(settled) > 0 {
		// Validate the merged consume diff ONCE, only when non-empty (ValidateDiff returns
		// CodeUnavailable on an empty diff). Hard-fail on error for atomicity — this is a
		// defensive guard: the affordability math guarantees sufficiency and the storage clause
		// is a no-op for a consume-only diff, so it should be unreachable.
		if !genv.IsEmptyItemDiff(mergedDiff) {
			if err := witem.ValidateDiff(c, s, mergedDiff); err != nil {
				rtutil.JsonSerrFull(c, err)
				return
			}
		}

		var fleetIdx cms.FDefaultFleetNo
		if fleet != nil {
			fleetIdx = fleet.Idx
		}
		if err := wdb.SaveFacilityStatusBatchSettlement(s.UserId(), settled, mergedDiff,
			fleetIdx, newCargo, cargoChanged); err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeFacilitySaveFailed, err)
			return
		}

		// Mirror consumption to the in-memory inventory ONCE, post-commit (no-op for an empty diff).
		witem.ApplyToInventory(s, mergedDiff)

		// Mirror each settled facility's post-settlement fields (GO_RULE step 5).
		// produced_production_no is left untouched (sticky).
		for _, row := range settled {
			if f, ok := facility.MapByFacilityId[row.FacilityId]; ok {
				f.ProducedCount = row.NewProducedCount
				f.ProductionNo = row.NewProductionNo
				f.ProducingStartTime = row.NewProducingStart
			}
		}

		// Mirror the merged cargo decrement to memory only when cargo was drawn.
		if cargoChanged && fleet != nil {
			fleet.Cargo = newCargo
		}
	}

	// Response carries the cumulative consumed-material itemDiff (empty when nothing settled). The
	// ONLINE client applies it to its item store automatically via DispatchResponseEffects reflection
	// (no extra wiring); the localbackend backend publishes its own ItemDiffEvent. NO GetItem hook here.
	// The updated Fleet rides along ONLY when cargo changed (optional field).
	out := &l2c.FFacilityStatus{
		Facilities: wfacility.ToProtoFacilities(facility),
		ItemDiff:   witem.ItemDiffToProtoItems(s, mergedDiff),
	}
	setFacilityRespFleet(&out.Fleet, fleet, firstFleetShips(s.Store()), cargoChanged)

	// Friend-help boost overlay (OWNER-only): stamp each facility's HelpBoostExpireUnixSec from the
	// owner's facility_help_boosts side table so the client can render the accelerated timer.
	// wfacility.ToProtoFacility leaves it 0; this thin post-pass fills it (0 when the facility has no
	// boost row). A read failure degrades to "no boost overlay" rather than failing the status load —
	// the settle already ran and is durable; the overlay is a display convenience.
	overlayHelpBoostExpiry(s.UserId(), out.Facilities, now)

	c.JSON(http.StatusOK, out)
}

// overlayHelpBoostExpiry stamps each proto facility's HelpBoostExpireUnixSec from the owner's
// facility_help_boosts side table (0 when a facility has no boost row). It is the OWNER-side view of
// the friend-help boost — friend/visit and the cross-user help path never call it. A read failure is
// swallowed (the boost is a display convenience; the settle already ran and is durable). Kept a thin
// post-pass so the boost is NEVER threaded through genv.FFacilityItem / wfacility.ToProtoFacility.
func overlayHelpBoostExpiry(userId cms.FUserId, facilities []co.FFacility, now int64) {
	boosts, err := wdb.LoadFacilityHelpBoosts(userId)
	if err != nil || len(boosts) == 0 {
		return
	}
	for i := range facilities {
		// Only stamp a FUTURE expiry: boost rows are never cleaned up, so an already-expired window
		// would otherwise emit a past instant and the client would render a stale/negative ETA. A
		// past-or-equal expiry is left 0 (= no boost), matching what settlement already does.
		if b, ok := boosts[facilities[i].Id]; ok && b.ExpireTime.Unix() > now {
			facilities[i].HelpBoostExpireUnixSec = cms.FI64Id(b.ExpireTime.Unix())
		}
	}
}

// settleAllFacilities runs the facility/status batch production settlement: it settles EVERY placed,
// production-capable facility in ONE pass and returns the per-facility persisted rows plus the single
// merged consume diff. It performs NO IO and does NOT mutate the facility items or the inventory — the
// caller persists (one atomic batch) then mirrors memory.
//
// Determinism: facilities are settled in facility_id ASCENDING order. Go map iteration is random and
// materials are contested, so a fixed order makes "which facility wins the scarce material"
// reproducible and identical to the localbackend LocalFacilityBackend.
//
// No double-spend (the cumulative invariant): `consumed` is the ONLY running state. ownedByNo(no)
// returns the LIVE stack amount MINUS what earlier (lower facility_id) facilities already consumed
// this pass, so productionMaterialCount sees the net-available amount — facility B can only use the
// material facility A left. Each settled facility's spends are folded into ONE pass-wide mergedDiff
// via witem.ConsumeWithCargoFallbackBatch (which routes the itemstore part through the shared
// DecStack primitive, folding repeated same-itemNo calls into a single DecStack validated against
// the live stack) and added to `consumed`, each exactly once. The live Inven is
// NEVER mutated here; the caller applies the merged diff once, post-commit. Do NOT pre-decrement the
// stacks AND subtract `consumed` — that double-counts.
//
// ASSUMPTION (mirrors productionMaterialCount): a recipe never lists the same material item_no twice.
// The index-by-index spends would over-count a duplicated material's affordability, but the batch
// door folds the itemstore consume by item_no and witem.ValidateDiff would then reject — so
// the worst case is a legitimate settle rejected, never an over-spend. No current recipe duplicates a
// material; the localbackend backend folds by distinct item_no (a documented, pre-existing divergence).
// The cargo-fallback extension (선창): when the FirstFleet is docked at the homestead,
// ownedByNo also counts the fleet's cargo (net of what earlier facilities already drew
// from it, tracked by the SECOND cumulative map `consumedCargo` — the mirror of
// `consumed` for inventory). Each spend is split itemstore-first then cargo, so facility
// B sees the cargo facility A already consumed (no intra-batch double-spend). All cargo
// draws fold into ONE `newCargo` slice → ONE appendCargoUpdate → ONE Fleet in the response.
// Returns the per-facility rows, the merged inventory consume diff, the post-batch cargo
// slice, and cargoChanged (true iff any spend drew from cargo).
func settleAllFacilities(s *session.FSession, now int64,
) ([]wdb.FFacilitySettlementRow, *genv.FItemDiff, []genv.FFleetCargo, bool) {
	facility := s.Store().Facility
	inven := s.Store().Inven

	fleet := wfleet.FirstFleet(s.Store())
	docked := fleet != nil && wfleet.IsFirstFleetDockedAtHomestead(s.Store())

	// facility_id ascending — deterministic contested-material order.
	ids := make([]cms.FFacilityId, 0, len(facility.MapByFacilityId))
	for id := range facility.MapByFacilityId {
		ids = append(ids, id)
	}
	slices.Sort(ids)

	consumed := make(map[cms.FItemNo]int32)      // itemstore consumed so far this batch
	consumedCargo := make(map[cms.FItemNo]int32) // 선창 cargo consumed so far this batch
	liveInv := func(itemNo cms.FItemNo) int32 {
		if stackItem := witem.GetStackable(inven, itemNo); stackItem != nil {
			return int32(stackItem.GetAmount())
		}
		return 0
	}
	ownedByNo := func(itemNo cms.FItemNo) int32 {
		invAvail := liveInv(itemNo) - consumed[itemNo]
		cargoAvail := int32(0)
		if docked {
			cargoAvail = int32(genv.CargoAmountByNo(fleet.Cargo, itemNo)) - consumedCargo[itemNo]
		}
		return invAvail + cargoAvail
	}

	var settled []wdb.FFacilitySettlementRow
	mergedDiff := genv.NewItemDiff()
	var newCargo []genv.FFleetCargo
	if fleet != nil {
		newCargo = fleet.Cargo
	}
	cargoChanged := false

	// Friend-help boost windows for this user's facilities, read once for the whole batch (a
	// facility absent from the map settles at the normal rate). A read failure degrades to "no
	// boosts" rather than failing the whole status load — the next settle re-reads the side table,
	// so at worst one boosted cycle settles at the normal rate.
	boosts, err := wdb.LoadFacilityHelpBoosts(s.UserId())
	if err != nil {
		boosts = nil
	}

	for _, id := range ids {
		f := facility.MapByFacilityId[id]
		// settleFacilityOnce assumes the facility is placed; the placed check is the caller's.
		if f.State != cms.FacilityStatePlaced {
			continue
		}

		// boosts[id] is the zero FFacilityHelpBoost (zero window = no boost) when the facility has
		// no side-table row, so the map lookup is safe for every facility.
		boost := boosts[id]
		res, ok := settleFacilityOnce(f, now, ownedByNo, boost.BoostStartTime, boost.ExpireTime)
		if !ok {
			continue // silently skip a non-settleable facility (no recipe/crew/time/materials).
		}

		// Fold this facility's spends into the ONE merged diff and the cumulative
		// accumulators through the shared cargo-aware batch door: each spend is split
		// itemstore-first then cargo, and the consumed/consumedCargo accumulators (passed by
		// reference) make the next (higher facility_id) facility see both reductions —
		// preventing intra-batch double-spend. ownedByNo already guaranteed combined
		// sufficiency (invAvail + cargoAvail >= amount) for every spend, so the cargo part
		// never exceeds the remaining cargo.
		for _, spend := range res.Spends {
			var ch bool
			newCargo, ch = witem.ConsumeWithCargoFallbackBatch(
				inven, spend.ItemNo, spend.Amount, mergedDiff, newCargo, consumed, consumedCargo)
			cargoChanged = cargoChanged || ch
		}

		settled = append(settled, wdb.FFacilitySettlementRow{
			FacilityId:        f.Id,
			NewProducedCount:  res.NewProducedCount,
			NewProductionNo:   res.NewProductionNo,
			NewProducingStart: res.NewProducingStart,
		})
	}

	return settled, mergedDiff, newCargo, cargoChanged
}

// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalFacilityBackend.cs#KeepAsync — change both sides
func handleKeep(c *gin.Context) {
	packet := &c2l.FFacilityKeep{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	facility := s.Store().Facility

	item, ok := facility.MapByFacilityId[packet.FacilityId]
	if !ok {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	if item.State != cms.FacilityStatePlaced {
		rtutil.JsonSerr(c, serr.CodeFacilityNotPlaced)
		return
	}

	cmsRow, ok := cms.Facility[item.No]
	if !ok || !cmsRow.IsKeepable {
		rtutil.JsonSerr(c, serr.CodeFacilityNotKeepable)
		return
	}

	// item.AssignedCrewNo is the DERIVED view of crews.assigned_id, filled at
	// crew/status (gated here by ValidateStoreComplete — the store is fully
	// loaded). The crew-clear rides the SAME batch as the facilities UPDATE
	// inside wdb.KeepFacility (crash between two txs would leave a dangling
	// assignment that a later facility-delete via item Dec makes permanent).
	// AssignedCrewNo is also read by the pending-production gate below.

	// Reject Keep when the facility has uncollected OR immediately-collectable
	// production output — Keeping it (off-map into inventory) would strand it. This is
	// the shared three-condition predicate (produced_count > 0, OR crew + recipe +
	// elapsed time + materials for >=1 cycle), NOT a bare produced_count check: a
	// facility mid-run whose time has elapsed but is unsettled must also be blocked.
	now := timeop.UnixSecNow().Unix()
	if hasPendingProduction(item, s.Store().Inven, now) {
		rtutil.JsonSerr(c, serr.CodeFacilityOutputUncollected)
		return
	}
	assignedCrewNo := item.AssignedCrewNo

	if err := wdb.KeepFacility(s.UserId(), packet.FacilityId, assignedCrewNo); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeFacilitySaveFailed, err)
		return
	}

	item.State = cms.FacilityStateInventory
	item.AssignedCrewNo = cms.FCrewNo(0)
	item.PosX = 0
	item.PosY = 0
	item.ProductionNo = cms.FProductionNo(0)
	// produced_production_no is cleared alongside production_no: a kept facility holds
	// no pending output (the hasPendingProduction gate above guarantees produced_count
	// == 0), so the sticky recipe pointer is reset too (matches KeepFacility's DB write).
	item.ProducedProductionNo = cms.FProductionNo(0)

	// Memory mirror of the batch's crews UPDATE.
	if assignedCrewNo != 0 {
		if crewItem, ok := s.Store().Crew.Map[assignedCrewNo]; ok {
			crewItem.AssignedId = 0
			crewItem.ShipCabinIdx = 0
		}
	}

	c.JSON(http.StatusOK, &l2c.FFacilityKeep{Facility: wfacility.ToProtoFacility(item)})
}

// handleAssignCrew implements POST /facility/assignCrew {facility_id, crew_no}.
//
// Declarative last-write-wins: crew_no != 0 assigns that crew to the target
// facility, auto-moving it off any other facility and auto-unassigning the
// target's previous crew; crew_no == 0 unassigns the target's current crew.
// crews.assigned_id is the only persisted state — the facility-side
// assigned_crew_no is a derived memory view re-derived via
// wfacility.DeriveAssignedCrew after the write.
//
// Response carries EVERY facility whose derived assigned_crew_no changed and
// EVERY crew whose assigned_id changed (assigned / displaced / unassigned) —
// duplicated info accepted deliberately for client convenience.
//
// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalFacilityBackend.cs#AssignCrewAsync — change both sides
func handleAssignCrew(c *gin.Context) {
	packet := &c2l.FFacilityAssignCrew{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	facility := s.Store().Facility

	// The crew store is already loaded and every derived view is current
	// (filled at crew/status, gated here by ValidateStoreComplete). The
	// change-set below reads the target facility's CURRENT crew from the
	// derived field — no pre-write force-load needed.
	crew := s.Store().Crew

	target, ok := facility.MapByFacilityId[packet.FacilityId]
	if !ok {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	// Affected sets — keyed insertion-ordered slices (tiny, ≤3 entries each).
	var changes []wdb.FCrewAssignChange
	affectedFacilities := []*genv.FFacilityItem{target}
	var affectedCrews []*genv.FCrewItem

	// Snapshot the target's crew presence BEFORE the change-set mutates anything —
	// the production-clock branch below keys on whether the target was crewless.
	// Read from the derived view (filled at facility/status from the loaded crew).
	wasCrewless := target.AssignedCrewNo == 0

	if packet.CrewNo != 0 {
		crewItem, ok := crew.Map[packet.CrewNo]
		if !ok {
			rtutil.JsonSerr(c, serr.CodeInvalidParam)
			return
		}
		crewRow, ok := cms.Crew[packet.CrewNo]
		if !ok || crewRow.CrewAssignType != cms.CrewAssignTypeFacility {
			rtutil.JsonSerr(c, serr.CodeInvalidParam)
			return
		}
		// A facility-type crew may work ANY facility — no per-facility whitelist.

		// Target's current crew is displaced to unassigned (unless it IS the
		// incoming crew — then this is a no-op reassign onto the same spot).
		if displacedNo := target.AssignedCrewNo; displacedNo != 0 && displacedNo != packet.CrewNo {
			changes = append(changes, wdb.FCrewAssignChange{No: displacedNo})
			if displaced, ok := crew.Map[displacedNo]; ok {
				affectedCrews = append(affectedCrews, displaced)
			}
		}

		// Incoming crew leaves its old facility (CrewAssignType partition:
		// a facility crew can only ever sit on another facility).
		if oldId := cms.FFacilityId(crewItem.AssignedId); oldId != 0 && oldId != target.Id {
			if oldFacility, ok := facility.MapByFacilityId[oldId]; ok {
				affectedFacilities = append(affectedFacilities, oldFacility)
			}
		}

		changes = append(changes, wdb.FCrewAssignChange{
			No:         packet.CrewNo,
			AssignedId: cms.FUi64Id(target.Id),
		})
		affectedCrews = append(affectedCrews, crewItem)
	} else {
		// crew_no == 0: unassign the target's current crew. Idempotent — a
		// crew-less target yields an empty change-set and just echoes state.
		if curNo := target.AssignedCrewNo; curNo != 0 {
			changes = append(changes, wdb.FCrewAssignChange{No: curNo})
			if cur, ok := crew.Map[curNo]; ok {
				affectedCrews = append(affectedCrews, cur)
			}
		}
	}

	// Production-clock side effect — only the ASSIGN-to-a-crewless-facility case touches the
	// facility, and it touches the TARGET alone, so a single optional change rides the combined
	// Option-A primitive (writes facilities BEFORE crews, lock order facilities(11) → crews(12)).
	// Removing a crew (explicit unassign OR auto-move pull) deliberately does NOT clear
	// production_no: the recipe stays SELECTED and the facility enters the "생산 대기" state
	// (production_no set, no crew). "Producing" is the production_no AND assigned_crew_no 2-AND —
	// the client display AND the server settlement (settleAllFacilities / addProducedCount both
	// require a crew) gate on crew presence — so a crewless facility never produces even with a
	// recipe set; re-assigning a crew restamps the clock (the branch below) and resumes it.
	//   - ASSIGN onto a crewless target that already has a recipe (re)STARTS its clock
	//     (producing_start_dt = now); production_no unchanged.
	var facilityChange *wdb.FFacilityProductionClockChange
	if packet.CrewNo != 0 && wasCrewless && target.ProductionNo != 0 {
		facilityChange = &wdb.FFacilityProductionClockChange{
			FacilityId:         target.Id,
			ProductionNo:       target.ProductionNo,
			ProducingStartTime: timeop.UnixSecNow(),
		}
	}

	if err := wdb.SaveCrewAssignmentsWithFacilityClock(s.UserId(), facilityChange, changes); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeCrewSaveFailed, err)
		return
	}

	// Memory mirror of the facility clock change (only the target can change). Kept BEFORE the
	// crew mirror to match the DB batch ordering, though order is irrelevant in memory. The
	// target is already in affectedFacilities, so the response below serializes the new clock.
	if facilityChange != nil {
		target.ProductionNo = facilityChange.ProductionNo
		target.ProducingStartTime = facilityChange.ProducingStartTime
	}

	// Memory mirror: apply the same changes to the crew items, then re-derive
	// the facility-side view from the mutated crew store (already loaded, so a
	// pure in-memory derive) for the response.
	for _, ch := range changes {
		if item, ok := crew.Map[ch.No]; ok {
			item.AssignedId = ch.AssignedId
			item.ShipCabinIdx = ch.ShipCabinIdx
		}
	}
	wfacility.DeriveAssignedCrew(s.Store().Facility, s.Store().Crew)

	out := &l2c.FFacilityAssignCrew{
		Facilities: make([]co.FFacility, 0, len(affectedFacilities)),
		Crews:      make([]co.FCrew, 0, len(affectedCrews)),
	}
	for _, f := range affectedFacilities {
		out.Facilities = append(out.Facilities, wfacility.ToProtoFacility(f))
	}
	for _, item := range affectedCrews {
		out.Crews = append(out.Crews, wcrew.ToProtoCrew(item))
	}

	c.JSON(http.StatusOK, out)
}

// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalFacilityBackend.cs#MoveAsync — change both sides
func handleMove(c *gin.Context) {
	packet := &c2l.FFacilityMove{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	// direction is a 0/1 orientation flag (client renders it as sprite flipX).
	// Reject anything else so a tampered packet cannot store garbage in the
	// `direction` column.
	if packet.Direction != 0 && packet.Direction != 1 {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	s := session.Default(c)

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	facility := s.Store().Facility

	item, ok := facility.MapByFacilityId[packet.FacilityId]
	if !ok {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	switch item.State {
	case cms.FacilityStateInventory:
		if err := wdb.PlaceFacility(s.UserId(), packet.FacilityId, packet.PosX, packet.PosY, packet.Direction); err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeFacilitySaveFailed, err)
			return
		}
		item.State = cms.FacilityStatePlaced
	case cms.FacilityStatePlaced:
		// Persist only when position OR orientation actually changed. A pure
		// rotation (same tile, new direction) must still fall through to the
		// DB write below.
		if item.PosX == packet.PosX && item.PosY == packet.PosY && item.Direction == packet.Direction {
			c.JSON(http.StatusOK, &l2c.FFacilityMove{Facility: wfacility.ToProtoFacility(item)})
			return
		}
		cmsRow, ok := cms.Facility[item.No]
		if !ok || !cmsRow.IsMovable {
			rtutil.JsonSerr(c, serr.CodeFacilityNotMovable)
			return
		}
		if err := wdb.MoveFacility(s.UserId(), packet.FacilityId, packet.PosX, packet.PosY, packet.Direction); err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeFacilitySaveFailed, err)
			return
		}
	default:
		rtutil.JsonSerr(c, serr.CodeInvalidState)
		return
	}

	item.PosX = packet.PosX
	item.PosY = packet.PosY
	item.Direction = packet.Direction

	c.JSON(http.StatusOK, &l2c.FFacilityMove{Facility: wfacility.ToProtoFacility(item)})
}
