package item

/*
import (
	"errors"
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/witem"
	"fs1/lobbyd/world/wtrack"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

var gErrItemNotFound = errors.New("item not found")
var gErrMismatchedItemGrade = errors.New("mismatched item grade")

func handleEnchantEquip(c *gin.Context) {
	packet := &c2l.FEquipEnchant{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	idSize := len(packet.ItemIds)
	if idSize == 0 || idSize > len(cms.Equip) {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	s := validateEquipInProgress(c)
	if s == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidState)
		return
	}
	myInven := s.Store().Inven

	itemDiff := genv.NewItemDiff()
	trackDiff := genv.NewTrackDiff(s, cms.QuestDomainGlobal)
	enchantOkCnt := 0

	for _, id := range packet.ItemIds {
		stackItem, equipRow, err := isValidEquipItem(myInven, id)
		if err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
			return
		}
		if stackItem.Lv == 0 {
			rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, rtutil.GErrZeroLvItem)
			return
		}
		if stackItem.Lv >= int(equipRow.MaxLv) {
			rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, rtutil.GErrMaxLvItem)
			return
		}

		lv, cost, errCode :=
			witem.EnchantItem(equipRow.EquipEnchantPackNoRow, int(equipRow.MaxLv), stackItem.Lv, stackItem.Amount, packet.TillEnd)
		if errCode != serr.CodeNoError {
			rtutil.JsonSerr(c, errCode)
			return
		}

		witem.ConsumeStackItemToDiff(stackItem, cost, itemDiff)
		witem.LvStackItemToDiff(stackItem, lv, itemDiff)
		if err := witem.ValidateDiff(c, s, itemDiff); err != nil {
			rtutil.JsonSerrFull(c, err)
			return
		}

		wtrack.AccumulateToDiff(s, cms.TrackingTypeSpendItem, cost, int(stackItem.Row.No), 0, trackDiff)
		switch equipRow.EquipPackNoRow.Slot {
		case cms.EquipSlotTypeWeaponM:
			// TODO: 추후 quest type과 tracking type에 EquipWeaponM이 생기면 해당 타입으로 한번 더 호출한다.
			wtrack.AccumulateToDiff(s, cms.TrackingTypeEnchantEquipWeapon, 1, 0, 0, trackDiff)
		case cms.EquipSlotTypeWeaponP:
			// TODO: 추후 quest type과 tracking type에 EquipWeaponP가 생기면 해당 타입으로 한번 더 호출한다.
			wtrack.AccumulateToDiff(s, cms.TrackingTypeEnchantEquipWeapon, 1, 0, 0, trackDiff)
		case cms.EquipSlotTypeArmor:
			wtrack.AccumulateToDiff(s, cms.TrackingTypeEnchantEquipArmor, 1, 0, 0, trackDiff)
		}
		enchantOkCnt++
	}

	if err := wdb.SaveInventoryWithTrackDiff(s.UserId(), itemDiff, trackDiff); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	witem.ApplyToInventory(s, itemDiff)
	wtrack.ApplyTrackDiff(s, trackDiff)

	rtutil.Log(c, zapper.Int("EnchantOkCnt", enchantOkCnt))

	out := &l2c.FEquipEnchant{
		ItemStatus: witem.DiffToProtoStatus(s, itemDiff, myInven),
		TrackDiff:  genv.ToProtoTrackDiff(trackDiff),
	}

	c.JSON(http.StatusOK, out)
}

func handleEnchantEquipWithCommon(c *gin.Context) {
	packet := &c2l.FEquipEnchantWithCommon{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := validateEquipInProgress(c)
	if s == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidState)
		return
	}
	myInven := s.Store().Inven

	itemDiff := genv.NewItemDiff()
	trackDiff := genv.NewTrackDiff(s, cms.QuestDomainGlobal)

	id := packet.ItemId

	stackItem, equipRow, err := isValidEquipItem(myInven, id)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}
	if stackItem.Lv == 0 {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, rtutil.GErrZeroLvItem)
		return
	}
	if stackItem.Lv >= int(equipRow.MaxLv) {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, rtutil.GErrMaxLvItem)
		return
	}

	costItemNo := getItemNoEnchantWithCommon(equipRow)
	if costItemNo.IsInvalid() {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParamIgnored, gErrInvalidSlotType)
		return
	}

	costItem := witem.GetStackable(myInven, costItemNo)
	if costItem == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInsufficientItem, gErrItemNotFound)
		return
	}

	if costItem.Row.ItemGrade != stackItem.Row.ItemGrade {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParamIgnored, gErrMismatchedItemGrade)
		return
	}

	witem.ConsumeStackItemToDiff(costItem, 1, itemDiff)
	witem.IncItemGroupToDiff(s, &genv.FItem{
		Row:    stackItem.Row,
		Amount: 1,
	}, itemDiff)

	if err := witem.ValidateDiff(c, s, itemDiff); err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}

	wtrack.AccumulateToDiff(s, cms.TrackingTypeSpendItem, 1, int(costItem.Row.No), 0, trackDiff)

	if err := wdb.SaveInventoryWithTrackDiff(s.UserId(), itemDiff, trackDiff); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	witem.ApplyToInventory(s, itemDiff)
	wtrack.ApplyTrackDiff(s, trackDiff)

	out := &l2c.FEquipEnchantWithCommon{
		ItemStatus: witem.DiffToProtoStatus(s, itemDiff, myInven),
		TrackDiff:  genv.ToProtoTrackDiff(trackDiff),
	}

	c.JSON(http.StatusOK, out)
}

func getItemNoEnchantWithCommon(equipRow *cms.FEquipRow) cms.FItemNo {
	switch equipRow.EquipPackNoRow.Slot {
	case cms.EquipSlotTypeCostumeM:
		fallthrough
	case cms.EquipSlotTypeCostumeP:
		return cms.ItemNoEnchantCostume
	case cms.EquipSlotTypeDivineWeaponM:
		fallthrough
	case cms.EquipSlotTypeDivineWeaponP:
		return cms.ItemNoEnchantDivineWeapon
	default:
		return cms.ItemNoInvalid
	}
}
*/
