package mate

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fmt"
	"fs1/cms"
	"fs1/common/num"
	"fs1/common/zapper"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world"
	"fs1/lobbyd/world/witem"
	"fs1/lobbyd/world/wtrack"
	"fs1/lobbyd/world/wunlock"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"math"
	"net/http"
	"slices"

	"github.com/gin-gonic/gin"
)

type fLearnSkillYard struct {
	s          *session.FSession
	itemDiff   *genv.FItemDiff
	candiCount int
}

type fEnchantSkillYard struct {
	s        *session.FSession
	item     *genv.FStackItem
	itemDiff *genv.FItemDiff
}

type fSetSkillSlotYard struct {
	s        *session.FSession
	mate     *genv.FMate
	fromSlot int32
}

type fUnsetSkillSlotYard struct {
	s    *session.FSession
	mate *genv.FMate
}

func handleLearnSkill(c *gin.Context) {
	packet := &c2l.FMateLearnSkill{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	yard := validateLearnSkill(c)
	if yard == nil {
		return
	}

	skillRow := pickSkillToLearn(yard)
	if skillRow == nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, fmt.Errorf("pickSkillToLearn failed"))
		return
	}

	trackDiff := genv.NewTrackDiff(yard.s, cms.QuestDomainGlobal)

	witem.IncItemGroupToDiff(yard.s, &genv.FItem{
		Row:    skillRow.ItemNoRow,
		Amount: 1,
	}, yard.itemDiff)
	if err := witem.ValidateDiff(c, yard.s, yard.itemDiff); err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}

	wtrack.AccumulateToDiff(yard.s, cms.TrackingTypeMateLearnSkill, 1, 0, 0, trackDiff)

	if err := wdb.SaveInventoryWithTrackDiff(yard.s.UserId(), yard.itemDiff, trackDiff); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	witem.ApplyToInventory(yard.s, yard.itemDiff)
	wtrack.ApplyTrackDiff(yard.s, trackDiff)

	rtutil.Log(c, zapper.Int("SkillNo", int(skillRow.No)))

	out := &l2c.FMateLearnSkill{
		MateSkillsCount: int32(len(yard.s.Store().Inven.MapByMateSkillNo)),
		ItemDiff:        witem.ItemDiffToProtoItems(yard.s, yard.itemDiff),
		TrackDiff:       genv.ToProtoTrackDiff(trackDiff),
	}

	c.JSON(http.StatusOK, out)
}

func handleEnchantSkill(c *gin.Context) {
	packet := &c2l.FMateEnchantSkill{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)

	trackDiff := genv.NewTrackDiff(s, cms.QuestDomainGlobal)
	yard := validateEnchantSkill(c, packet)
	if yard == nil {
		return
	}

	witem.LvStackItemToDiff(yard.item, yard.item.Lv+1, yard.itemDiff)
	wtrack.AccumulateToDiff(yard.s, cms.TrackingTypeMateEnchantSkill, 1, 0, 0, trackDiff)

	if err := wdb.SaveInventoryWithTrackDiff(yard.s.UserId(), yard.itemDiff, trackDiff); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	witem.ApplyToInventory(yard.s, yard.itemDiff)
	wtrack.ApplyTrackDiff(yard.s, trackDiff)

	rtutil.Log(c, zapper.Int("SkillNo", int(yard.item.Row.MateSkillNo)),
		zapper.Int("Lv", int(yard.item.Lv)))

	out := &l2c.FMateEnchantSkill{
		ItemStatus: witem.DiffToProtoStatus(yard.s, yard.itemDiff, yard.s.Store().Inven),
		TrackDiff:  genv.ToProtoTrackDiff(trackDiff),
	}

	c.JSON(http.StatusOK, out)
}

func handleResetSkill(c *gin.Context) {
	packet := &c2l.FMateResetSkill{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	yard := validateResetSkill(c, packet)
	if yard == nil {
		return
	}

	if err := wdb.SaveInventory(yard.s.UserId(), yard.itemDiff); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	witem.ApplyToInventory(yard.s, yard.itemDiff)

	world.SetHeroStatDirty(yard.s, genv.UserStatFlagMate)

	out := &l2c.FMateResetSkillAll{
		ItemStatus: witem.DiffToProtoStatus(yard.s, yard.itemDiff, yard.s.Store().Inven),
	}

	c.JSON(http.StatusOK, out)
}

func handleResetSkillAll(c *gin.Context) {
	packet := &c2l.FMateResetSkillAll{}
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
	resetSkillCount := 0

	for _, item := range myInven.MapByMateSkillNo {
		if item.Lv <= 1 {
			continue
		}
		resetSkillCount++
		witem.LvStackItemToDiff(item, 1, itemDiff)

		for lv := 1; lv < item.Lv; lv++ {
			costItemRow, costItemAmount := cms.GetEnchantMateSkillCost(item.Row.MateSkillNoRow, lv)
			witem.IncItemGroupToDiff(s, &genv.FItem{
				Row:    costItemRow,
				Amount: int(costItemAmount),
			}, itemDiff)
		}
	}

	if resetSkillCount == 0 {
		rtutil.JsonSerr(c, serr.CodeNoChange)
		return
	}

	if srr := witem.ValidateDiff(c, s, itemDiff); srr != nil {
		rtutil.JsonSerrFull(c, srr)
		return
	}

	if err := wdb.SaveInventory(s.UserId(), itemDiff); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	witem.ApplyToInventory(s, itemDiff)

	world.SetHeroStatDirty(s, genv.UserStatFlagMate)

	rtutil.Log(c, zapper.Int("ResetSkillCount", resetSkillCount))

	out := &l2c.FMateResetSkillAll{
		ItemStatus: witem.DiffToProtoStatus(s, itemDiff, myInven),
	}

	c.JSON(http.StatusOK, out)
}

func handleSetSkillSlot(c *gin.Context) {
	packet := &c2l.FMateSetSkillSlot{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	yard := validateSetSkillSlot(c, packet)
	if yard == nil {
		return
	}
	trackDiff := genv.NewTrackDiff(yard.s, cms.QuestDomainGlobal)

	wtrack.AccumulateToDiff(yard.s, cms.TrackingTypeMateEquipSkill, 1, 0, 0, trackDiff)

	var err error
	if yard.fromSlot == -1 {
		err = wdb.SetMateSkillSlot(yard.s.UserId(), yard.mate, packet.Slot, packet.SkillNo)
	} else {
		err = wdb.MoveMateSkillSlot(yard.s.UserId(), yard.mate, yard.fromSlot, packet.Slot)
	}
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	yard.mate.IsLoaded = true
	yard.mate.SkillSlots[packet.Slot] = packet.SkillNo
	if yard.fromSlot != -1 {
		yard.mate.SkillSlots[yard.fromSlot] = cms.MateSkillNoInvalid
	}
	wtrack.ApplyTrackDiff(yard.s, trackDiff)

	world.SetHeroStatDirty(yard.s, genv.UserStatFlagMate)

	rtutil.Log(c, zapper.Int("MateNo", int(packet.MateNo)))

	out := &l2c.FMateSetSkillSlot{
		MateNo:    packet.MateNo,
		Slot:      packet.Slot,
		SkillNo:   packet.SkillNo,
		FromSlot:  yard.fromSlot,
		TrackDiff: genv.ToProtoTrackDiff(trackDiff),
	}

	c.JSON(http.StatusOK, out)
}

func handleUnsetSkillSlot(c *gin.Context) {
	packet := &c2l.FMateUnsetSkillSlot{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	yard := validateUnsetSkillSlot(c, packet)
	if yard == nil {
		return
	}

	if err := wdb.UnsetMateSkillSlot(yard.s.UserId(), yard.mate, packet.Slot); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	yard.mate.IsLoaded = true
	yard.mate.SkillSlots[packet.Slot] = cms.MateSkillNoInvalid

	world.SetHeroStatDirty(yard.s, genv.UserStatFlagMate)

	rtutil.Log(c, zapper.Int("MateNo", int(packet.MateNo)))

	out := &l2c.FMateUnsetSkillSlot{
		MateNo: packet.MateNo,
		Slot:   packet.Slot,
	}

	c.JSON(http.StatusOK, out)
}

func validateLearnSkill(c *gin.Context) *fLearnSkillYard {
	s := validateMateInProgress(c)
	if s == nil {
		return nil
	}

	myInven := s.Store().Inven
	mySkillsCount := len(myInven.MapByMateSkillNo)
	maxSkillsCount := len(cms.MateSkillArr)
	candiCount := maxSkillsCount - mySkillsCount
	if candiCount <= 0 {
		rtutil.JsonSerr(c, serr.CodeNothingToLearn)
		return nil
	}

	costItemRow, costItemAmount := cms.GetLearnMateSkillCost(mySkillsCount)
	itemDiff := world.NewConsumedItemDiff(c, s, costItemRow.No, int(costItemAmount))
	if itemDiff == nil {
		return nil
	}

	return &fLearnSkillYard{
		s:          s,
		itemDiff:   itemDiff,
		candiCount: candiCount,
	}
}

func validateEnchantSkill(c *gin.Context, packet *c2l.FMateEnchantSkill) *fEnchantSkillYard {
	s := validateMateInProgress(c)
	if s == nil {
		return nil
	}

	myInven := s.Store().Inven
	item := myInven.MapByItemId[packet.ItemId]
	if item == nil {
		rtutil.JsonSerr(c, serr.CodeItemNotFound)
		return nil
	}
	stackItem := item.ToStackItem()
	if stackItem == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidState, gErrItemNotMateSkill)
		return nil
	}
	skillRow := stackItem.Row.MateSkillNoRow
	if skillRow == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, gErrItemNotMateSkill)
		return nil
	}
	if cms.IsMateSkillMaxLv(skillRow, stackItem.Lv) {
		rtutil.JsonSerr(c, serr.CodeMaxEnchantLv)
		return nil
	}

	costItemRow, costItemAmount := cms.GetEnchantMateSkillCost(skillRow, stackItem.Lv)
	itemDiff := world.NewConsumedItemDiff(c, s, costItemRow.No, int(costItemAmount))
	if itemDiff == nil {
		return nil
	}

	return &fEnchantSkillYard{
		s:        s,
		item:     stackItem,
		itemDiff: itemDiff,
	}
}

func validateResetSkill(c *gin.Context, packet *c2l.FMateResetSkill) *fEnchantSkillYard {
	s := validateMateInProgress(c)
	if s == nil {
		return nil
	}

	myInven := s.Store().Inven
	item := myInven.MapByItemId[packet.ItemId]
	if item == nil {
		rtutil.JsonSerr(c, serr.CodeItemNotFound)
		return nil
	}
	stackItem := item.ToStackItem()
	if stackItem == nil {
		rtutil.JsonSerrWithError(c, serr.CodeItemNotFound, gErrItemNotMateSkill)
		return nil
	}
	skillRow := stackItem.Row.MateSkillNoRow
	if skillRow == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParamIgnored, gErrItemNotMateSkill)
		return nil
	}
	if stackItem.Lv <= 1 {
		rtutil.JsonSerr(c, serr.CodeNoChange)
		return nil
	}

	itemDiff := genv.NewItemDiff()

	witem.LvStackItemToDiff(stackItem, 1, itemDiff)

	for lv := 1; lv < stackItem.Lv; lv++ {
		costItemRow, costItemAmount := cms.GetEnchantMateSkillCost(stackItem.Row.MateSkillNoRow, lv)
		witem.IncItemGroupToDiff(s, &genv.FItem{
			Row:    costItemRow,
			Amount: int(costItemAmount),
		}, itemDiff)
	}

	if srr := witem.ValidateDiff(c, s, itemDiff); srr != nil {
		rtutil.JsonSerrFull(c, srr)
		return nil
	}

	return &fEnchantSkillYard{
		s:        s,
		item:     stackItem,
		itemDiff: itemDiff,
	}
}

func validateSetSkillSlot(c *gin.Context, packet *c2l.FMateSetSkillSlot) *fSetSkillSlotYard {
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

	if packet.Slot < 0 || int(packet.Slot) >= cms.GetMateSkillSlotMax(mateRow) {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, gErrSkillSlotOutOfBound)
		return nil
	}

	slotRow := cms.GetMateSkillSlotRow(mateRow, packet.Slot)

	if !wunlock.IsMateSkillUnlocked(slotRow.UnlockNoRow, s.Store()) {
		rtutil.JsonSerr(c, serr.CodeUnlockFirst)
		return nil
	}

	fromSlot := int32(slices.Index(myMate.SkillSlots, packet.SkillNo))
	if packet.Slot == fromSlot {
		rtutil.JsonSerr(c, serr.CodeAlreadyEquipped)
		return nil
	}

	item := myInven.MapByMateSkillNo[packet.SkillNo]
	if item == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, gErrNoMateSkill)
		return nil
	}

	skillRow := item.Row.MateSkillNoRow

	if slotRow.SkillSlotType != skillRow.MateSkillSlotType {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, gErrMateSkillSlotTypeMismatch)
		return nil
	}

	return &fSetSkillSlotYard{
		s:        s,
		mate:     myMate,
		fromSlot: fromSlot,
	}
}

func validateUnsetSkillSlot(c *gin.Context, packet *c2l.FMateUnsetSkillSlot) *fUnsetSkillSlotYard {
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

	if packet.Slot < 0 || packet.Slot >= cms.MateSkillSlotMax {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, gErrSkillSlotOutOfBound)
		return nil
	}

	if myMate.SkillSlots[packet.Slot].IsInvalid() {
		rtutil.JsonSerr(c, serr.CodeAlreadyUnequipped)
		return nil
	}

	return &fUnsetSkillSlotYard{
		s:    s,
		mate: myMate,
	}
}

func pickSkillToLearn(yard *fLearnSkillYard) *cms.FMateSkillRow {
	myMateSkills := yard.s.Store().Inven.MapByMateSkillNo
	found := 0
	minLearnOrder := int32(math.MaxInt32)
	candiSkills := make([]*cms.FMateSkillRow, yard.candiCount)
	candiWeights := make([]int32, yard.candiCount)

	for _, row := range cms.MateSkillArr {
		if _, ok := myMateSkills[row.No]; ok {
			// already learned
			continue
		}

		minLearnOrder = num.Min(row.LearnOrder, minLearnOrder)
		candiSkills[found] = row
		found++

		if found == yard.candiCount {
			break
		}
	}

	totalWeight := 0
	matchedCount := 0
	var lastSkill *cms.FMateSkillRow

	for i, row := range candiSkills {
		if candiSkills[i].LearnOrder == minLearnOrder {
			candiWeights[i] = row.Ratio
			totalWeight += int(row.Ratio)
			matchedCount++
			lastSkill = row
		} else {
			// make error if something wrong
			candiSkills[i] = nil
		}
	}

	if matchedCount == 1 {
		return lastSkill
	}

	dice := yard.s.Rng().IndexWithTotal(totalWeight, candiWeights)
	return candiSkills[dice]
}
*/
