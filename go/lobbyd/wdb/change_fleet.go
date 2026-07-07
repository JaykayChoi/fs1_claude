package wdb

import (
	"fs1/cms"
)

// SaveChangeFleet atomically applies a ship's fleet move in ONE transaction: the crew
// roster changes FIRST (crews table), then the ship's fleet_idx UPDATE (ships table).
// Lock order crews(12) → ships(14) — strictly ascending per GO_RULE.md.
//
// Why one batch: moving a ship between the dock and a fleet writes BOTH the ship's
// fleet_idx AND its crew roster. Committing them piecemeal could leave a fleet ship with
// no crew (or a dock ship still carrying crew) on a crash — breaking the "fleet_idx≥1 ⇒
// ≥1 crew" invariant. Unlike SaveCrewAssignments (crews-only), this persister spans both
// tables, so it is a SEPARATE function — SaveCrewAssignments is left untouched for
// handleAssignCrew.
//
// The ships UPDATE runs even when `changes` is empty (e.g. re-assigning an already-crewed
// ship's roster with no net change, or moving a crewless dock ship). A no-op fleet_idx
// UPDATE (same value) still reports 1 matched row under CLIENT_FOUND_ROWS, so ModifySingle
// is safe here — the SQLite localbackend twin must tolerate changes()==0 to match.
func SaveChangeFleet(userId cms.FUserId, shipId cms.FShipId, fleetIdx cms.FDefaultFleetNo, formationIdx int32, changes []FCrewAssignChange) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	// crews first (lock order): the roster changes (unassigns + new cabin assignments).
	for _, ch := range changes {
		batch.ModifySingle(
			`UPDATE crews SET assigned_id = ?, ship_cabin_idx = ?, updated_dt = CURRENT_TIMESTAMP()
			 WHERE user_id = ? AND crew_no = ?`,
			ch.AssignedId, ch.ShipCabinIdx, userId, ch.No,
		)
	}

	// ships next (lock order): the ship's fleet_idx move + its in-fleet formation position.
	// A no-op value still matches 1 row (CLIENT_FOUND_ROWS), so ModifySingle holds.
	batch.ModifySingle(
		`UPDATE ships SET fleet_idx = ?, fleet_formation_idx = ?, updated_dt = CURRENT_TIMESTAMP()
		 WHERE user_id = ? AND ship_id = ?`,
		int32(fleetIdx), formationIdx, userId, shipId,
	)

	return batch.End()
}
