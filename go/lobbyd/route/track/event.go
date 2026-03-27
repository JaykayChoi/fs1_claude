package track

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"errors"
	"fs1/cms"
	"fs1/common/random"
	"fs1/common/zapper"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/witem"
	"fs1/lobbyd/world/wtrack"
	"fs1/lobbyd/world/wunlock"
	"fs1/proto/c2l"
	"fs1/proto/co"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"
	"slices"

	"github.com/gin-gonic/gin"
)

type fEventGazuaYard struct {
	*fEventYard

	summonPackRow *cms.FSummonEventPackRow
	itemDiff      *genv.FItemDiff
	costItemRow   *cms.FItemRow
	costAmount    int
	summonCount   int

	pickIndex   int
	pickSlotRow *cms.FSummonEventRow
	pickItemRow *cms.FSummonEventItemRow

	err          error
	resSlots     []co.FSummonEventSlot
	resAccReward genv.FAccReward
	resPicks     []co.FSummonEventPick
	gatta        int
}

type fEventSelectSummonItemYard struct {
	*fEventYard

	toSelectedRow *cms.FSummonEventItemRow
}

type FTrackEventGetSummonAccReward struct {
	*fEventYard

	itemDiff  *genv.FItemDiff
	accReward *genv.FAccReward
}

type fEventYard struct {
	c     *gin.Context
	s     *session.FSession
	inven *genv.FInven
	event *genv.FEvent
	board *genv.FSummonEventBoard
}

var gErrNoEventTemplatePack = errors.New("no event template pack")
var gErrEventGazuaCostMismatch = errors.New("event gazua cost mismatch")
var gErrNoEvent = errors.New("no event in track")
var gErrNoSummonItem = errors.New("no summon item")
var gErrInvalidSummonItemPack = errors.New("invalid summon item pack")
var gErrAmbiguousSummonEventPack = errors.New("ambiguous summon event pack")
var gErrNoSummonEventPack = errors.New("no summon event pack")

var gEventGazuaRng *random.FGen

func init() {
	gEventGazuaRng = random.NewLocked()
}

func handleEventGazua(c *gin.Context) {
	packet := &c2l.FTrackEventGazua{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	yard := validateEventGazuaPacket(c, packet)
	if yard == nil {
		return
	}

	if err := consumeEventGazua(yard); err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}

	eventGazua(yard)

	if yard.err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, yard.err)
		return
	}

	if err := wdb.SaveSummonEvent(&wdb.FSaveSummonEvent{
		UserId:     yard.s.UserId(),
		ItemDiff:   yard.itemDiff,
		PackNo:     yard.board.Row.No,
		AccReward:  &yard.resAccReward,
		Slots:      yard.resSlots,
		SelectedNo: yard.board.SelectedNo,
	}); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	applyEventGazua(yard)

	rtutil.Log(c,
		zapper.Int("TemplatePackNo", int(packet.PackNo)),
		zapper.Int("SummonEventPackNo", int(packet.SummonPackNo)),
		zapper.Int("Point", yard.resAccReward.Point), zapper.Int("Gatta", yard.gatta))

	out := &l2c.FTrackEventGazua{
		PackNo:       yard.event.Row.No,
		SummonPackNo: yard.board.Row.No,
		SummonEvent:  genv.ToProtoSummonEvent(yard.board),
		Picks:        yard.resPicks,
		ItemDiff:     witem.ItemDiffToProtoItems(yard.s, yard.itemDiff),
	}

	c.JSON(http.StatusOK, out)
}

func handleEventSelectSummonItem(c *gin.Context) {
	packet := &c2l.FTrackEventSelectSummonItem{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	yard := validateEventSelectSummonItemPacket(c, packet)
	if yard == nil {
		return
	}

	if err := wdb.EventSelectSummonItem(yard.s.UserId(), yard.board.Row.No,
		yard.toSelectedRow.No); err != nil {

		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	yard.board.SelectedNo = yard.toSelectedRow.No

	rtutil.Log(c,
		zapper.Int("TemplatePackNo", int(packet.PackNo)),
		zapper.Int("SummonEventPackNo", int(packet.SummonPackNo)),
		zapper.Int("SelectedNo", int(yard.toSelectedRow.No)))

	out := &l2c.FTrackEventSelectSummonItem{
		PackNo:       yard.event.Row.No,
		SummonPackNo: yard.board.Row.No,
		SelectedNo:   yard.toSelectedRow.No,
	}

	c.JSON(http.StatusOK, out)
}

func handleEventGetSummonAccReward(c *gin.Context) {
	packet := &c2l.FTrackEventGetSummonAccReward{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	yard := validateEventGetSummonAccRewardPacket(c, packet)
	if yard == nil {
		return
	}

	if err := wdb.EventGetAccReward(yard.s.UserId(), yard.itemDiff, yard.board.Row.No,
		yard.accReward); err != nil {

		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	witem.ApplyToInventory(yard.s, yard.itemDiff)
	yard.board.AccReward = *yard.accReward

	step, repeat := wtrack.RetrieveLatestAccReward(yard.accReward)

	rtutil.Log(c,
		zapper.Int("TemplatePackNo", int(packet.PackNo)),
		zapper.Int("SummonEventPackNo", int(packet.SummonPackNo)),
		zapper.Int("RewardStep", step), zapper.Int("RewardRepeat", repeat))

	out := &l2c.FTrackEventGetSummonAccReward{
		PackNo:       yard.event.Row.No,
		SummonPackNo: yard.board.Row.No,
		AccReward:    genv.ToProtoAccReward(yard.accReward),
		ItemDiff:     witem.ItemDiffToProtoItems(yard.s, yard.itemDiff),
	}

	c.JSON(http.StatusOK, out)
}

func validateEventGazuaPacket(c *gin.Context, packet *c2l.FTrackEventGazua) *fEventGazuaYard {
	vYard := validateEventPacket(c, packet.PackNo, packet.SummonPackNo)
	if vYard == nil {
		return nil
	}

	if cms.IsSubEventExpired(vYard.board.Row.EventTemplateNoRow) {
		rtutil.JsonSerr(c, serr.CodeSubEventExpired)
		return nil
	}

	summonPackRow := vYard.board.Row
	costItemRow, summonCount := validateEventGazuaCost(summonPackRow, packet)
	if costItemRow == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, gErrEventGazuaCostMismatch)
		return nil
	}

	return &fEventGazuaYard{
		fEventYard:    vYard,
		summonPackRow: summonPackRow,
		costItemRow:   costItemRow,
		costAmount:    int(packet.CostAmount),
		summonCount:   summonCount,
		itemDiff:      genv.NewItemDiff(),
		resSlots:      slices.Clone(vYard.board.Slots),
		resAccReward:  vYard.board.AccReward,
		resPicks:      make([]co.FSummonEventPick, 0, summonCount),
	}
}

func validateEventSelectSummonItemPacket(c *gin.Context,
	packet *c2l.FTrackEventSelectSummonItem) *fEventSelectSummonItemYard {

	vYard := validateEventPacket(c, packet.PackNo, packet.SummonPackNo)
	if vYard == nil {
		return nil
	}

	if cms.IsSubEventExpired(vYard.board.Row.EventTemplateNoRow) {
		rtutil.JsonSerr(c, serr.CodeSubEventExpired)
		return nil
	}

	board := vYard.board
	toSelectedNo := packet.SelectedNo

	if board.SelectedNo == toSelectedNo {
		rtutil.JsonSerr(c, serr.CodeAlreadySelected)
		return nil
	}

	toSelectedRow := cms.SummonEventItem[toSelectedNo]
	if toSelectedRow == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, gErrNoSummonItem)
		return nil
	}
	if toSelectedRow.SummonEventItemPackNo != board.Row.SelectedNoRow.SummonEventItemPackNo {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, gErrInvalidSummonItemPack)
		return nil
	}
	if toSelectedRow.UseLock {
		if board.Slots[len(board.Slots)-1].PickCount == 0 {
			rtutil.JsonSerr(c, serr.CodeEventSummonFirstToUnlock)
			return nil
		}
	}

	return &fEventSelectSummonItemYard{
		fEventYard:    vYard,
		toSelectedRow: toSelectedRow,
	}
}

func validateEventGetSummonAccRewardPacket(c *gin.Context,
	packet *c2l.FTrackEventGetSummonAccReward) *FTrackEventGetSummonAccReward {

	vYard := validateEventPacket(c, packet.PackNo, packet.SummonPackNo)
	if vYard == nil {
		return nil
	}
	if cms.IsSubEventExpired(vYard.board.Row.EventTemplateNoRow) {
		rtutil.JsonSerr(c, serr.CodeSubEventExpired)
		return nil
	}

	board := vYard.board
	itemDiff := genv.NewItemDiff()
	accReward, err := wtrack.PrepareGetAccReward(&board.AccReward, c, vYard.s, itemDiff)
	if err != nil {
		rtutil.JsonSerrFull(c, err)
		return nil
	}

	return &FTrackEventGetSummonAccReward{
		fEventYard: vYard,
		itemDiff:   itemDiff,
		accReward:  accReward,
	}
}

func validateEventPacket(c *gin.Context,
	packNo cms.FEventTemplatePackNo, summonPackNo cms.FSummonEventPackNo) *fEventYard {

	s := session.Default(c)

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return nil
	}

	var packRow *cms.FEventTemplatePackRow
	var summonPackRow *cms.FSummonEventPackRow

	if summonPackNo.IsInvalid() {
		packRow = cms.EventTemplatePack[packNo]
		if packRow == nil {
			rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, gErrNoEventTemplatePack)
			return nil
		}
		if len(packRow.SummonTemplateNoRows) > 1 {
			rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, gErrAmbiguousSummonEventPack)
			return nil
		}
		summonPackRow = packRow.SummonTemplateNoRows[0].SummonEventPackNoRow
	} else {
		summonPackRow = cms.SummonEventPack[summonPackNo]
		if summonPackRow == nil {
			rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, gErrNoSummonEventPack)
			return nil
		}
		packRow = summonPackRow.EventTemplateNoRow.EventTemplatePackNoRow
	}

	if !wunlock.IsEventUnlocked(packRow, s.Store()) {
		rtutil.JsonSerr(c, serr.CodeUnlockFirst)
		return nil
	}

	if cms.IsEventUiExpired(packRow) {
		rtutil.JsonSerr(c, serr.CodeEventUiExpired)
		return nil
	}

	myEvent := s.Store().Track.EventMap[packNo]
	if myEvent == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidState, gErrNoEvent)
		return nil
	}

	index := slices.IndexFunc(myEvent.Summon.Boards, func(b *genv.FSummonEventBoard) bool {
		return b.Row.No == summonPackRow.No
	})

	if index == -1 {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParamIgnored, gErrNoSummonEventPack)
		return nil
	}

	board := myEvent.Summon.Boards[index]

	return &fEventYard{
		c:     c,
		s:     s,
		inven: s.Store().Inven,
		event: myEvent,
		board: board,
	}
}

func validateEventGazuaCost(packRow *cms.FSummonEventPackRow,
	packet *c2l.FTrackEventGazua) (*cms.FItemRow, int) {

	if packRow.ItemNo == packet.CostItemNo && packRow.Amount == packet.CostAmount {
		return packRow.ItemNoRow, int(packRow.SummonCount)
	}

	if packRow.Item2No == packet.CostItemNo && packRow.Amount2 == packet.CostAmount {
		return packRow.Item2NoRow, int(packRow.SummonCount2)
	}

	return nil, 0
}

func consumeEventGazua(yard *fEventGazuaYard) *serr.FError {
	consumeItem := witem.GetStackable(yard.inven, yard.costItemRow.No)
	if consumeItem == nil {
		return serr.New(serr.CodeInsufficientItem, nil)
	}

	witem.ConsumeStackItemToDiff(consumeItem, yard.costAmount, yard.itemDiff)
	if err := witem.ValidateDiff(yard.c, yard.s, yard.itemDiff); err != nil {
		return err
	}

	return nil
}

func eventGazua(yard *fEventGazuaYard) {
	// coding mistake would cause panic
	yard.pickIndex = -1

	for range yard.summonCount {
		yard.err = eventGazuaTryOne(yard)
		if yard.err != nil {
			return
		}
	}

	// update point
	if yard.costItemRow.No == yard.summonPackRow.AccRewardPackNoRow.PointItemNo {
		yard.resAccReward.Point += yard.costAmount
	}

	// give bonus items in batch
	witem.IncItemGroupToDiff(yard.s, &genv.FItem{
		Row:    yard.summonPackRow.BonusItemNoRow,
		Amount: int(yard.summonPackRow.BonusItemAmount * int32(yard.summonCount)),
	}, yard.itemDiff)

	if err := witem.ValidateDiff(yard.c, yard.s, yard.itemDiff); err != nil {
		yard.err = err
	}
}

func eventGazuaTryOne(yard *fEventGazuaYard) error {
	if err := eventGazuaPickSlot(yard); err != nil {
		return err
	}

	if err := eventGazuaWinOne(yard); err != nil {
		return err
	}

	return eventGazuaAfterTryOne(yard)
}

func eventGazuaPickSlot(yard *fEventGazuaYard) error {
	// check pity slot
	for i := len(yard.resSlots) - 1; i >= 0; i-- {
		slot := &yard.resSlots[i]
		row := yard.summonPackRow.SummonEventNoRows[i]
		// no pity slot
		if row.PityCount == 0 {
			continue
		}
		if slot.PityCount == row.PityCount-1 {
			yard.pickIndex = i
			yard.pickSlotRow = row
			return nil
		}
	}

	yard.pickIndex = gEventGazuaRng.IndexWithTotal(int(yard.summonPackRow.TotalWeight),
		yard.summonPackRow.Weights)
	yard.pickSlotRow = yard.summonPackRow.SummonEventNoRows[yard.pickIndex]

	return nil
}

func eventGazuaWinOne(yard *fEventGazuaYard) error {
	if err := eventGazuaPickItem(yard); err != nil {
		return err
	}
	witem.IncItemGroupToDiff(yard.s, &genv.FItem{
		Row:    yard.pickItemRow.ItemNoRow,
		Amount: int(yard.pickItemRow.ItemAmount),
	}, yard.itemDiff)

	yard.resPicks = append(yard.resPicks, co.FSummonEventPick{
		SlotIndex: int32(yard.pickIndex),
		ItemNo:    yard.pickItemRow.No,
	})

	return nil
}

func eventGazuaAfterTryOne(yard *fEventGazuaYard) error {
	// update slot
	slot := &yard.resSlots[yard.pickIndex]
	slot.PickCount++
	slot.PityCount = 0

	for i := range yard.resSlots {
		if i == yard.pickIndex {
			continue
		}

		slot := &yard.resSlots[i]
		row := yard.summonPackRow.SummonEventNoRows[i]
		// no pity slot
		if row.PityCount == 0 {
			continue
		}
		if slot.PityCount < row.PityCount-1 {
			slot.PityCount++
		}
	}

	// to log
	if yard.pickIndex == len(yard.resSlots)-1 {
		yard.gatta++
	}

	// reset pick
	yard.pickIndex = 0
	yard.pickSlotRow = nil
	yard.pickItemRow = nil

	return nil
}

func eventGazuaPickItem(yard *fEventGazuaYard) error {
	itemPackRow := yard.pickSlotRow.SummonEventItemPackNoRow
	if itemPackRow.Type == cms.SummonEventItemPackTypeSelect {
		for _, row := range itemPackRow.SummonEventItemNoRows {
			if row.No == yard.board.SelectedNo {
				yard.pickItemRow = row
				return nil
			}
		}
		return gErrNoSummonItem
	}

	// replace
	pickCount := yard.resSlots[yard.pickIndex].PickCount
	itemRows := itemPackRow.SummonEventItemNoRows

	if len(itemRows) == 1 {
		yard.pickItemRow = itemRows[0]
		return nil
	}
	for i, row := range itemRows {
		// first row's replace count is always 0 and following condition is always false
		if pickCount < row.ReplaceCount {
			yard.pickItemRow = itemRows[i-1]
			return nil
		}
	}

	// pick last
	yard.pickItemRow = itemRows[len(itemRows)-1]
	return nil
}

func applyEventGazua(yard *fEventGazuaYard) {
	// apply item diff
	witem.ApplyToInventory(yard.s, yard.itemDiff)

	// apply point
	yard.board.AccReward = yard.resAccReward

	// apply slots
	copy(yard.board.Slots, yard.resSlots)
}
*/
