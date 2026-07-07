package fleet

import (
	"slices"

	"fs1/cms"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/wdb"
)

// buildRosterChanges validates crewNos as `target`'s NEW FULL ROSTER (order preserved;
// crewNos[i] → cabin i+1, 1-BASED; [0] = captain) and computes the crew-assignment
// change-set plus the affected ship/crew sets for the response. It is PURE: no DB writes,
// no memory mutation — the caller persists (wdb.SaveCrewAssignments or wdb.SaveChangeFleet)
// and mirrors memory. Shared by handleAssignCrew and handleChangeFleet so the roster rules
// (duplicate check, capacity, member validity, declarative last-write-wins) live in ONE
// place rather than being copy-pasted between the two handlers.
//
// Declarative last-write-wins: old roster members absent from crewNos reset to (0,0); a
// crew currently on ANOTHER ship is pulled off it (that ship joins affectedShips so its
// shrunken roster is re-emitted). An empty crewNos is VALID — it clears the whole roster
// (used by handleChangeFleet's fleet→dock direction).
//
// ok=false signals a malformed roster (duplicate crew_no, unknown crew, non-Ship assign
// type, over cabin capacity); the caller responds serr.CodeInvalidParam. This mirrors the
// schema-level rejects handleAssignCrew used inline before the extraction.
func buildRosterChanges(target *genv.FShipItem, crewNos []cms.FCrewNo, crew *genv.FCrew, ship *genv.FShip) (changes []wdb.FCrewAssignChange, affectedShips []*genv.FShipItem, affectedCrews []*genv.FCrewItem, ok bool) {
	// Duplicate crew_no in the roster is a malformed request.
	seen := make(map[cms.FCrewNo]struct{}, len(crewNos))
	for _, no := range crewNos {
		if _, dup := seen[no]; dup {
			return nil, nil, nil, false
		}
		seen[no] = struct{}{}
	}

	// Capacity: the roster must fit the ship's cabins.
	shipRow, exists := cms.Ship[target.No]
	if !exists || len(crewNos) > int(shipRow.MaxAssignableCrew) {
		return nil, nil, nil, false
	}

	// Validate every roster member BEFORE building any change (all-or-nothing).
	for _, no := range crewNos {
		if _, exists := crew.Map[no]; !exists {
			return nil, nil, nil, false
		}
		crewRow, exists := cms.Crew[no]
		if !exists || crewRow.CrewAssignType != cms.CrewAssignTypeShip {
			return nil, nil, nil, false
		}
	}

	affectedShips = []*genv.FShipItem{target}

	// Old roster members absent from the new list → fully unassigned (0,0).
	for _, oldNo := range target.AssignedCrewNos {
		if _, kept := seen[oldNo]; kept {
			continue
		}
		changes = append(changes, wdb.FCrewAssignChange{No: oldNo})
		if item, exists := crew.Map[oldNo]; exists {
			affectedCrews = append(affectedCrews, item)
		}
	}

	// New roster: crewNos[i] → cabin i+1 (1-BASED; [0] = captain). A crew arriving from
	// another ship pulls that ship into the affected set so its shrunken roster is re-emitted.
	for i, no := range crewNos {
		item := crew.Map[no]
		if oldShipId := cms.FShipId(item.AssignedId); oldShipId != 0 && oldShipId != target.Id {
			if otherShip, exists := ship.MapById[oldShipId]; exists &&
				!slices.Contains(affectedShips, otherShip) {
				affectedShips = append(affectedShips, otherShip)
			}
		}
		changes = append(changes, wdb.FCrewAssignChange{
			No:           no,
			AssignedId:   cms.FUi64Id(target.Id),
			ShipCabinIdx: int8(i + 1),
		})
		affectedCrews = append(affectedCrews, item)
	}

	return changes, affectedShips, affectedCrews, true
}
