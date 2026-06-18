package witem

import (
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/wdb"
)

func LoadInventory(userId cms.FUserId) (*genv.FInven, error) {
	// Load data from DB
	items, err := wdb.LoadInventory(userId)

	if err != nil {
		return nil, err
	}

	zapper.Debug("LoadInventory", "UserId", int(userId), "DbCount", len(items))

	inven := LoadInventoryFromDbItems(userId, items)

	zapper.Debug("LoadInventory", "UserId", int(userId), "InvenCount", len(inven.MapByItemId))

	// FS1: dp_transformed_items 테이블 미사용.
	return inven, nil
}

// test also uses this function
func LoadInventoryFromDbItems(userId cms.FUserId, items wdb.FItemArr) *genv.FInven {
	inven := genv.NewInventory()

	for i := 0; i < len(items); {
		item := items[i]
		row := cms.Item[item.No]
		if row == nil {
			zapper.Warn("No cms item", "UserId", int(userId), "ItemNo", item.No)
			i = loadSkipMissingItems(items, i)
			continue
		}

		if cms.IsUniqueType(row.ItemType) {
			ug := loadUniqueItemGroup(inven, row)
			i = loadUniqueItemsOfGroup(inven, items, ug, i)
			if len(ug.Items) == 0 {
				delete(inven.MapByItemNo, ug.Row.No)
			}
			continue
		}

		loadStackItem(inven, item, row)
		i++
	}

	return inven
}

func loadStackItem(inven *genv.FInven, dbItem *wdb.FItem, row *cms.FItemRow) {
	item := &genv.FStackItem{
		Id:          dbItem.Id,
		Row:         row,
		Amount:      dbItem.Amount,
		Lv:          dbItem.Lv,
		AverageCost: dbItem.AverageCost,
	}

	inven.MapByItemId[item.Id] = item
	inven.MapByItemNo[item.Row.No] = item

	// FS1: 장비/스킬/동료 타입 보조 맵 할당 미구현.
}

func loadUniqueItemGroup(inven *genv.FInven, row *cms.FItemRow) *genv.FUniqueItemGroup {
	ug := &genv.FUniqueItemGroup{
		Row:   row,
		Items: make(map[cms.FItemId]*genv.FUniqueItem),
	}

	inven.MapByItemNo[row.No] = ug
	return ug
}

func loadUniqueItem(inven *genv.FInven, dbItem *wdb.FItem, ug *genv.FUniqueItemGroup) {
	obj, err := UnmarshalUniqueItemOpt(dbItem.Opt, ug.Row)
	if err != nil {
		zapper.Warn("Failed to unmarshal unique item opt", "ItemId", dbItem.Id, "ItemNo", dbItem.No,
			"Opt", dbItem.Opt, "ItemType", ug.Row.ItemType.String(), "Error", err)
		return
	}

	item := &genv.FUniqueItem{
		Id:     dbItem.Id,
		Lv:     dbItem.Lv,
		Opt:    dbItem.Opt,
		OptObj: obj,
		Group:  ug,
	}

	ug.Items[item.Id] = item
	inven.MapByItemId[item.Id] = item
}

func loadSkipMissingItems(items wdb.FItemArr, startIndex int) int {
	item := items[startIndex]

	for i := startIndex + 1; i < len(items); i++ {
		if items[i].No != item.No {
			return i
		}
	}

	return len(items)
}

func loadUniqueItemsOfGroup(inven *genv.FInven, items wdb.FItemArr, ug *genv.FUniqueItemGroup,
	startIndex int) int {

	item := items[startIndex]
	loadUniqueItem(inven, item, ug)

	for i := startIndex + 1; i < len(items); i++ {
		if items[i].No != item.No {
			return i
		}
		loadUniqueItem(inven, items[i], ug)
	}

	return len(items)
}
