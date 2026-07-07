package wdb

import (
	"database/sql"
	"errors"
	"fs1/cms"
	"fs1/common/dbe"
	"fs1/common/timeop"
	"fs1/lobbyd/genv"
)

// LoadShipyard reads the user's single shipyards row and builds a *genv.FShipyard.
// sql.ErrNoRows returns the NewShipyard() default (level 1, exp 0, nothing building)
// rather than an error — a user who has never built a ship simply has no row yet.
//
// building_start_dt is scanned via sql.NullTime → dbe.ToTime for uniformity with the
// _dt↔Time convention; the column is NOT NULL DEFAULT CURRENT_TIMESTAMP so NULL never
// actually occurs, and the value is ignored while idle (idle gates on
// building_ship_no == 0, never on the timestamp — see genv.FShipyard).
func LoadShipyard(userId cms.FUserId) (*genv.FShipyard, error) {
	const query string = `
	SELECT level, exp, building_ship_no, building_start_dt
	FROM shipyards WHERE user_id = ?
	`

	sy := &genv.FShipyard{}
	var buildingStartDt sql.NullTime
	err := gDbe.QueryRow(query, userId).Scan(&sy.Level, &sy.Exp, &sy.BuildingShipNo, &buildingStartDt)
	if err != nil {
		if errors.Is(err, sql.ErrNoRows) {
			return genv.NewShipyard(), nil
		}
		return nil, err
	}
	sy.BuildingStartTime = dbe.ToTime(&buildingStartDt)
	return sy, nil
}

// SaveBuildShip atomically applies a build start in ONE transaction: the material
// deductions (itemDiff, items(8)) FIRST, then the shipyards row upsert recording the
// in-progress build, then the 선창 cargo-fallback tail (fleets(15)) when the material
// consume drew a shortfall from the FirstFleet's cargo. Lock order items(8) →
// shipyards(13) → fleets(15) — strictly ascending (GO_RULE.md §RDB Locking Order).
//
// The shipyards write is INSERT ... ON DUPLICATE KEY UPDATE so a user whose row does
// not yet exist (no prior getShip/buildShip) is created, while an existing row has its
// build slot + start stamped. building_start_dt = sy.BuildingStartTime (the build's
// now). Level/Exp are written from sy on INSERT (defaults for a brand-new row) and
// left untouched on UPDATE.
//
// fleetIdx/newCargo/cargoChanged carry the cargo-fallback tail: when the build materials
// drew a shortfall from docked cargo, the fleets UPDATE rides this same transaction in the
// canonical slot (after shipyards, mirror of SaveFacilityBuy's appendCargoUpdate tail).
// cargoChanged=false ⇒ byte-identical to the pre-cargo behavior (no fleets write).
func SaveBuildShip(userId cms.FUserId, itemDiff *genv.FItemDiff, sy *genv.FShipyard,
	fleetIdx cms.FDefaultFleetNo, newCargo []genv.FFleetCargo, cargoChanged bool) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	// items(8) first (lock order) — the material deduct.
	saveInventoryBatch(userId, itemDiff, batch)

	// shipyards(13) next (lock order). ON DUPLICATE KEY covers the no-row user.
	const query string = `
	INSERT INTO shipyards (user_id, level, exp, building_ship_no, building_start_dt)
	VALUES (?, ?, ?, ?, ?)
	ON DUPLICATE KEY UPDATE
		building_ship_no = VALUES(building_ship_no),
		building_start_dt = VALUES(building_start_dt),
		updated_dt = CURRENT_TIMESTAMP()
	`
	batch.ModifyN(1, query, userId, sy.Level, sy.Exp, sy.BuildingShipNo, sy.BuildingStartTime)

	// fleets(15) last (lock order) — cargo-fallback tail, no-op unless cargo changed.
	if err := appendCargoUpdate(batch, userId, fleetIdx, newCargo, cargoChanged); err != nil {
		return err
	}

	return batch.End()
}

// SaveGetShip atomically applies a completed-build collection in ONE transaction: the
// shipyards UPDATE (clear the build slot, persist the advanced exp/level) FIRST, then
// the new ships row INSERT following SaveShips' builder shape. Lock order
// shipyards(13) → ships(14) — strictly ascending.
//
// building_start_dt is INTENTIONALLY left at its prior value (not reset to a sentinel):
// idle is gated solely on building_ship_no == 0 (see genv.FShipyard /
// wfleet.ToProtoShipyard), and the next buildShip overwrites it. No trackDiff — creating
// a ships row is not an item grant (GetItem does not apply).
func SaveGetShip(userId cms.FUserId, newShip *genv.FShipItem, sy *genv.FShipyard) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	// shipyards first (lock order): clear the build slot + persist advanced exp/level.
	// The row is guaranteed to exist here — getShip only runs when building_ship_no != 0,
	// which a prior buildShip upsert created.
	batch.ModifySingle(
		`UPDATE shipyards SET building_ship_no = 0, exp = ?, level = ?, updated_dt = CURRENT_TIMESTAMP()
		 WHERE user_id = ?`,
		sy.Exp, sy.Level, userId,
	)

	// ships next (lock order): the new ship row, mirroring SaveShips' INSERT builder.
	builder := dbe.NewInsUpdBuilder("ships", []string{
		"user_id", "ship_id", "ship_no", "fleet_idx", "fleet_formation_idx", "updated_dt",
	})
	builder.AddValues(userId, newShip.Id, newShip.No, newShip.FleetIdx, newShip.FleetFormationIdx, timeop.UnixSecNow())
	builder.AddUpdate("updated_dt = VALUES(updated_dt)")
	query, vals := builder.Build()
	batch.ModifyN(builder.RowCount(), query, vals...)

	return batch.End()
}
