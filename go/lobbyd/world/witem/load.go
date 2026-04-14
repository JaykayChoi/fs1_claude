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

	// FS1: dp_transformed_items 테이블 미사용. 필요 시 복원.
	// var itemNos []cms.FItemNo
	// itemNos, err = wdb.LoadDpTransformedItems(userId)
	// if err != nil {
	// 	return nil, err
	// }
	// for _, no := range itemNos {
	// 	inven.DpTransformedItems[no] = true
	// }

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

// FS1: LoadHuntRewards는 co.FItem 의존으로 주석 유지
/*
func LoadHuntRewards(userId cms.FUserId) (*genv.FHuntRewards, error) {
	// Load data from DB
	items, err := wdb.LoadHuntRewards(userId)
	if err != nil {
		return nil, err
	}

	huntRewards := genv.NewHuntRewards()
	huntRewards.Items = container.TransformSlice(items, func(v1 *wdb.FItem) co.FItem {
		return co.FItem{
			Id:     v1.Id,
			No:     v1.No,
			Amount: cms.FI64Id(v1.Amount),
			Lv:     int32(v1.Lv),
			Opt:    v1.Opt,
		}
	})

	return huntRewards, nil
}
*/

func loadStackItem(inven *genv.FInven, dbItem *wdb.FItem, row *cms.FItemRow) {
	item := &genv.FStackItem{
		Id:     dbItem.Id,
		Row:    row,
		Amount: dbItem.Amount,
		Lv:     dbItem.Lv,
	}

	inven.MapByItemId[item.Id] = item
	inven.MapByItemNo[item.Row.No] = item

	// FS1: 장비/스킬/동료 타입 미구현으로 보조 맵 할당 주석 유지
	/*
		if row.EquipNoRow != nil {
			inven.MapByEquipNo[row.EquipNo] = item
		} else if row.SkillItemNoRow != nil {
			inven.MapBySkillItemNo[row.SkillItemNo] = item
		} else if row.MateSkillNoRow != nil {
			inven.MapByMateSkillNo[row.MateSkillNo] = item
		} else if row.MateNoRow != nil {
			inven.MapByMateNo[row.MateNo] = genv.NewMate(item)
		} else if row.MonToFindNoRow != nil {
			inven.MapByMonToFindNo[row.MonToFindNo] = item
		}
	*/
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
