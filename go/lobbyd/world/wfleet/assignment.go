package wfleet

import (
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/genv"
	"sort"
)

// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalAssignmentRebuilder.cs#LocalAssignmentRebuilder — change both sides
// (LocalAssignmentRebuilder is a 1:2 twin — it mirrors BOTH this DeriveShipRosters and
// wfacility.DeriveAssignedCrew; its ship-roster clear + order pass is this func's twin.)
// DeriveShipRosters populates each ship's derived, memory-only
// FShipItem.AssignedCrewNos roster from the ALREADY-LOADED crew store, ordered by
// ship_cabin_idx ASC. crews.assigned_id (+ ship_cabin_idx) is the only persisted
// assignment state; the ship-side roster is a view rebuilt from the crew map and NEVER
// written to DB.
//
// This is a PURE in-memory derive (no DB access) — which is why it lives in the
// world/domain layer (wfleet) and not in wdb. The crew is loaded first in the login
// sweep, so there is nothing to load here.
//
// Contract:
//   - Crew is passed in (already loaded). This helper does NOT force-load it (see
//     wfacility.DeriveAssignedCrew).
//   - Clears EVERY ship's roster, then refills from the crew map, then orders each
//     roster by ship_cabin_idx ASC.
//   - nil-guards: fleet nil, fleet.Ships nil, or crew nil → no-op.
//
// crew_assign_type partitions the assigned_id namespace: only SHIP-type crews point at
// ship_ids, so this and wfacility.DeriveAssignedCrew never overlap.
func DeriveShipRosters(fleet *genv.FFleet, crew *genv.FCrew) {
	if fleet == nil || fleet.Ships == nil || crew == nil {
		return
	}

	// Clear pass.
	for _, s := range fleet.Ships.MapById {
		s.AssignedCrewNos = nil
	}

	// Fill pass — SHIP-type crews with a non-zero assigned_id append onto the
	// ship their assigned_id (a ship_id) points at.
	for _, item := range crew.Map {
		if item.AssignedId == 0 {
			continue
		}
		row, ok := cms.Crew[item.No]
		if !ok {
			zapper.Warn("Crew row has no CMS definition — derived assignment skipped",
				"CrewNo", int(item.No))
			continue
		}
		if row.CrewAssignType != cms.CrewAssignTypeShip {
			continue
		}
		if s, ok := fleet.Ships.MapById[cms.FShipId(item.AssignedId)]; ok {
			s.AssignedCrewNos = append(s.AssignedCrewNos, item.No)
		}
	}

	// Order pass: a ship's roster is its crews sorted by ship_cabin_idx ASC.
	// Cabins are 1-BASED (cabin 1 = captain), so after the sort the first
	// element is the captain. Index gaps (an assigned crew item was deleted)
	// are accepted — first-by-index remains captain.
	for _, s := range fleet.Ships.MapById {
		if len(s.AssignedCrewNos) < 2 {
			continue
		}
		nos := s.AssignedCrewNos
		sort.Slice(nos, func(i, j int) bool {
			return crew.Map[nos[i]].ShipCabinIdx < crew.Map[nos[j]].ShipCabinIdx
		})
	}
}
