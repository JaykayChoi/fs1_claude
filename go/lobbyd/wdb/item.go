package wdb

import (
	"database/sql"
	"encoding/json"
	"errors"
	"fmt"
	"fs1/cms"
	"fs1/common/dbe"
	"fs1/common/timeop"
	"fs1/common/zapper"
	"fs1/lobbyd/genv"
)

type FItem struct {
	Id          cms.FItemId
	No          cms.FItemNo
	Amount      int
	Lv          int
	Opt         string
	AverageCost int32 // items.average_cost; 0 for vaults (no such column there)
}

type FItemArr []*FItem

// sql.ErrNoRows is filtered here
func LoadInventory(userId cms.FUserId) (FItemArr, error) {
	items, err := loadItems(userId)
	if err != nil {
		if errors.Is(err, sql.ErrNoRows) {
			items = make(FItemArr, 0)
		} else {
			return nil, err
		}
	}

	vaults, err := loadVaults(userId)
	if err != nil {
		if errors.Is(err, sql.ErrNoRows) {
			vaults = make(FItemArr, 0)
		} else {
			return nil, err
		}
	}

	items = append(items, vaults...)

	return items, nil
}

func LoadDpTransformedItems(userId cms.FUserId) ([]cms.FItemNo, error) {
	const query string = `SELECT items FROM dp_transformed_items WHERE user_id = ?`

	itemNos := make([]cms.FItemNo, 0)
	var itemsJson string

	err := gDbe.QueryRow(query, userId).Scan(&itemsJson)
	if err != nil {
		if errors.Is(err, sql.ErrNoRows) {
			return itemNos, nil
		}
		return nil, err
	}

	err = json.Unmarshal([]byte(itemsJson), &itemNos)
	if err != nil {
		return nil, fmt.Errorf("failed to unmarshal dp_transformed_items: %w", err)
	}

	return itemNos, nil
}

func SaveDpTransformedItems(userId cms.FUserId, itemNos []cms.FItemNo) error {
	const query string = `
	INSERT INTO
		dp_transformed_items (user_id, items)
	VALUES
	  (?, ?)
	ON DUPLICATE KEY UPDATE
	  items = VALUES(items),
		updated_dt = CURRENT_TIMESTAMP()
	`

	itemsJson, err := json.Marshal(itemNos)
	if err != nil {
		return fmt.Errorf("failed to marshal dp_transformed_items: %w", err)
	}

	return gDbe.ModifyN(1, query, userId, itemsJson)
}

func LoadHuntRewards(userId cms.FUserId) (FItemArr, error) {
	return loadAnyItems(userId, "hunt_rewards")
}

func deleteHuntRewardsBatch(userId cms.FUserId, batch dbe.IBatch) {
	const query string = `DELETE FROM hunt_rewards WHERE user_id = ?`
	batch.Modify(query, userId)
}

// SaveInventory persists an item diff, optionally riding a GetItem track accumulation
// (trackDiff) in the SAME transaction. trackDiff is nil-safe: non-acquisition callers
// (default grants, unique-item cheats, item decrements) pass nil and the behaviour is
// unchanged. The empty-batch short-circuits below must NOT fire when trackDiff carries a
// main_quests write — otherwise the accumulation would be silently dropped — so the
// guards check trackDiff too. DB lock order: items (via saveInventoryBatch) → main_quests.
// userLevel is the nil-safe Part-D users.level write (from witem.UserLevelDeltaFromDiff):
// nil for every non-Exp-grant caller, keeping them byte-identical. When present it is
// appended FIRST (users rank 5, before items(8)) so an Exp grant that crosses a level
// threshold updates users.level in the SAME transaction.
func SaveInventory(userId cms.FUserId, diff *genv.FItemDiff, trackDiff *genv.FTrackDiff, userLevel *int32) error {
	trackHasWrite := trackDiff != nil && trackDiff.MainQuest != nil && trackDiff.MainQuest.Row != nil
	levelHasWrite := userLevel != nil

	// Nothing to write on any side → no tx.
	if diff.OkCount == 0 && !trackHasWrite && !levelHasWrite {
		return nil
	}

	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	// users(5) first (lock order) — Part-D level shadow. Nil-safe no-op otherwise.
	appendUserLevelUpdate(batch, userId, userLevel)

	// If the item diff produced no actual row and there is no track/level write either,
	// the batch is empty — skip End() (it warns on an empty batch). A level or track
	// write keeps the batch non-empty so we always reach End().
	if itemCnt := saveInventoryBatch(userId, diff, batch); itemCnt < 1 && !trackHasWrite && !levelHasWrite {
		return nil
	}

	// main_quests last (lock order). Nil-safe no-op for non-acquisition callers.
	saveTrackDiffBatch(userId, trackDiff, batch)

	return batch.End()
}

func SaveHuntRewardsBatch(userId cms.FUserId, itemDiff *genv.FItemDiff, batch dbe.IBatch) int {
	builder := dbe.NewInsUpdBuilder("hunt_rewards", []string{
		"user_id", "item_id", "item_no", "amount"})

	for _, action := range itemDiff.Actions {
		if action.Err() != nil {
			continue
		}

		switch action.Type() {
		case genv.ItemActionTypeIncStack:
			ia := action.(*genv.FItemActionIncStack)
			builder.AddValues(userId, ia.Id, ia.No(), ia.Amount)
		case genv.ItemActionTypeIncUnique:
			ia := action.(*genv.FItemActionIncUnique)
			for _, entry := range ia.Entries {
				builder.AddValues(userId, entry.Id, ia.No(), 1)
			}
		}
	}

	builder.AddUpdate("amount = amount + VALUES(amount)")

	if builder.RowCount() > 0 {
		query, vals := builder.Build()
		batch.ModifyN(builder.RowCount(), query, vals...)
	}

	return builder.RowCount()
}

// loadItems reads the real inventory, including the items-only average_cost column
// (보관 원가). hunt_rewards has no such column, so it keeps the generic loadAnyItems path.
func loadItems(userId cms.FUserId) (FItemArr, error) {
	ret := make(FItemArr, 0)

	const query string = `
	SELECT item_id, item_no, amount, lv, opt, average_cost FROM items WHERE user_id = ? ORDER BY item_no
	`

	rows, err := gDbe.Query(query, userId)
	if err != nil {
		return nil, err
	}
	defer rows.Close()

	for rows.Next() {
		item := &FItem{}
		err = rows.Scan(&item.Id, &item.No, &item.Amount, &item.Lv, &item.Opt, &item.AverageCost)
		if err != nil {
			return nil, err
		}
		ret = append(ret, item)
	}

	return ret, rows.Err()
}

func loadAnyItems(userId cms.FUserId, table string) (FItemArr, error) {
	ret := make(FItemArr, 0)

	query := fmt.Sprintf(`
	SELECT item_id, item_no, amount, lv, opt FROM %s WHERE user_id = ? ORDER BY item_no
	`, table)

	rows, err := gDbe.Query(query, userId)
	if err != nil {
		return nil, err
	}
	defer rows.Close()

	for rows.Next() {
		item := &FItem{}
		err = rows.Scan(&item.Id, &item.No, &item.Amount, &item.Lv, &item.Opt)
		if err != nil {
			return nil, err
		}
		ret = append(ret, item)
	}

	return ret, rows.Err()
}

func loadVaults(userId cms.FUserId) (FItemArr, error) {
	ret := make(FItemArr, 0)

	const query string = `
	SELECT item_id, item_no, amount FROM vaults WHERE user_id = ? ORDER BY item_no
	`

	rows, err := gDbe.Query(query, userId)
	if err != nil {
		return nil, err
	}
	defer rows.Close()

	for rows.Next() {
		vault := &FItem{}
		err = rows.Scan(&vault.Id, &vault.No, &vault.Amount)
		if err != nil {
			return nil, err
		}
		ret = append(ret, vault)
	}

	return ret, rows.Err()
}

func saveInventoryBatch(userId cms.FUserId, itemDiff *genv.FItemDiff, batch dbe.IBatch) int {
	if genv.IsEmptyItemDiff(itemDiff) {
		return 0
	}

	if itemDiff.State != genv.ItemDiffStateCreated {
		genv.LogInvalidItemDiffState(itemDiff, userId)
		return 0
	}

	itemDiff.State = genv.ItemDiffStateSaved

	itemCnt := saveVaultsBatch(userId, itemDiff, batch)
	itemCnt += saveItemsBatch(userId, itemDiff, batch)
	itemCnt += saveFacilitiesBatch(userId, itemDiff, batch)
	itemCnt += saveCrewsBatch(userId, itemDiff, batch)
	return itemCnt
}

func saveItemsBatch(userId cms.FUserId, itemDiff *genv.FItemDiff, batch dbe.IBatch) int {
	builder := dbe.NewInsUpdBuilder("items", []string{
		"user_id", "item_id", "item_no", "amount", "lv", "opt", "updated_dt"})

	curTime := timeop.UnixSecNow()
	deleteCount := 0
	updateCount := 0

	// average_cost is an ABSOLUTE value and MUST NOT ride the delta-accumulating
	// IncStack builder below (amount = amount + VALUES(amount)). Collect one absolute
	// write per IncStack action here and flush them AFTER the INSERT...ON DUPLICATE KEY
	// builder runs, so a brand-new item's row already exists when its UPDATE matches it
	// (mirrors the DecStack ModifySingle precedent). prepareItemActionIncSingle coalesces
	// same-itemNo grants into one action, so there is exactly one write per item_id.
	type fAvgCostWrite struct {
		id   cms.FItemId
		cost int32
	}
	var avgCostWrites []fAvgCostWrite

	for _, action := range itemDiff.Actions {
		if action.Err() != nil {
			continue
		}
		if cms.IsVaultType(action.Row().ItemType) {
			continue
		}
		// Facility-type items are persisted to the dedicated facilities table
		// via saveFacilitiesBatch; skip them here to avoid double-write.
		if cms.IsFacilityType(action.Row().ItemType) {
			continue
		}
		// Crew-type items are persisted to the dedicated crews table
		// via saveCrewsBatch; skip them here to avoid double-write.
		if cms.IsCrewType(action.Row().ItemType) {
			continue
		}

		switch action.Type() {
		case genv.ItemActionTypeIncStack:
			ia := action.(*genv.FItemActionIncStack)
			builder.AddValues(userId, ia.Id, ia.No(), ia.Amount, ia.Lv, "{}", curTime)
			avgCostWrites = append(avgCostWrites, fAvgCostWrite{ia.Id, ia.BlendedAverageCost})
		case genv.ItemActionTypeDecStack:
			ia := action.(*genv.FItemActionDecStack)
			batch.ModifySingle("UPDATE items SET amount = amount - ?, updated_dt = ? WHERE user_id = ? AND item_id = ?",
				ia.Amount, curTime, userId, ia.Id)
			updateCount++
		case genv.ItemActionTypeIncUnique:
			ia := action.(*genv.FItemActionIncUnique)
			for _, entry := range ia.Entries {
				builder.AddValues(userId, entry.Id, ia.No(), 1, entry.Lv, entry.OptStr, curTime)
			}
		case genv.ItemActionTypeDecUnique:
			ia := action.(*genv.FItemActionDecUnique)
			for _, entry := range ia.Entries {
				batch.ModifySingle("DELETE FROM items WHERE user_id = ? AND item_id = ?", userId, entry.Id)
				deleteCount++
			}
		case genv.ItemActionTypeLvStack:
			ia := action.(*genv.FItemActionLvStack)
			builder.AddValues(userId, ia.Id, ia.No(), 0, ia.Lv, "{}", curTime)
		case genv.ItemActionTypeLvUnique:
			ia := action.(*genv.FItemActionLvUnique)
			batch.ModifySingle("UPDATE items SET lv = ?, updated_dt = ? WHERE user_id = ? AND item_id = ?",
				ia.Lv, curTime, userId, ia.Id)
			updateCount++
		case genv.ItemActionTypeOptUnique:
			ia := action.(*genv.FItemActionOptUnique)
			batch.ModifySingle("UPDATE items SET opt = ?, updated_dt = ? WHERE user_id = ? AND item_id = ?",
				ia.OptStr, curTime, userId, ia.Id)
			updateCount++
		}
	}

	builder.AddUpdate("updated_dt = VALUES(updated_dt)")
	builder.AddUpdate("amount = amount + VALUES(amount)")
	builder.AddUpdate("lv = VALUES(lv)")
	builder.AddUpdate("opt = VALUES(opt)")

	if builder.RowCount() > 0 {
		query, vals := builder.Build()
		batch.ModifyN(builder.RowCount(), query, vals...)
	}

	// Flush the absolute average_cost writes AFTER the INSERT...ON DUPLICATE KEY above,
	// so the row exists (new items are inserted by the builder; merges already existed).
	for _, w := range avgCostWrites {
		batch.ModifySingle("UPDATE items SET average_cost = ?, updated_dt = ? WHERE user_id = ? AND item_id = ?",
			w.cost, curTime, userId, w.id)
		updateCount++
	}

	return deleteCount + updateCount + builder.RowCount()
}

func saveVaultsBatch(userId cms.FUserId, diff *genv.FItemDiff, batch dbe.IBatch) int {
	builder := dbe.NewInsUpdBuilder("vaults", []string{
		"user_id", "item_id", "item_no", "amount", "updated_dt"})

	curTime := timeop.UnixSecNow()

	for _, action := range diff.Actions {
		if action.Err() != nil {
			continue
		}
		if !cms.IsVaultType(action.Row().ItemType) {
			continue
		}
		if cms.IsUniqueType(action.Row().ItemType) {
			zapper.Error("No stackable vault", "UserId", int(userId), "ItemNo", action.No())
			continue
		}

		switch action.Type() {
		case genv.ItemActionTypeIncStack:
			ia := action.(*genv.FItemActionIncStack)
			builder.AddValues(userId, ia.Id, ia.No(), ia.Amount, curTime)
		case genv.ItemActionTypeDecStack:
			ia := action.(*genv.FItemActionDecStack)
			builder.AddValues(userId, ia.Id, ia.No(), -ia.Amount, curTime)
		}
	}

	builder.AddUpdate("updated_dt = VALUES(updated_dt)")
	builder.AddUpdate("amount = amount + VALUES(amount)")

	if builder.RowCount() > 0 {
		query, vals := builder.Build()
		batch.ModifyN(builder.RowCount(), query, vals...)
	}

	return builder.RowCount()
}
