package witem

import (
	"fs1/cms"
	"fs1/lobbyd/genv"
	"fs1/proto/co"
)

func HandleDropToDiff(s genv.ISession, drop *co.FMonDropInfo, diff *genv.FItemDiff) {
	for _, src := range drop.Items {
		row := cms.Item[src.No]
		if row == nil {
			continue
		}
		var opt any
		if cms.IsUniqueType(row.ItemType) {
			opt = TryNewSimpleUniqueItemOpt(row)
			if opt == nil {
				continue
			}
		}
		IncItemGroupToDiff(s, &genv.FItem{
			Row:    row,
			Amount: int(src.Amount),
			Lv:     int(src.Lv),
			Opt:    opt,
		}, diff)
	}
}

/*
func FinalizeDropToDiff(s genv.ISession, diff *genv.FItemDiff) {
	for _, action := range diff.Actions {
		if finalizeItemActionInc(s, action, diff) {
			diff.OkCount++
		}
	}
}
*/
// stack item:
// src.Opt is ignored for stack item
// src.Lv is ignored for random item
// src.Lv is used if it is not 0 and creating new item
// when creating new item, if src.Lv is 0, then StartLv in cms.FItemRow is used
//
// unique item:
// src.Lv, src.Opt is used for unique item
func IncItemGroupToDiff(s genv.ISession, src *genv.FItem, diff *genv.FItemDiff) {
	incActions := prepareItemActionInc(s, src, diff)
	if len(incActions) == 0 {
		return
	}

	for _, incAction := range incActions {
		if incAction.action == nil {
			continue
		}
		if incAction.action.Err() != nil {
			continue
		}
		if finalizeItemActionInc(s, incAction.action, diff) {
			if incAction.isCreated {
				diff.OkCount++
			}
		}
	}

	// 아래 코드는 claude 가 임의로 작성해준건데 필요없으면 제거.
	// FS1: simplified IncItemGroupToDiff without RandomItem/CollectionConversion support
	// incAction := prepareItemActionIncSingle(src, diff)
	// if incAction.action == nil {
	// 	return
	// }
	// if incAction.action.Err() != nil {
	// 	return
	// }
	// if finalizeItemActionInc(s, incAction.action, diff) {
	// 	if incAction.isCreated {
	// 		diff.OkCount++
	// 	}
	// }
}

/*
func Drop(stageStateType cms.EStageStateType, contentTypeNo cms.FContentTypeNo, monRow *cms.FMonRow,
	myHero *genv.FHero, rng *random.FGen, dropCount int, difficulty int) *co.FMonDropInfo {

	ret := &co.FMonDropInfo{}

	switch stageStateType {
	case cms.StageStateTypeAdvExplored, cms.StageStateTypeAdvUncharted:
		ret.Items = dropByHeroAdv(stageStateType, contentTypeNo, monRow, myHero, rng, difficulty)
	case cms.StageStateTypeBoss:
		for i := 0; i < dropCount; i++ {
			temp := dropByHeroAdv(stageStateType, contentTypeNo, monRow, myHero, rng, difficulty)
			ret.Items = append(ret.Items, temp...)
		}
	case cms.StageStateTypeDungeon:
		ret.Items = dropByDungeon(stageStateType, contentTypeNo, monRow, myHero, rng)
	default:
		for i := 0; i < dropCount; i++ {
			temp := dropByHunt(stageStateType, contentTypeNo, monRow, myHero, rng)
			ret.Items = append(ret.Items, temp...)
		}
	}
	return ret
}

func DropItem(dropRatio int32, dropItemRows []*cms.FDropItemRow, weights []int32,
	rng *random.FGen) co.FItem {

	if len(weights) == 0 || !rng.Roll10K(dropRatio) {
		return co.FItem{}
	}

	dice := rng.Index(weights)
	dropItemRow := dropItemRows[dice]
	countMin := dropItemRow.AmountMin
	countMax := dropItemRow.AmountMax

	itemRow := dropItemRow.ItemNoRow
	count := rng.RangeInc(int(countMin), int(countMax))

	return co.FItem{
		No:     itemRow.No,
		Amount: cms.FI64Id(count),
	}
}

func DropMateAdv(stageStateType cms.EStageStateType, difficulty int,
	monRow *cms.FMonRow, monRarity cms.EMonRarity, rng *random.FGen) map[cms.FItemNo]*gconf.FItem {

	ret := make(map[cms.FItemNo]*gconf.FItem)

	dropContentPackOfMateAdv(cms.MateAdvExploredContentDropPackRows, difficulty, monRarity, rng, ret)
	dropMonItemPackOfMateAdv(monRow.MateDropItemPackNoRow, difficulty, rng, ret)

	if stageStateType == cms.StageStateTypeAdvUncharted {
		dropContentPackOfMateAdv(cms.MateAdvUnchartedContentDropPackRows, difficulty, monRarity, rng,
			ret)
		dropMonItemPackOfMateAdv(monRow.MateFirstDropPackNoRow, difficulty, rng, ret)
	}

	return ret
}

func DropMaseki(dropPackRow *cms.FMasekiDropPackRow, myAlchemy *genv.FMasekiAlchemy,
	rng *random.FGen) (co.FItem, *cms.FMasekiDropRow) {

	dropPackIndex := dropPackRow.Index
	ratioPackIndex := dropPackRow.MasekiRatioPackNoRow.Index
	alchemyGrade := num.Min(myAlchemy.Grade, int(cms.MaxMasekiAlchemyGrade))

	alchemyWeightsAll := cms.MasekiRatioPackWeights[ratioPackIndex]
	alchemyWeights := alchemyWeightsAll[alchemyGrade-1]
	dice := rng.IndexWithTotal(1_000_000, alchemyWeights)
	ratioIndex := cms.MasekiRatioPackIndices[ratioPackIndex][alchemyGrade-1][dice]
	ratioRow := dropPackRow.MasekiRatioPackNoRow.MasekiRatioNoRows[ratioIndex]

	dropWeights := cms.MasekiDropPackWeights[dropPackIndex][ratioRow.DropGrade-1]
	dice = rng.Index10K(dropWeights)
	dropIndex := cms.MasekiDropPackIndices[dropPackIndex][ratioRow.DropGrade-1][dice]
	dropRow := dropPackRow.MasekiDropNoRows[dropIndex]

	amount := rng.RangeInc(int(dropRow.AmountMin), int(dropRow.AmountMax))

	return co.FItem{
		No:     dropRow.ItemNo,
		Amount: cms.FI64Id(amount),
	}, dropRow
}

func CampingDropItem(dropRatio int32, dropItemRows []*cms.FCampingDropItemRow, weights []int32,
	rng *random.FGen) *gconf.FItem {
	if len(weights) == 0 {
		return nil
	}

	if !rng.Roll10K(dropRatio) {
		return nil
	}

	dice := rng.Index(weights)

	selectedDropItemInfo := dropItemRows[dice]
	countMin := selectedDropItemInfo.AmountMin
	countMax := selectedDropItemInfo.AmountMax

	item := selectedDropItemInfo.ItemNoRow
	count := rng.RangeInc(int(countMin), int(countMax))

	return &gconf.FItem{
		Row:    item,
		Amount: count,
	}
}

func dropByHeroAdv(stageStateType cms.EStageStateType, contentTypeNo cms.FContentTypeNo,
	monRow *cms.FMonRow, myHero *genv.FHero, rng *random.FGen, difficulty int) []co.FItem {

	ret := make([]co.FItem, 0)

	if stageStateType == cms.StageStateTypeAdvUncharted {
		if monRow.FirstDropPackNoRow != nil {
			ratio := monRow.FirstDropPackNoRow.RatioFirst
			drop := dropItemPackOfHeroAdv(ratio, monRow.FirstDropPackNoRow, difficulty, rng)
			if !drop.No.IsInvalid() {
				ret = append(ret, drop)
			}
		}
	}

	if stageStateType == cms.StageStateTypeBoss && monRow.MasekiDropPackNoRow != nil {
		drop, _ := DropMaseki(monRow.MasekiDropPackNoRow, myHero.MasekiAlchemy, rng)
		ret = append(ret, drop)
	}

	// Item drop for monster drop type
	for _, row := range cms.ContentDropPackArr {
		if row.ContentTypeNo == contentTypeNo && row.MonDropType == monRow.MonDropType {
			if row.DropItemPackNoRow != nil {
				var ratio int32
				switch stageStateType {
				case cms.StageStateTypeBoss:
					ratio = row.DropItemPackNoRow.RatioBoss
				case cms.StageStateTypeAdvUncharted:
					ratio = row.DropItemPackNoRow.RatioFirst
				default:
					ratio = row.DropItemPackNoRow.Ratio
				}

				drop := dropItemPackOfHeroAdv(ratio, row.DropItemPackNoRow, difficulty, rng)
				if !drop.No.IsInvalid() {
					ret = append(ret, drop)
				}
			}
			break
		}
	}

	// Item drop for everyone
	if monRow.DropItemPackNoRow != nil {
		var ratio int32
		switch stageStateType {
		case cms.StageStateTypeBoss:
			ratio = monRow.DropItemPackNoRow.RatioBoss
		case cms.StageStateTypeAdvUncharted:
			ratio = monRow.DropItemPackNoRow.RatioFirst
		default:
			ratio = monRow.DropItemPackNoRow.Ratio
		}

		drop := dropItemPackOfHeroAdv(ratio, monRow.DropItemPackNoRow, difficulty, rng)
		if !drop.No.IsInvalid() {
			ret = append(ret, drop)
		}
	}

	// Drop gold
	if vault, err := dropGold(stageStateType, monRow.MonGoldRow, myHero); err == nil {
		ret = append(ret, *vault)
	}

	return ret
}

func dropByHunt(stageStateType cms.EStageStateType, contentTypeNo cms.FContentTypeNo,
	monRow *cms.FMonRow, myHero *genv.FHero, rng *random.FGen) []co.FItem {
	var ret = make([]co.FItem, 0)

	// Item drop for monster drop type
	for _, row := range cms.ContentDropPackArr {
		if row.ContentTypeNo == contentTypeNo && row.MonDropType == monRow.MonDropType {
			if row.DropItemPackNoRow != nil {
				ratio := row.DropItemPackNoRow.RatioHunt
				rows := row.DropItemPackNoRow.DropItemNoRows
				weights := row.DropItemPackNoRow.DropWeights

				drop := DropItem(ratio, rows, weights, rng)
				if !drop.No.IsInvalid() {
					ret = append(ret, drop)
				}
			}
			break
		}
	}

	// Item drop for everyone
	if monRow.DropItemPackNoRow != nil {
		ratio := monRow.DropItemPackNoRow.RatioHunt
		rows := monRow.DropItemPackNoRow.DropItemNoRows
		weights := monRow.DropItemPackNoRow.DropWeights

		drop := DropItem(ratio, rows, weights, rng)
		if !drop.No.IsInvalid() {
			ret = append(ret, drop)
		}
	}

	// Drop gold
	if vault, err := dropGold(stageStateType, monRow.MonGoldRow, myHero); err == nil {
		ret = append(ret, *vault)
	}

	return ret
}

func dropByDungeon(stageStateType cms.EStageStateType, contentTypeNo cms.FContentTypeNo,
	monRow *cms.FMonRow, myHero *genv.FHero, rng *random.FGen) []co.FItem {
	var ret = make([]co.FItem, 0)

	// Item drop for monster drop type
	for _, row := range cms.ContentDropPackArr {
		if row.ContentTypeNo == contentTypeNo && row.MonDropType == monRow.MonDropType {
			if row.DropItemPackNoRow != nil {
				ratio := row.DropItemPackNoRow.RatioHunt
				rows := row.DropItemPackNoRow.DropItemNoRows
				weights := row.DropItemPackNoRow.DropWeights

				drop := DropItem(ratio, rows, weights, rng)
				if !drop.No.IsInvalid() {
					ret = append(ret, drop)
				}
			}
			break
		}
	}

	// Item drop for everyone
	if monRow.DropItemPackNoRow != nil {
		ratio := monRow.DropItemPackNoRow.RatioHunt
		rows := monRow.DropItemPackNoRow.DropItemNoRows
		weights := monRow.DropItemPackNoRow.DropWeights

		drop := DropItem(ratio, rows, weights, rng)
		if !drop.No.IsInvalid() {
			ret = append(ret, drop)
		}
	}

	// Drop gold
	if vault, err := dropGold(stageStateType, monRow.MonGoldRow, myHero); err == nil {
		ret = append(ret, *vault)
	}

	return ret
}

func dropGold(stageStateType cms.EStageStateType, monGoldRow *cms.FMonGoldRow,
	myHero *genv.FHero) (*co.FItem, error) {

	if monGoldRow == nil || monGoldRow.ItemNoRow == nil {
		return nil, fmt.Errorf("no monster gold drop data")
	}
	if monGoldRow.ItemNoRow.ItemType != cms.ItemTypeMoney {
		return nil, fmt.Errorf("non money type item %d: %d",
			monGoldRow.ItemNoRow.No, monGoldRow.ItemNoRow.ItemType)
	}

	var amount int32
	if stageStateType == cms.StageStateTypeAdvUncharted || stageStateType == cms.StageStateTypeDungeon {
		amount = int32(monGoldRow.MonGetGold)
	} else {
		amount = monGoldRow.DefaultMonGetGold
	}
	if myHero != nil {
		amount += amount * myHero.GetGoldRatio() / 10000
	}

	return &co.FItem{
		No:     monGoldRow.ItemNo,
		Amount: cms.FI64Id(amount),
	}, nil
}

func dropContentPackOfMateAdv(packRows []*cms.FContentDropPackRow, difficulty int,
	monRarity cms.EMonRarity, rng *random.FGen, dropItems map[cms.FItemNo]*gconf.FItem) {

	for _, row := range packRows {
		if row.MonRarity != monRarity {
			continue
		}

		item := dropItemPackOfMateAdv(row.DropItemPackNoRow, difficulty, rng)
		if item != nil {
			AddToConfMap(item, dropItems)
		}
	}
}

func dropMonItemPackOfMateAdv(dropItemPackRow *cms.FDropItemPackRow, difficulty int,
	rng *random.FGen, dropItem map[cms.FItemNo]*gconf.FItem) {

	if dropItemPackRow == nil {
		return
	}

	if dropItemPackRow.RatioMate == 0 {
		return
	}

	item := dropItemPackOfMateAdv(dropItemPackRow, difficulty, rng)
	if item != nil {
		AddToConfMap(item, dropItem)
	}
}

func dropItemPackOfMateAdv(dropItemPackRow *cms.FDropItemPackRow, difficulty int,
	rng *random.FGen) *gconf.FItem {

	groupRow := cms.FindMateDropGroup(dropItemPackRow, difficulty)
	if groupRow == nil {
		return nil
	}

	if !rng.Roll10K(dropItemPackRow.RatioMate) {
		return nil
	}

	dice := rng.Index(groupRow.Weights)
	dropItemRow := groupRow.MateDropItemNoRows[dice]
	countMin := dropItemRow.AmountMin
	countMax := dropItemRow.AmountMax

	itemRow := dropItemRow.ItemNoRow
	count := rng.RangeInc(int(countMin), int(countMax))

	return &gconf.FItem{
		Row:    itemRow,
		Amount: count,
	}
}

func dropItemPackOfHeroAdv(dropRatio int32, packRow *cms.FDropItemPackRow, difficulty int,
	rng *random.FGen) co.FItem {

	rows := packRow.DropItemNoRows
	weights := packRow.DropWeights

	diffcultyWeight, ok := cms.GetDropItemWeightByDifficulty(packRow, difficulty)
	if !ok {
		return DropItem(dropRatio, rows, weights, rng)
	}

	item := DropItem(dropRatio, rows, weights, rng)
	if item.No.IsInvalid() {
		return item
	}

	item.Amount = cms.FI64Id(math.Round(float64(item.Amount) * float64(diffcultyWeight)))
	if item.Amount < 1 {
		item.No = cms.ItemNoInvalid
	}

	return item
}
*/
