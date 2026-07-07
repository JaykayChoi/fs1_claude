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
	SELECT fleet_idx, pos_x, pos_y, target_pos_x, target_pos_y, move_start_dt, cargo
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
		var cargoNull sql.NullString
		if err := rows.Scan(&item.Idx, &item.PosX, &item.PosY,
			&item.TargetPosX, &item.TargetPosY, &moveStartDt, &cargoNull); err != nil {
			return nil, err
		}
		item.MoveStartTime = dbe.ToTime(&moveStartDt)
		cargo, err := genv.UnmarshalCargo(cargoNull)
		if err != nil {
			return nil, err
		}
		item.Cargo = cargo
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

// SetFleetTarget updates pos_x/y, target_pos_x/y, and move_start_dt for a
// single fleet row. After ocean-server-authority the column semantics of
// pos_x/pos_y change from "client-reported current snapshot" to
// "server-derived previous-leg expected_pos" — the caller (handleTarget)
// computes ExpectedPosition for the live leg before the retarget and
// passes the rounded result here as the new leg's start. The client no
// longer ships its own position, so there is no defensive role for raw
// client coordinates in this path. See AC #7 + AC #14 + AC #5.5 for the
// rounding contract on the values reaching this function.
func SetFleetTarget(userId cms.FUserId, fleetIdx cms.FDefaultFleetNo,
	startX, startY, targetPosX, targetPosY int32, moveStartTime time.Time) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}
	batch.ModifySingle(
		`UPDATE fleets SET pos_x = ?, pos_y = ?, target_pos_x = ?, target_pos_y = ?, move_start_dt = ?, updated_dt = CURRENT_TIMESTAMP()
		 WHERE user_id = ? AND fleet_idx = ?`,
		startX, startY, targetPosX, targetPosY, moveStartTime, userId, fleetIdx,
	)
	return batch.End()
}

// SetFleetArrive snaps the row's pos_x/y to the existing target_pos_x/y and
// stamps move_start_dt = now. The client calls this when its calculator
// reports arrival so the server's stored snapshot reflects that the fleet is
// now at rest. target_pos_x/y are intentionally untouched — the row's
// (pos_x == target_pos_x && pos_y == target_pos_y) invariant becomes the
// "fleet is stationary" signal for subsequent reads.
//
// IMPORTANT: Use this ONLY for the canonical "client says it arrived"
// flow where the caller is already setting pos_x/y = target_pos_x/y. For
// stuck-position self-repair paths (handleStatus + handleArrive's
// path_unreachable_repaired) that need to write pos AND target together
// to a snapped sea tile, use SetFleetStationary instead — otherwise the
// DB row's target_pos_x/y silently retains the original leg target and
// diverges from the in-memory mirror (the C1 bug surfaced by code review).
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

// SetFleetStationary writes pos_x = target_pos_x = stationaryX,
// pos_y = target_pos_y = stationaryY, and move_start_dt = now as a single
// atomic update. The "fleet is parked here, no in-flight leg" semantic
// is enforced at the DB layer — no caller has to remember to also
// rewrite target_pos_x/y separately. Used by the stuck-position
// self-repair paths (handleStatus + handleArrive path_unreachable_repaired)
// where the snap result must replace BOTH the recorded pos and the
// dangling target from any prior leg.
//
// move_start_dt is stamped to the repair time. Wire-side toProtoFleet's
// stationary short-circuit emits MoveStartUnixSec=0 (per AC #17), so the
// repair timestamp never leaks to clients; it stays as an ops-side
// "last touched" record on the DB row.
func SetFleetStationary(userId cms.FUserId, fleetIdx cms.FDefaultFleetNo,
	stationaryX, stationaryY int32, moveStartTime time.Time) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}
	batch.ModifySingle(
		`UPDATE fleets SET pos_x = ?, pos_y = ?, target_pos_x = ?, target_pos_y = ?, move_start_dt = ?, updated_dt = CURRENT_TIMESTAMP()
		 WHERE user_id = ? AND fleet_idx = ?`,
		stationaryX, stationaryY, stationaryX, stationaryY, moveStartTime, userId, fleetIdx,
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
		"target_pos_x", "target_pos_y", "move_start_dt", "cargo", "updated_dt",
	})

	curTime := timeop.UnixSecNow()
	for _, f := range items {
		var moveStartDt any
		if !f.MoveStartTime.IsZero() {
			moveStartDt = f.MoveStartTime
		} else {
			moveStartDt = nil
		}
		cargoVal, err := genv.MarshalCargo(f.Cargo)
		if err != nil {
			return err
		}
		builder.AddValues(userId, f.Idx, f.PosX, f.PosY,
			f.TargetPosX, f.TargetPosY, moveStartDt, cargoVal, curTime)
	}

	builder.AddUpdate("updated_dt = VALUES(updated_dt)")

	if builder.RowCount() == 0 {
		return nil
	}

	query, vals := builder.Build()
	batch.ModifyN(builder.RowCount(), query, vals...)

	return batch.End()
}

// Ships are owned by the fleet domain, so the ships-table DB access lives
// alongside the fleet access here rather than in a standalone ship file.

// LoadShips reads every ship row owned by the user from DB and builds a
// populated *genv.FShip collection. sql.ErrNoRows returns an empty
// collection (not nil), mirroring LoadFleet's behavior.
//
// AssignedCrewNos is NOT loaded here — it is a derived view rebuilt from the
// crews map by DeriveShipRosters (the ships table has no crew column).
func LoadShips(userId cms.FUserId) (*genv.FShip, error) {
	const query string = `
	SELECT ship_id, ship_no, fleet_idx, fleet_formation_idx FROM ships WHERE user_id = ? ORDER BY ship_id
	`

	ret := genv.NewShip()
	rows, err := gDbe.Query(query, userId)
	if err != nil {
		if errors.Is(err, sql.ErrNoRows) {
			return ret, nil
		}
		return nil, err
	}
	defer rows.Close()

	for rows.Next() {
		item := &genv.FShipItem{}
		if err := rows.Scan(&item.Id, &item.No, &item.FleetIdx, &item.FleetFormationIdx); err != nil {
			return nil, err
		}
		ret.Add(item)
	}

	return ret, rows.Err()
}

// CountShips returns the number of ship rows the user owns.
// Used by giveDefaultShips for idempotency.
func CountShips(userId cms.FUserId) (int, error) {
	const query string = `SELECT COUNT(*) FROM ships WHERE user_id = ?`
	var n int
	if err := gDbe.QueryRow(query, userId).Scan(&n); err != nil {
		if errors.Is(err, sql.ErrNoRows) {
			return 0, nil
		}
		return 0, err
	}
	return n, nil
}

// SaveShips persists a batch of ship items for seeding (DefaultShip) via
// direct batch INSERT. Mirrors SaveFleets.
func SaveShips(userId cms.FUserId, items []*genv.FShipItem) error {
	if len(items) == 0 {
		return nil
	}

	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	builder := dbe.NewInsUpdBuilder("ships", []string{
		"user_id", "ship_id", "ship_no", "fleet_idx", "fleet_formation_idx", "updated_dt",
	})

	curTime := timeop.UnixSecNow()
	for _, s := range items {
		builder.AddValues(userId, s.Id, s.No, s.FleetIdx, s.FleetFormationIdx, curTime)
	}

	builder.AddUpdate("updated_dt = VALUES(updated_dt)")

	if builder.RowCount() == 0 {
		return nil
	}

	query, vals := builder.Build()
	batch.ModifyN(builder.RowCount(), query, vals...)

	return batch.End()
}
