package wdb

import (
	"database/sql"
	"errors"
	"fs1/cms"
	"fs1/common/dbe"
	"fs1/common/timeop"
	"fs1/common/zapper"
	"fs1/lobbyd/genv"
)

// LoadCrew reads every crew row owned by the user from DB and builds
// a populated *genv.FCrew collection. sql.ErrNoRows returns an empty
// collection (not nil), mirroring LoadFacility's behavior.
func LoadCrew(userId cms.FUserId) (*genv.FCrew, error) {
	const query string = `
	SELECT crew_no, assigned_id, ship_cabin_idx FROM crews WHERE user_id = ? ORDER BY crew_no
	`

	ret := genv.NewCrew()
	rows, err := gDbe.Query(query, userId)
	if err != nil {
		if errors.Is(err, sql.ErrNoRows) {
			return ret, nil
		}
		return nil, err
	}
	defer rows.Close()

	for rows.Next() {
		item := &genv.FCrewItem{}
		if err := rows.Scan(&item.No, &item.AssignedId, &item.ShipCabinIdx); err != nil {
			return nil, err
		}
		ret.Add(item)
	}

	return ret, rows.Err()
}

// FCrewAssignChange describes one crew's new assignment state for
// SaveCrewAssignments. AssignedId 0 = unassign; ShipCabinIdx is 1-based for
// ship assignments (cabin 1 = captain) and MUST be 0 for facility
// assignments and unassigns.
type FCrewAssignChange struct {
	No           cms.FCrewNo
	AssignedId   cms.FUi64Id
	ShipCabinIdx int8
}

// SaveCrewAssignments persists a set of crew assignment changes in ONE
// transaction. A single fleet/assignCrew can move crews off another ship and
// onto the target (multiple rows) — committing them piecemeal could leave a
// crew stranded half-moved on a crash, so all UPDATEs ride one batch.
//
// Only the crews table is touched here (lock order: crews stands alone, no
// multi-table ordering concern). The one flow whose crew-clear must share a
// batch with ANOTHER table is facility keep — that lives in KeepFacility
// (facilities → crews, lock order respected), NOT here.
func SaveCrewAssignments(userId cms.FUserId, changes []FCrewAssignChange) error {
	if len(changes) == 0 {
		return nil
	}

	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	for _, ch := range changes {
		batch.ModifySingle(
			`UPDATE crews SET assigned_id = ?, ship_cabin_idx = ?, updated_dt = CURRENT_TIMESTAMP()
			 WHERE user_id = ? AND crew_no = ?`,
			ch.AssignedId, ch.ShipCabinIdx, userId, ch.No,
		)
	}

	return batch.End()
}

// saveCrewsBatch handles ItemType=Crew actions from an ItemDiff.
// Crew ownership is stored as (user_id, crew_no) — one row per crew type per user.
// Mirrors saveFacilitiesBatch but uses the crews table PK instead of a sqflake id.
//
// RDB access order: this runs AFTER facilities in saveInventoryBatch
// because the table lock order is: ... → facilities → crews (see GO_RULE.md).
func saveCrewsBatch(userId cms.FUserId, itemDiff *genv.FItemDiff, batch dbe.IBatch) int {
	curTime := timeop.UnixSecNow()
	count := 0

	for _, action := range itemDiff.Actions {
		if action.Err() != nil {
			continue
		}
		row := action.Row()
		if !cms.IsCrewType(row.ItemType) {
			continue
		}

		if len(row.CrewNo) == 0 {
			zapper.Warn("Crew item has no CrewNo mapping",
				"UserId", int(userId), "ItemNo", row.No)
			continue
		}
		crewNo := row.CrewNo[0]

		switch action.Type() {
		case genv.ItemActionTypeIncStack, genv.ItemActionTypeIncUnique:
			batch.ModifyN(1,
				`INSERT INTO crews (user_id, crew_no, updated_dt, created_dt) VALUES (?, ?, ?, ?)
				ON DUPLICATE KEY UPDATE updated_dt = VALUES(updated_dt)`,
				userId, crewNo, curTime, curTime)
			count++
		case genv.ItemActionTypeDecStack, genv.ItemActionTypeDecUnique:
			batch.ModifySingle(
				"DELETE FROM crews WHERE user_id = ? AND crew_no = ?",
				userId, crewNo)
			count++
		default:
			zapper.Warn("Unsupported crew action type",
				"UserId", int(userId), "ItemNo", action.No(), "ActionType", action.Type())
		}
	}

	return count
}
