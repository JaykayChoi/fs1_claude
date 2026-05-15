package wdb

import (
	"database/sql"
	"errors"
	"fs1/cms"
	"fs1/common/dbe"
	"fs1/common/timeop"
	"fs1/lobbyd/genv"
	"time"
)


// LoadFleet reads every fleet row owned by the user from DB and builds a
// populated *genv.FFleet collection. sql.ErrNoRows returns an empty
// collection (not nil).
func LoadFleet(userId cms.FUserId) (*genv.FFleet, error) {
	const query string = `
	SELECT fleet_idx, pos_x, pos_y, target_pos_x, target_pos_y, move_start_dt
	FROM fleets WHERE user_id = ? ORDER BY fleet_idx
	`

	ret := genv.NewFleet()
	rows, err := gDbe.Query(query, userId)
	if err != nil {
		if errors.Is(err, sql.ErrNoRows) {
			return ret, nil
		}
		return nil, err
	}
	defer rows.Close()

	for rows.Next() {
		item := &genv.FFleetItem{}
		var moveStartDt sql.NullTime
		if err := rows.Scan(&item.Idx, &item.PosX, &item.PosY,
			&item.TargetPosX, &item.TargetPosY, &moveStartDt); err != nil {
			return nil, err
		}
		item.MoveStartTime = dbe.ToTime(&moveStartDt)
		ret.Add(item)
	}

	return ret, rows.Err()
}

// CountFleets returns the number of fleet rows the user owns.
// Used by GiveDefaultFleets for idempotency.
func CountFleets(userId cms.FUserId) (int, error) {
	const query string = `SELECT COUNT(*) FROM fleets WHERE user_id = ?`
	var n int
	if err := gDbe.QueryRow(query, userId).Scan(&n); err != nil {
		if errors.Is(err, sql.ErrNoRows) {
			return 0, nil
		}
		return 0, err
	}
	return n, nil
}

// SetFleetTarget updates pos_x/y (client-reported current position snapshot),
// target_pos_x/y, and move_start_dt for a single fleet row. The client sends
// its current position together with the new target so a mid-flight retarget
// records an accurate departure point — without this, the next retarget would
// resume from the stale pre-move position stored in DB.
func SetFleetTarget(userId cms.FUserId, fleetIdx cms.FDefaultFleetNo,
	posX, posY, targetPosX, targetPosY int32, moveStartTime time.Time) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}
	batch.ModifySingle(
		`UPDATE fleets SET pos_x = ?, pos_y = ?, target_pos_x = ?, target_pos_y = ?, move_start_dt = ?, updated_dt = CURRENT_TIMESTAMP()
		 WHERE user_id = ? AND fleet_idx = ?`,
		posX, posY, targetPosX, targetPosY, moveStartTime, userId, fleetIdx,
	)
	return batch.End()
}

// SetFleetArrive snaps the row's pos_x/y to the existing target_pos_x/y and
// stamps move_start_dt = now. The client calls this when its calculator
// reports arrival so the server's stored snapshot reflects that the fleet is
// now at rest. target_pos_x/y are intentionally untouched — the row's
// (pos_x == target_pos_x && pos_y == target_pos_y) invariant becomes the
// "fleet is stationary" signal for subsequent reads.
func SetFleetArrive(userId cms.FUserId, fleetIdx cms.FDefaultFleetNo,
	posX, posY int32, moveStartTime time.Time) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}
	batch.ModifySingle(
		`UPDATE fleets SET pos_x = ?, pos_y = ?, move_start_dt = ?, updated_dt = CURRENT_TIMESTAMP()
		 WHERE user_id = ? AND fleet_idx = ?`,
		posX, posY, moveStartTime, userId, fleetIdx,
	)
	return batch.End()
}

// SaveFleets persists a batch of fleet items for seeding via INSERT.
func SaveFleets(userId cms.FUserId, items []*genv.FFleetItem) error {
	if len(items) == 0 {
		return nil
	}

	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	builder := dbe.NewInsUpdBuilder("fleets", []string{
		"user_id", "fleet_idx", "pos_x", "pos_y",
		"target_pos_x", "target_pos_y", "move_start_dt", "updated_dt",
	})

	curTime := timeop.UnixSecNow()
	for _, f := range items {
		var moveStartDt any
		if !f.MoveStartTime.IsZero() {
			moveStartDt = f.MoveStartTime
		} else {
			moveStartDt = nil
		}
		builder.AddValues(userId, f.Idx, f.PosX, f.PosY,
			f.TargetPosX, f.TargetPosY, moveStartDt, curTime)
	}

	builder.AddUpdate("updated_dt = VALUES(updated_dt)")

	if builder.RowCount() == 0 {
		return nil
	}

	query, vals := builder.Build()
	batch.ModifyN(builder.RowCount(), query, vals...)

	return batch.End()
}
