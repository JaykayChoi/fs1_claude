package mate

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world"
	"fs1/lobbyd/world/witem"
	"fs1/lobbyd/world/wtrack"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

type fEnchantGearYard struct {
	s         *session.FSession
	mate      *genv.FMate
	newLv     int32
	itemDiff  *genv.FItemDiff
	trackDiff *genv.FTrackDiff
}

func handleEnchantGear(c *gin.Context) {
	packet := &c2l.FMateEnchantGear{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	yard := validateEnchantGear(c, packet)
	if yard == nil {
		return
	}

	if err := wdb.EnchantMateGear(yard.s.UserId(), yard.mate, packet.SlotType, yard.newLv,
		yard.itemDiff); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	yard.mate.IsLoaded = true
	yard.mate.GearLvSlots[packet.SlotType] = yard.newLv

	witem.ApplyToInventory(yard.s, yard.itemDiff)
	wtrack.ApplyTrackDiff(yard.s, yard.trackDiff)

	world.SetHeroStatDirty(yard.s, genv.UserStatFlagMate)

	rtutil.Log(c, zapper.Int("NewLv", int(yard.newLv)))

	out := &l2c.FMateEnchantGear{
		MateNo:     packet.MateNo,
		SlotType:   packet.SlotType,
		Lv:         yard.newLv,
		ItemStatus: witem.DiffToProtoStatus(yard.s, yard.itemDiff, yard.s.Store().Inven),
		TrackDiff:  genv.ToProtoTrackDiff(yard.trackDiff),
	}

	c.JSON(http.StatusOK, out)
}

func handleResetGear(c *gin.Context) {
	packet := &c2l.FMateResetGear{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	yard := validateGear(c, packet.MateNo, packet.SlotType)
	if yard == nil {
		return
	}

	curLv := int(yard.mate.GearLvSlots[packet.SlotType])
	if curLv <= 1 {
		rtutil.JsonSerr(c, serr.CodeNoChange)
		return
	}

	itemDiff := genv.NewItemDiff()
	for i := 0; i < curLv-1; i++ {
		costRow := cms.MateGearLvArr[i]
		witem.IncItemGroupToDiff(yard.s, &genv.FItem{
			Row:    costRow.MaterialItemNoRow,
			Amount: int(costRow.MaterialItemAmount),
		}, itemDiff)
	}
	if err := witem.ValidateDiff(c, yard.s, itemDiff); err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}

	if err := wdb.EnchantMateGear(yard.s.UserId(), yard.mate, packet.SlotType, 1,
		itemDiff); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	yard.mate.IsLoaded = true
	yard.mate.GearLvSlots[packet.SlotType] = 1

	witem.ApplyToInventory(yard.s, itemDiff)

	world.SetHeroStatDirty(yard.s, genv.UserStatFlagMate)

	rtutil.Log(c, zapper.Int("NewLv", 1))

	out := &l2c.FMateResetGear{
		MateNo:     packet.MateNo,
		SlotType:   packet.SlotType,
		Lv:         1,
		ItemStatus: witem.DiffToProtoStatus(yard.s, itemDiff, yard.s.Store().Inven),
	}

	c.JSON(http.StatusOK, out)
}

func handleResetGearAll(c *gin.Context) {
	packet := &c2l.FMateResetGearAll{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := validateMateInProgress(c)
	if s == nil {
		return
	}

	myInven := s.Store().Inven
	itemDiff := genv.NewItemDiff()
	resetMateCount := 0

	for _, myMate := range myInven.MapByMateNo {
		hasReset := false

		for _, curLv := range myMate.GearLvSlots {
			if curLv <= 1 {
				continue
			}

			hasReset = true

			for i := 0; i < int(curLv)-1; i++ {
				costRow := cms.MateGearLvArr[i]
				witem.IncItemGroupToDiff(s, &genv.FItem{
					Row:    costRow.MaterialItemNoRow,
					Amount: int(costRow.MaterialItemAmount),
				}, itemDiff)
			}
		}

		if hasReset {
			resetMateCount++
		}
	}

	if resetMateCount == 0 {
		rtutil.JsonSerr(c, serr.CodeNoChange)
		return
	}

	if err := wdb.ResetMateGearAll(s.UserId(), itemDiff); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	for _, myMate := range myInven.MapByMateNo {
		for slot := range myMate.GearLvSlots {
			myMate.GearLvSlots[slot] = 1
		}
	}

	witem.ApplyToInventory(s, itemDiff)

	world.SetHeroStatDirty(s, genv.UserStatFlagMate)

	rtutil.Log(c, zapper.Int("ResetMateCount", resetMateCount))

	out := &l2c.FMateResetGear{
		ItemStatus: witem.DiffToProtoStatus(s, itemDiff, myInven),
	}

	c.JSON(http.StatusOK, out)
}

func validateEnchantGear(c *gin.Context, packet *c2l.FMateEnchantGear) *fEnchantGearYard {
	mYard := validateGear(c, packet.MateNo, packet.SlotType)
	if mYard == nil {
		return nil
	}

	if hasMateGearMaxLv(mYard.mate, packet.SlotType) {
		rtutil.JsonSerr(c, serr.CodeMaxLv)
		return nil
	}

	if packet.TillEnd {
		return validateEnchantGearTillEnd(c, mYard, packet.SlotType)
	} else {
		return validateEnchantGearOnce(c, mYard, packet.SlotType)
	}
}

func validateEnchantGearTillEnd(c *gin.Context,
	mYard *fMiscYard, slotType cms.EMateGearSlotType) *fEnchantGearYard {

	myInven := mYard.s.Store().Inven
	costItems := make(map[cms.FItemNo]*gconf.FItem)
	oldLv := mYard.mate.GearLvSlots[slotType]
	maxLv := int32(len(cms.MateGearLvArr) + 1)

	newLv := oldLv
	for ; newLv < maxLv; newLv++ {
		costRow := cms.MateGearLvArr[newLv-1]
		curAmount := witem.CountByNo(myInven, costRow.MaterialItemNo)
		costAmount := 0
		if item := costItems[costRow.MaterialItemNo]; item != nil {
			costAmount = item.Amount
		}

		costAmount += int(costRow.MaterialItemAmount)
		if curAmount < costAmount {
			break
		}

		witem.AddAmountToConfMap(costRow.MaterialItemNoRow, int(costRow.MaterialItemAmount), costItems)
	}

	if newLv == oldLv {
		rtutil.JsonSerr(c, serr.CodeInsufficientItem)
		return nil
	}

	itemDiff := genv.NewItemDiff()
	trackDiff := genv.NewTrackDiff(mYard.s, cms.QuestDomainGlobal)

	for _, v := range costItems {
		costItem := witem.GetStackable(myInven, v.Row.No)
		if costItem == nil {
			rtutil.JsonSerrWithError(c, serr.CodeInsufficientItem, gErrNoItem)
			return nil
		}

		witem.ConsumeStackItemToDiff(costItem, v.Amount, itemDiff)
		wtrack.AccumulateToDiff(mYard.s, cms.TrackingTypeSpendItem, v.Amount, int(costItem.Row.No), 0,
			trackDiff)
	}

	if err := witem.ValidateDiff(c, mYard.s, itemDiff); err != nil {
		rtutil.JsonSerrFull(c, err)
		return nil
	}

	return &fEnchantGearYard{
		s:         mYard.s,
		mate:      mYard.mate,
		newLv:     newLv,
		itemDiff:  itemDiff,
		trackDiff: trackDiff,
	}
}

func validateEnchantGearOnce(c *gin.Context,
	mYard *fMiscYard, slotType cms.EMateGearSlotType) *fEnchantGearYard {

	itemDiff := genv.NewItemDiff()

	oldLv := mYard.mate.GearLvSlots[slotType]
	costRow := cms.MateGearLvArr[oldLv-1]
	costItem := witem.GetStackable(mYard.s.Store().Inven, costRow.MaterialItemNo)
	if costItem == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInsufficientItem, gErrNoItem)
		return nil
	}

	costAmount := int(costRow.MaterialItemAmount)
	witem.ConsumeStackItemToDiff(costItem, costAmount, itemDiff)

	if err := witem.ValidateDiff(c, mYard.s, itemDiff); err != nil {
		rtutil.JsonSerrFull(c, err)
		return nil
	}

	trackDiff := genv.NewTrackDiff(mYard.s, cms.QuestDomainGlobal)
	wtrack.AccumulateToDiff(mYard.s, cms.TrackingTypeSpendItem, costAmount, int(costItem.Row.No), 0,
		trackDiff)

	return &fEnchantGearYard{
		s:         mYard.s,
		mate:      mYard.mate,
		newLv:     oldLv + 1,
		itemDiff:  itemDiff,
		trackDiff: trackDiff,
	}
}

func validateGear(c *gin.Context, mateNo cms.FMateNo, slotType cms.EMateGearSlotType) *fMiscYard {
	s := validateMateInProgress(c)
	if s == nil {
		return nil
	}

	myInven := s.Store().Inven
	myMate := myInven.MapByMateNo[mateNo]
	if myMate == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidState, rtutil.GErrNoMate)
		return nil
	}

	if !cms.IsValidMateGearSlotType(int32(slotType)) {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, gErrInvalidGearSlotType)
		return nil
	}

	mateRow := myMate.Item.Row.MateNoRow
	if mateRow.MateGearNo.IsInvalid() {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, gErrNoGearForMate)
		return nil
	}

	return &fMiscYard{
		s:    s,
		mate: myMate,
	}
}

func hasMateGearMaxLv(mate *genv.FMate, slotType cms.EMateGearSlotType) bool {
	maxLv := int32(len(cms.MateGearLvArr) + 1)
	return mate.GearLvSlots[slotType] >= maxLv
}
*/
