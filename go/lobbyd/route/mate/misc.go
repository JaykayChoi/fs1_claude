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

type fMiscYard struct {
	s    *session.FSession
	mate *genv.FMate
}

type fEnchantYard struct {
	s         *session.FSession
	mate      *genv.FMate
	itemDiff  *genv.FItemDiff
	trackDiff *genv.FTrackDiff
}

type fLvUpYard struct {
	s         *session.FSession
	newLv     int
	itemDiff  *genv.FItemDiff
	trackDiff *genv.FTrackDiff
}

func handleSetSpCoolSec(c *gin.Context) {
	packet := &c2l.FMateSetSpCoolSec{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	yard := validateSetSpCoolSec(c, packet)
	if yard == nil {
		return
	}

	if err := wdb.SetMateSpCoolSec(yard.s.UserId(), yard.mate, packet.SpCoolSec); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	yard.mate.IsLoaded = true
	yard.mate.SpCoolSec = packet.SpCoolSec

	world.SetHeroStatDirty(yard.s, genv.HeroStatFlagMate)

	rtutil.Log(c, zapper.Int("SpCoolSec", int(packet.SpCoolSec)))

	out := &l2c.FMateSetSpCoolSec{
		MateNo:    packet.MateNo,
		SpCoolSec: packet.SpCoolSec,
	}
	c.JSON(http.StatusOK, out)
}

func handleSetPlacement(c *gin.Context) {
	packet := &c2l.FMateSetPlacement{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	yard := validateSetPlacement(c, packet)
	if yard == nil {
		return
	}

	if err := wdb.SetMatePlacement(yard.s.UserId(), yard.mate, packet.Placement); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	yard.mate.IsLoaded = true
	yard.mate.Placement = packet.Placement

	world.SetHeroStatDirty(yard.s, genv.HeroStatFlagMate)

	rtutil.Log(c, zapper.Int("Placement", int(packet.Placement)))

	out := &l2c.FMateSetPlacement{
		MateNo:    packet.MateNo,
		Placement: packet.Placement,
	}
	c.JSON(http.StatusOK, out)
}

func handleEnchant(c *gin.Context) {
	packet := &c2l.FMateEnchant{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	yard := validateEnchant(c, packet)
	if yard == nil {
		return
	}

	if err := wdb.SaveInventoryWithTrackDiff(yard.s.UserId(),
		yard.itemDiff, yard.trackDiff); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	witem.ApplyToInventory(yard.s, yard.itemDiff)
	wtrack.ApplyTrackDiff(yard.s, yard.trackDiff)

	rtutil.Log(c, zapper.Int("MateNo", int(packet.MateNo)),
		zapper.Int("Lv", int(yard.mate.Item.Lv)))

	out := &l2c.FMateEnchant{
		ItemStatus: witem.DiffToProtoStatus(yard.s, yard.itemDiff, yard.s.Store().Inven),
		TrackDiff:  genv.ToProtoTrackDiff(yard.trackDiff),
	}

	c.JSON(http.StatusOK, out)
}

func handleEnchantMaxLv(c *gin.Context) {
	packet := &c2l.FMateEnchantMaxLv{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	yard := validateEnchantMaxLv(c, packet)
	if yard == nil {
		return
	}

	mateRow := yard.mate.Item.Row.MateNoRow
	fromAmountPerCount := int(mateRow.MaxLvAfterAmount)
	exchangeCount := (yard.mate.Item.Amount - 1) / fromAmountPerCount
	if exchangeCount <= 0 {
		rtutil.JsonSerr(c, serr.CodeInsufficientItem)
		return
	}

	itemDiff := genv.NewItemDiff()
	fromItemRow := yard.mate.Item.Row
	fromAmount := fromAmountPerCount * exchangeCount
	toItemRow := mateRow.MaxLvAfterBonusItemNoRow
	toAmount := int(mateRow.MaxLvAfterBonusItemAmount) * exchangeCount

	if !world.ExchangeStackItem(c, yard.s, fromItemRow, fromAmount, toItemRow, toAmount, itemDiff) {
		return
	}

	rtutil.Log(c, zapper.Int("MateNo", int(packet.MateNo)),
		zapper.Int("Lv", int(yard.mate.Item.Lv)), zapper.Int("FromAmount", fromAmount))

	out := &l2c.FMateEnchantMaxLv{
		ItemStatus: witem.DiffToProtoStatus(yard.s, itemDiff, yard.s.Store().Inven),
	}

	c.JSON(http.StatusOK, out)
}

func handleCommonLvUp(c *gin.Context) {
	packet := &c2l.FMateCommonLvUp{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := validateMateInProgress(c)
	if s == nil {
		return
	}

	myInven := s.Store().Inven
	myMateReg := s.Store().MateReg

	oldLvRow := myMateReg.LvRow
	if oldLvRow == cms.MateLvArr[len(cms.MateLvArr)-1] {
		rtutil.JsonSerr(c, serr.CodeMaxLv)
		return
	}

	costItem := witem.GetStackable(myInven, cms.ItemNoMateExp)
	if costItem == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInsufficientExp, gErrNoItem)
		return
	}

	curExpAcc := int(oldLvRow.ExpAcc - oldLvRow.Exp)
	newLvRow := cms.GetMateLvByExp(costItem.Amount + curExpAcc)
	if newLvRow.Lv <= oldLvRow.Lv {
		rtutil.JsonSerr(c, serr.CodeInsufficientExp)
		return
	}

	if !packet.TillEnd {
		newLvRow, _ = cms.GetMateLv(int(oldLvRow.Lv) + 1)
	}

	itemDiff := genv.NewItemDiff()
	costAmount := int(newLvRow.ExpAcc-newLvRow.Exp) - curExpAcc
	witem.ConsumeStackItemToDiff(costItem, costAmount, itemDiff)

	if err := witem.ValidateDiff(c, s, itemDiff); err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}

	if err := wdb.SaveMateCommon(s.UserId(),
		int(newLvRow.Lv), myMateReg.DuelLv, itemDiff, nil); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	witem.ApplyToInventory(s, itemDiff)
	myMateReg.LvRow = newLvRow

	world.SetHeroStatDirty(s, genv.HeroStatFlagMate)

	out := &l2c.FMateCommonLvUp{
		Lv:         newLvRow.Lv,
		ItemStatus: witem.DiffToProtoStatus(s, itemDiff, myInven),
	}

	c.JSON(http.StatusOK, out)
}

func handleDuelLvUp(c *gin.Context) {
	packet := &c2l.FMateDuelLvUp{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	yard := validateDuelLvUp(c, packet)
	if yard == nil {
		return
	}

	myMateReg := yard.s.Store().MateReg

	if err := wdb.SaveMateCommon(yard.s.UserId(), int(myMateReg.LvRow.Lv), yard.newLv,
		yard.itemDiff, yard.trackDiff); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	yard.s.Store().MateReg.DuelLv = yard.newLv

	witem.ApplyToInventory(yard.s, yard.itemDiff)
	wtrack.ApplyTrackDiff(yard.s, yard.trackDiff)

	world.SetHeroStatDirty(yard.s, genv.HeroStatFlagMate)

	rtutil.Log(c, zapper.Int("NewLv", int(yard.newLv)))

	out := &l2c.FMateDuelLvUp{
		Lv:         int32(yard.newLv),
		ItemStatus: witem.DiffToProtoStatus(yard.s, yard.itemDiff, yard.s.Store().Inven),
		TrackDiff:  genv.ToProtoTrackDiff(yard.trackDiff),
	}

	c.JSON(http.StatusOK, out)
}

func validateSetSpCoolSec(c *gin.Context, packet *c2l.FMateSetSpCoolSec) *fMiscYard {
	s := validateMateInProgress(c)
	if s == nil {
		return nil
	}

	myInven := s.Store().Inven
	myMate := myInven.MapByMateNo[packet.MateNo]
	if myMate == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, rtutil.GErrNoMate)
		return nil
	}

	if packet.SpCoolSec < 0 || packet.SpCoolSec > cms.MateSpCoolSecMax {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return nil
	}

	return &fMiscYard{
		s:    s,
		mate: myMate,
	}
}

func validateSetPlacement(c *gin.Context, packet *c2l.FMateSetPlacement) *fMiscYard {
	s := validateMateInProgress(c)
	if s == nil {
		return nil
	}

	myInven := s.Store().Inven
	myMate := myInven.MapByMateNo[packet.MateNo]
	if myMate == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, rtutil.GErrNoMate)
		return nil
	}

	if packet.Placement < 0 || packet.Placement > cms.MatePlacementMax {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return nil
	}

	return &fMiscYard{
		s:    s,
		mate: myMate,
	}
}

func validateEnchant(c *gin.Context, packet *c2l.FMateEnchant) *fEnchantYard {
	s := validateMateInProgress(c)
	if s == nil {
		return nil
	}

	myInven := s.Store().Inven
	myMate := myInven.MapByMateNo[packet.MateNo]
	if myMate == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidState, rtutil.GErrNoMate)
		return nil
	}

	mateRow := myMate.Item.Row.MateNoRow
	maxLv := int(mateRow.MaxLv)
	stackItem := myMate.Item
	if stackItem.Lv >= maxLv {
		rtutil.JsonSerr(c, serr.CodeMaxEnchantLv)
		return nil
	}

	itemDiff := genv.NewItemDiff()
	trackDiff := genv.NewTrackDiff(s, cms.QuestDomainGlobal)

	if packet.UseCommonItem {
		costRow := cms.EnchantMateItemRows[stackItem.Row.ItemGrade]
		if costRow == nil {
			rtutil.JsonSerrWithError(c, serr.CodeInvalidParamIgnored, gErrUndefinedEnchantItem)
			return nil
		}

		costItem := witem.GetStackable(myInven, costRow.No)
		if costItem == nil {
			rtutil.JsonSerrWithError(c, serr.CodeInsufficientItem, gErrNoItem)
			return nil
		}

		witem.ConsumeStackItemToDiff(costItem, 1, itemDiff)
		witem.IncItemGroupToDiff(s, &genv.FItem{
			Row:    stackItem.Row,
			Amount: 1,
		}, itemDiff)

		wtrack.AccumulateToDiff(s, cms.TrackingTypeSpendItem, 1, int(costItem.Row.No), 0, trackDiff)

	} else {
		lv, costAmount, errCode :=
			witem.EnchantItem(mateRow.EquipEnchantPackNoRow, maxLv, stackItem.Lv, stackItem.Amount, false)
		if errCode != serr.CodeNoError {
			rtutil.JsonSerr(c, errCode)
			return nil
		}

		witem.ConsumeStackItemToDiff(stackItem, costAmount, itemDiff)
		witem.LvStackItemToDiff(stackItem, lv, itemDiff)
	}

	if err := witem.ValidateDiff(c, s, itemDiff); err != nil {
		rtutil.JsonSerrFull(c, err)
		return nil
	}

	return &fEnchantYard{
		s:         s,
		mate:      myMate,
		itemDiff:  itemDiff,
		trackDiff: trackDiff,
	}
}

func validateEnchantMaxLv(c *gin.Context, packet *c2l.FMateEnchantMaxLv) *fMiscYard {
	s := validateMateInProgress(c)
	if s == nil {
		return nil
	}

	myInven := s.Store().Inven
	myMate := myInven.MapByMateNo[packet.MateNo]
	if myMate == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidState, rtutil.GErrNoMate)
		return nil
	}

	mateRow := myMate.Item.Row.MateNoRow
	maxLv := int(mateRow.MaxLv)
	stackItem := myMate.Item
	if stackItem.Lv != maxLv {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return nil
	}

	return &fMiscYard{
		s:    s,
		mate: myMate,
	}
}

func validateDuelLvUp(c *gin.Context, packet *c2l.FMateDuelLvUp) *fLvUpYard {
	s := validateMateInProgress(c)
	if s == nil {
		return nil
	}

	myMateReg := s.Store().MateReg

	if hasDuelMaxLv(myMateReg) {
		rtutil.JsonSerr(c, serr.CodeMaxLv)
		return nil
	}

	if packet.TillEnd {
		return validateDuelLvUpTillEnd(c, s)
	} else {
		return validateDuelLvUpOnce(c, s)
	}
}

func validateDuelLvUpTillEnd(c *gin.Context, s *session.FSession) *fLvUpYard {
	myMateReg := s.Store().MateReg
	myInven := s.Store().Inven
	costItems := make(map[cms.FItemNo]*gconf.FItem)
	oldLv := myMateReg.DuelLv
	maxLv := len(cms.DuelAcademyArr)

	newLv := oldLv
	for ; newLv < maxLv; newLv++ {
		costRow := cms.DuelAcademyArr[newLv-1]
		curAmount := witem.CountByNo(myInven, costRow.ItemNo)
		costAmount := 0
		if item := costItems[costRow.ItemNo]; item != nil {
			costAmount = item.Amount
		}

		costAmount += int(costRow.ItemAmount)
		if curAmount < costAmount {
			break
		}

		witem.AddAmountToConfMap(costRow.ItemNoRow, int(costRow.ItemAmount), costItems)
	}

	if newLv == oldLv {
		rtutil.JsonSerr(c, serr.CodeInsufficientItem)
		return nil
	}

	itemDiff := genv.NewItemDiff()
	trackDiff := genv.NewTrackDiff(s, cms.QuestDomainGlobal)

	for _, v := range costItems {
		costItem := witem.GetStackable(myInven, v.Row.No)
		if costItem == nil {
			rtutil.JsonSerrWithError(c, serr.CodeInsufficientItem, gErrNoItem)
			return nil
		}

		witem.ConsumeStackItemToDiff(costItem, v.Amount, itemDiff)
		wtrack.AccumulateToDiff(s, cms.TrackingTypeSpendItem, v.Amount, int(costItem.Row.No), 0,
			trackDiff)
	}

	if err := witem.ValidateDiff(c, s, itemDiff); err != nil {
		rtutil.JsonSerrFull(c, err)
		return nil
	}

	return &fLvUpYard{
		s:         s,
		newLv:     newLv,
		itemDiff:  itemDiff,
		trackDiff: trackDiff,
	}
}

func validateDuelLvUpOnce(c *gin.Context, s *session.FSession) *fLvUpYard {
	myMateReg := s.Store().MateReg

	itemDiff := genv.NewItemDiff()

	oldLv := myMateReg.DuelLv
	costRow := cms.DuelAcademyArr[oldLv-1]
	costItem := witem.GetStackable(s.Store().Inven, costRow.ItemNo)
	if costItem == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInsufficientItem, gErrNoItem)
		return nil
	}

	costAmount := int(costRow.ItemAmount)
	witem.ConsumeStackItemToDiff(costItem, costAmount, itemDiff)

	if err := witem.ValidateDiff(c, s, itemDiff); err != nil {
		rtutil.JsonSerrFull(c, err)
		return nil
	}

	trackDiff := genv.NewTrackDiff(s, cms.QuestDomainGlobal)
	wtrack.AccumulateToDiff(s, cms.TrackingTypeSpendItem, costAmount, int(costItem.Row.No), 0,
		trackDiff)

	return &fLvUpYard{
		s:         s,
		newLv:     oldLv + 1,
		itemDiff:  itemDiff,
		trackDiff: trackDiff,
	}
}

func hasDuelMaxLv(myMateReg *genv.FMateReg) bool {
	maxLv := len(cms.DuelAcademyArr)
	return myMateReg.DuelLv >= maxLv
}
*/
