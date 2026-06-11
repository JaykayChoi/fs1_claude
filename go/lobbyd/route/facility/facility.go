package facility

import (
	"fs1/cms"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/wcrew"
	"fs1/lobbyd/world/wfacility"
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
}

// handleStatus is a READ endpoint: load-from-DB → cache-in-memory → respond.
// Memory is used as a cache here; write APIs maintain the memory as the source
// of truth (see .claude/memory/go.md API Coding Flow).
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

	// assigned_crew_no is a derived view of crews.assigned_id — the rebuild
	// (which force-loads the crew store) must run before serializing so the
	// field is correct even when /crew/status was never called this session.
	if err := wdb.RebuildDerivedAssignments(s.UserId(), s.Store()); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeCrewLoadFailed, err)
		return
	}

	out := &l2c.FFacilityStatus{
		Facilities: wfacility.ToProtoFacilities(facility),
	}

	c.JSON(http.StatusOK, out)
}

func handleKeep(c *gin.Context) {
	packet := &c2l.FFacilityKeep{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)

	facility := s.Store().Facility
	if facility == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidState)
		return
	}

	item, ok := facility.MapByFacilityId[packet.FacilityId]
	if !ok {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	if item.State != cms.FacilityStatePlaced {
		rtutil.JsonSerr(c, serr.CodeInvalidState)
		return
	}

	if item.ProducedCount > 0 {
		rtutil.JsonSerr(c, serr.CodeInvalidState)
		return
	}

	cmsRow, ok := cms.Facility[item.No]
	if !ok || !cmsRow.IsKeepable {
		rtutil.JsonSerr(c, serr.CodeInvalidState)
		return
	}

	// item.AssignedCrewNo is derived from crews.assigned_id. The rebuild
	// (force-loading the crew store) must run BEFORE the keep — if
	// /crew/status never ran this session the field is empty and the keep
	// would silently strand the crew's assigned_id in DB. The crew-clear
	// itself rides the SAME batch as the facilities UPDATE inside
	// wdb.KeepFacility (crash between two txs would leave a dangling
	// assignment that a later facility-delete via item Dec makes permanent).
	if err := wdb.RebuildDerivedAssignments(s.UserId(), s.Store()); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeCrewLoadFailed, err)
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
// assigned_crew_no is a derived memory view refreshed via
// wdb.RebuildDerivedAssignments after the write.
//
// Response carries EVERY facility whose derived assigned_crew_no changed and
// EVERY crew whose assigned_id changed (assigned / displaced / unassigned) —
// duplicated info accepted deliberately for client convenience.
func handleAssignCrew(c *gin.Context) {
	packet := &c2l.FFacilityAssignCrew{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)

	facility := s.Store().Facility
	if facility == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidState)
		return
	}

	// Force-load the crew store + bring every derived view current. The
	// change-set below reads the target facility's CURRENT crew from the
	// derived field, so this must run before any validation that uses it.
	if err := wdb.RebuildDerivedAssignments(s.UserId(), s.Store()); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeCrewLoadFailed, err)
		return
	}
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
		// assignable_facilities is a facility_no whitelist — EXCEPT an empty
		// array means the crew may work ANY facility (wildcard, by design).
		if len(crewRow.AssignableFacilities) > 0 &&
			!slices.Contains(crewRow.AssignableFacilities, target.No) {
			rtutil.JsonSerr(c, serr.CodeInvalidParam)
			return
		}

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

	if err := wdb.SaveCrewAssignments(s.UserId(), changes); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeCrewSaveFailed, err)
		return
	}

	// Memory mirror: apply the same changes to the crew items, then refresh
	// every derived view through the single sanctioned helper (crew store is
	// already loaded, so this is a pure in-memory rebuild).
	for _, ch := range changes {
		if item, ok := crew.Map[ch.No]; ok {
			item.AssignedId = ch.AssignedId
			item.ShipCabinIdx = ch.ShipCabinIdx
		}
	}
	if err := wdb.RebuildDerivedAssignments(s.UserId(), s.Store()); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeCrewLoadFailed, err)
		return
	}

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

	facility := s.Store().Facility
	if facility == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidState)
		return
	}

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
			rtutil.JsonSerr(c, serr.CodeInvalidState)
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
