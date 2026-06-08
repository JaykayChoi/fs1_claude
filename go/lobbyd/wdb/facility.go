package wdb

import (
	"database/sql"
	"errors"
	"fs1/cms"
	"fs1/common/dbe"
	"fs1/common/timeop"
	"fs1/common/zapper"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/world/wfacility"
)

// LoadFacility reads every facility row owned by the user from DB and builds
// a populated *genv.FFacility collection. sql.ErrNoRows returns an empty
// collection (not nil), mirroring witem.LoadInventory's behavior.
func LoadFacility(userId cms.FUserId) (*genv.FFacility, error) {
	const query string = `
	SELECT facility_id, facility_no, state, producing_Item_no, produced_count, producing_start_dt, pos_x, pos_y, direction, opt
	FROM facilities WHERE user_id = ? ORDER BY facility_id
	`

	ret := genv.NewFacility()
	rows, err := gDbe.Query(query, userId)
	if err != nil {
		if errors.Is(err, sql.ErrNoRows) {
			return ret, nil
		}
		return nil, err
	}
	defer rows.Close()

	for rows.Next() {
		item := &genv.FFacilityItem{}
		var producingStartDt sql.NullTime
		// Scan opt into a local then route through SetOpt so the derived
		// storageLevel cache is populated on load (scanning into &item.Opt
		// directly would bypass the setter and leave the cache at 0).
		var opt string
		// item.AssignedCrewNo is NOT scanned — the column was dropped from the
		// facilities table. It is a derived memory-only view rebuilt from the
		// crews map (see RebuildDerivedAssignments).
		if err := rows.Scan(&item.Id, &item.No, &item.State, &item.ProducingItemNo,
			&item.ProducedCount, &producingStartDt, &item.PosX, &item.PosY, &item.Direction, &opt); err != nil {
			return nil, err
		}
		item.SetOpt(opt)
		item.ProducingStartTime = dbe.ToTime(&producingStartDt)
		ret.Add(item)
	}

	return ret, rows.Err()
}

// CountFacilities returns the number of facility rows the user owns.
// Used by GiveDefaultFacilities for idempotency.
func CountFacilities(userId cms.FUserId) (int, error) {
	const query string = `SELECT COUNT(*) FROM facilities WHERE user_id = ?`
	var n int
	if err := gDbe.QueryRow(query, userId).Scan(&n); err != nil {
		if errors.Is(err, sql.ErrNoRows) {
			return 0, nil
		}
		return 0, err
	}
	return n, nil
}

// SaveFacilities persists a batch of facility items for seeding
// (DefaultFacility IsOwned=true) via direct batch INSERT.
func SaveFacilities(userId cms.FUserId, items []*genv.FFacilityItem) error {
	if len(items) == 0 {
		return nil
	}

	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	builder := dbe.NewInsUpdBuilder("facilities", []string{
		"user_id", "facility_id", "facility_no", "state",
		"producing_Item_no", "produced_count", "producing_start_dt",
		"pos_x", "pos_y", "direction", "opt", "updated_dt",
	})

	curTime := timeop.UnixSecNow()

	for _, f := range items {
		opt := f.Opt
		if opt == "" {
			opt = "{}"
		}
		var producingStartDt interface{}
		if !f.ProducingStartTime.IsZero() {
			producingStartDt = f.ProducingStartTime
		} else {
			producingStartDt = nil
		}
		builder.AddValues(userId, f.Id, f.No, f.State,
			f.ProducingItemNo, f.ProducedCount, producingStartDt,
			f.PosX, f.PosY, f.Direction, opt, curTime)
	}

	builder.AddUpdate("updated_dt = VALUES(updated_dt)")

	if builder.RowCount() == 0 {
		return nil
	}

	query, vals := builder.Build()
	batch.ModifyN(builder.RowCount(), query, vals...)

	return batch.End()
}

// PlaceFacility changes a facility's state from inventory to placed and sets its position and orientation.
func PlaceFacility(userId cms.FUserId, facilityId cms.FFacilityId, posX, posY, direction int32) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}
	batch.ModifySingle(
		`UPDATE facilities SET state = ?, pos_x = ?, pos_y = ?, direction = ?, updated_dt = CURRENT_TIMESTAMP()
		 WHERE user_id = ? AND facility_id = ? AND state = ?`,
		cms.FacilityStatePlaced, posX, posY, direction, userId, facilityId, cms.FacilityStateInventory,
	)
	return batch.End()
}

// KeepFacility changes a facility's state from placed back to inventory and
// clears its fields. assignedCrewNo is the crew currently assigned to this
// facility (derived view — the caller must have run RebuildDerivedAssignments
// first, or it cannot know which crew to clear); 0 = no crew, skip the clear.
//
// The crew-clear MUST share this batch with the facilities UPDATE (lock order
// facilities(11) → crews(12)). Two separate transactions would open a crash
// window leaving an Inventory facility whose former crew still points at it —
// and a kept facility can later be DELETEd via the item Dec pipeline, leaving
// crews.assigned_id dangling at a nonexistent facility_id.
func KeepFacility(userId cms.FUserId, facilityId cms.FFacilityId, assignedCrewNo cms.FCrewNo) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}
	batch.ModifySingle(
		`UPDATE facilities SET state = ?, pos_x = 0, pos_y = 0, producing_item_no = 0, updated_dt = CURRENT_TIMESTAMP()
		 WHERE user_id = ? AND facility_id = ? AND state = ?`,
		cms.FacilityStateInventory, userId, facilityId, cms.FacilityStatePlaced,
	)
	if assignedCrewNo != 0 {
		batch.ModifySingle(
			`UPDATE crews SET assigned_id = 0, ship_cabin_idx = 0, updated_dt = CURRENT_TIMESTAMP()
			 WHERE user_id = ? AND crew_no = ?`,
			userId, assignedCrewNo,
		)
	}
	return batch.End()
}

// MoveFacility updates a facility's position and orientation in place.
func MoveFacility(userId cms.FUserId, facilityId cms.FFacilityId, posX, posY, direction int32) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}
	batch.ModifySingle(
		`UPDATE facilities SET pos_x = ?, pos_y = ?, direction = ?, updated_dt = CURRENT_TIMESTAMP()
		 WHERE user_id = ? AND facility_id = ?`,
		posX, posY, direction, userId, facilityId,
	)
	return batch.End()
}

// SaveFacilityBuy atomically deducts materialitems and inserts one new facility row.
// DB lock order: items (via saveInventoryBatch) then facilities — matches the defined order.
func SaveFacilityBuy(userId cms.FUserId, newFacility *genv.FFacilityItem, itemDiff *genv.FItemDiff) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	saveInventoryBatch(userId, itemDiff, batch)

	builder := dbe.NewInsUpdBuilder("facilities", []string{
		"user_id", "facility_id", "facility_no", "state",
		"producing_Item_no", "produced_count", "producing_start_dt",
		"pos_x", "pos_y", "direction", "opt", "updated_dt",
	})
	// Persist the facility's own opt (e.g. `{"level":1}` for a storage facility)
	// rather than a hardcoded "{}", otherwise the level is lost across a relog.
	builder.AddValues(userId, newFacility.Id, newFacility.No, newFacility.State,
		cms.FItemNo(0), int32(0), nil,
		int32(0), int32(0), int32(0), newFacility.Opt, timeop.UnixSecNow())
	builder.AddUpdate("updated_dt = VALUES(updated_dt)")

	query, vals := builder.Build()
	batch.ModifyN(1, query, vals...)

	return batch.End()
}

// SaveStorageLevelUp atomically consumes the upgrade material items and bumps a
// single storage facility's opt JSON to the next level, in one transaction.
//
// DB lock order: items (via saveInventoryBatch) FIRST, then facilities — matches
// the defined order accounts → … → items(8) → facilities(11). The facilities
// write is a ModifySingle opt UPDATE keyed on (user_id, facility_id), expecting
// exactly one matched row.
func SaveStorageLevelUp(userId cms.FUserId, facilityId cms.FFacilityId, newOpt string, itemDiff *genv.FItemDiff) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	// items first (lock order)
	saveInventoryBatch(userId, itemDiff, batch)

	// then facilities: update only this instance's opt blob.
	batch.ModifySingle(
		`UPDATE facilities SET opt = ?, updated_dt = CURRENT_TIMESTAMP()
		 WHERE user_id = ? AND facility_id = ?`,
		newOpt, userId, facilityId,
	)

	return batch.End()
}

// SaveFacilityOpt updates a single facility instance's opt JSON with no other
// side effects. Used by the storageLevel cheat, which sets a level directly with
// no material consumption. ModifySingle expects exactly one matched row.
func SaveFacilityOpt(userId cms.FUserId, facilityId cms.FFacilityId, newOpt string) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}
	batch.ModifySingle(
		`UPDATE facilities SET opt = ?, updated_dt = CURRENT_TIMESTAMP()
		 WHERE user_id = ? AND facility_id = ?`,
		newOpt, userId, facilityId,
	)
	return batch.End()
}

// saveFacilitiesBatch handles ItemType=Facility actions from an ItemDiff.
// Each stacked/unique entry becomes one row with a freshly generated facility_id.
// state=Inventory until the user places the facility on a tile.
//
// Mirrors saveVaultsBatch in structure but uses positive filter (IsFacilityType).
//
// RDB access order: this runs AFTER vaults and items in saveInventoryBatch
// because the table lock order is defined in go/CODE.md as accounts → users →
// vaults → items → facilities. DO NOT reorder these calls without updating CODE.md.
func saveFacilitiesBatch(userId cms.FUserId, itemDiff *genv.FItemDiff, batch dbe.IBatch) int {
	builder := dbe.NewInsUpdBuilder("facilities", []string{
		"user_id", "facility_id", "facility_no", "state",
		"producing_Item_no", "produced_count", "producing_start_dt",
		"pos_x", "pos_y", "direction", "opt", "updated_dt",
	})

	curTime := timeop.UnixSecNow()
	deleteCount := 0

	for _, action := range itemDiff.Actions {
		if action.Err() != nil {
			continue
		}
		row := action.Row()
		if !cms.IsFacilityType(row.ItemType) {
			continue
		}

		// A Facility-type FItemRow maps to one or more CMS facility definitions
		// via FacilityNo[]. Use the first entry; warn and skip if missing.
		if len(row.FacilityNo) == 0 {
			zapper.Warn("Facility item has no FacilityNo mapping",
				"UserId", int(userId), "ItemNo", row.No)
			continue
		}
		facilityNo := row.FacilityNo[0]

		switch action.Type() {
		case genv.ItemActionTypeIncStack:
			ia := action.(*genv.FItemActionIncStack)
			// Each unit becomes one facility row with its own id.
			for i := 0; i < ia.Amount; i++ {
				facilityId := wfacility.GenId()
				builder.AddValues(userId, facilityId, facilityNo,
					cms.FacilityStateInventory, cms.FItemNo(0), int32(0),
					nil, int32(0), int32(0), int32(0), "{}", curTime)
			}
		case genv.ItemActionTypeIncUnique:
			ia := action.(*genv.FItemActionIncUnique)
			for range ia.Entries {
				facilityId := wfacility.GenId()
				builder.AddValues(userId, facilityId, facilityNo,
					cms.FacilityStateInventory, cms.FItemNo(0), int32(0),
					nil, int32(0), int32(0), int32(0), "{}", curTime)
			}
		case genv.ItemActionTypeDecStack:
			ia := action.(*genv.FItemActionDecStack)
			batch.ModifySingle("DELETE FROM facilities WHERE user_id = ? AND facility_id = ?",
				userId, ia.Id)
			deleteCount++
		case genv.ItemActionTypeDecUnique:
			ia := action.(*genv.FItemActionDecUnique)
			for _, entry := range ia.Entries {
				batch.ModifySingle("DELETE FROM facilities WHERE user_id = ? AND facility_id = ?",
					userId, entry.Id)
				deleteCount++
			}
		default:
			zapper.Warn("Unsupported facility action type",
				"UserId", int(userId), "ItemNo", action.No(), "ActionType", action.Type())
		}
	}

	builder.AddUpdate("updated_dt = VALUES(updated_dt)")

	if builder.RowCount() > 0 {
		query, vals := builder.Build()
		batch.ModifyN(builder.RowCount(), query, vals...)
	}

	return deleteCount + builder.RowCount()
}
