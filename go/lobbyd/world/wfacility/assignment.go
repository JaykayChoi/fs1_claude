package wfacility

import (
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/genv"
)

// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalAssignmentRebuilder.cs#LocalAssignmentRebuilder — change both sides
// (LocalAssignmentRebuilder is a 1:2 twin — it mirrors BOTH this DeriveAssignedCrew and
// wfleet.DeriveShipRosters; its facility clear+refill region is this func's twin.)
// DeriveAssignedCrew populates the derived, memory-only FFacilityItem.AssignedCrewNo
// view from the ALREADY-LOADED crew store. crews.assigned_id is the only persisted
// assignment state; the facility-side AssignedCrewNo is a view rebuilt from the crew
// map and NEVER written to DB.
//
// This is a PURE in-memory derive (no DB access) — which is why it lives in the
// world/domain layer (wfacility) and not in wdb. The crew is loaded first in the login
// sweep, so there is nothing to load here.
//
// Contract:
//   - Crew is passed in (already loaded). This helper does NOT force-load it — in the
//     login sweep crew is loaded BEFORE facility, and mutation handlers re-derive after
//     their own write with the crew already present.
//   - Clears EVERY facility's AssignedCrewNo, then refills from the crew map so a crew
//     unassigned since the last derive does not strand a stale value.
//   - nil-guards: facility nil or crew nil → no-op.
//
// crew_assign_type partitions the assigned_id namespace: only FACILITY-type crews point
// at facility_ids (ship-type crews point at ship_ids), so this and
// wfleet.DeriveShipRosters never overlap.
func DeriveAssignedCrew(facility *genv.FFacility, crew *genv.FCrew) {
	if facility == nil || crew == nil {
		return
	}

	// Clear pass — a crew unassigned since the last derive must not leave a
	// stale facility-side value behind.
	for _, f := range facility.MapByFacilityId {
		f.AssignedCrewNo = cms.FCrewNo(0)
	}

	// Fill pass — FACILITY-type crews with a non-zero assigned_id set the
	// AssignedCrewNo on the facility their assigned_id (a facility_id) points at.
	for _, item := range crew.Map {
		if item.AssignedId == 0 {
			continue
		}
		row, ok := cms.Crew[item.No]
		if !ok {
			// CMS row removed after the DB row was written. Skip — the
			// assignment is unrenderable until CMS and DB are reconciled.
			zapper.Warn("Crew row has no CMS definition — derived assignment skipped",
				"CrewNo", int(item.No))
			continue
		}
		if row.CrewAssignType != cms.CrewAssignTypeFacility {
			continue
		}
		if f, ok := facility.MapByFacilityId[cms.FFacilityId(item.AssignedId)]; ok {
			f.AssignedCrewNo = item.No
		}
	}
}
