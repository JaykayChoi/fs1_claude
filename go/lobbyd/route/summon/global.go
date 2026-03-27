package summon

/*
import (
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/gconf"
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
	"time"

	"github.com/gin-gonic/gin"
)

type fGlobalYard struct {
	c     *gin.Context
	s     *session.FSession
	inven *genv.FInven
	board *genv.FSummonGlobalBoard
}

type fGlobalGazuaYard struct {
	*fGlobalYard

	toSelectedRow *cms.FSummonEventItemRow
	itemDiff      *genv.FItemDiff
	costItemRow   *cms.FItemRow
	costAmount    int
	summonCount   int
	accPickCount  int

	pickIndex   int
	pickSlotRow *cms.FSummonGlobalRow
	pickItemRow *cms.FSummonEventItemRow

	trackDiff *genv.FTrackDiff

	err      error
	resSlots []co.FSummonEventSlot
	resPicks []co.FSummonEventPick
	gatta    int
}

type fGlobalSelectSummonItemYard struct {
	*fGlobalYard

	toSelectedRow *cms.FSummonEventItemRow
}

func handleGlobalGazua(c *gin.Context) {
	packet := &c2l.FSummonGlobalGazua{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	yard := validateGlobalGazuaPacket(c, packet)
	if yard == nil {
		return
	}

	if err := consumeGlobalGazua(yard); err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}

	globalGazua(yard)

	if yard.err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, yard.err)
		return
	}

	if err := wdb.UpdateSummonGlobal(&wdb.FSaveSummonGlobal{
		UserId:     yard.s.UserId(),
		ItemDiff:   yard.itemDiff,
		PackNo:     yard.board.Row.No,
		Slots:      yard.resSlots,
		SelectedNo: yard.toSelectedRow.No,
		TrackDiff:  yard.trackDiff,
	}); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	applyGlobalGazua(yard)

	rtutil.Log(c, zapper.Int("Gatta", yard.gatta), zapper.Int("AccPickCount", yard.accPickCount))

	out := &l2c.FSummonGlobalGazua{
		PackNo:       yard.board.Row.No,
		SummonGlobal: genv.ToProtoSummonGlobal(yard.board),
		Picks:        yard.resPicks,
		ItemDiff:     witem.ItemDiffToProtoItems(yard.s, yard.itemDiff),
		TrackDiff:    genv.ToProtoTrackDiff(yard.trackDiff),
	}

	c.JSON(http.StatusOK, out)
}

func handleGlobalSelectSummonItem(c *gin.Context) {
	packet := &c2l.FSummonGlobalSelectSummonItem{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	yard := validateGlobalSelectSummonItemPacket(c, packet)
	if yard == nil {
		return
	}

	if err := wdb.SelectSummonGlobalSummonItem(yard.s.UserId(), yard.board.Row.No,
		yard.toSelectedRow.No); err != nil {

		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	yard.board.SelectedNo = yard.toSelectedRow.No

	out := &l2c.FSummonGlobalSelectSummonItem{
		PackNo:     yard.board.Row.No,
		SelectedNo: yard.toSelectedRow.No,
	}

	c.JSON(http.StatusOK, out)
}

func validateGlobalGazuaPacket(c *gin.Context, packet *c2l.FSummonGlobalGazua) *fGlobalGazuaYard {
	vYard := validateGlobalPacket(c, packet.PackNo)
	if vYard == nil {
		return nil
	}

	board := vYard.board
	toSelectedNo := packet.SelectedNo
	if toSelectedNo.IsInvalid() {
		toSelectedNo = board.SelectedNo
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
	if toSelectedRow.ReleaseDate.After(time.Now()) {
		rtutil.JsonSerrWithError(c, serr.CodeUnusablePeriod, gErrUnreleasedSummonItem)
		return nil
	}
	if toSelectedRow.ItemNoRow.MateNoRow != nil {
		if toSelectedRow.ItemNoRow.MateNoRow.ReleaseDate.After(time.Now()) {
			rtutil.JsonSerrWithError(c, serr.CodeUnusablePeriod, gErrUnreleasedMate)
			return nil
		}
	}

	costItemRow, summonCount := validateGlobalGazuaCost(vYard.board.Row, packet)
	if costItemRow == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, gErrGazuaCostMismatch)
		return nil
	}

	accPickCount := 0
	for i := range vYard.board.Slots {
		accPickCount += int(vYard.board.Slots[i].PickCount)
	}

	return &fGlobalGazuaYard{
		fGlobalYard:   vYard,
		toSelectedRow: toSelectedRow,
		costItemRow:   costItemRow,
		costAmount:    int(packet.CostAmount),
		summonCount:   summonCount,
		accPickCount:  accPickCount,
		itemDiff:      genv.NewItemDiff(),
		resSlots:      slices.Clone(vYard.board.Slots),
		resPicks:      make([]co.FSummonEventPick, 0, summonCount),
		trackDiff:     genv.NewTrackDiff(vYard.s, cms.QuestDomainGlobal),
	}
}

func validateGlobalSelectSummonItemPacket(c *gin.Context,
	packet *c2l.FSummonGlobalSelectSummonItem) *fGlobalSelectSummonItemYard {

	vYard := validateGlobalPacket(c, packet.PackNo)
	if vYard == nil {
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
	if toSelectedRow.ReleaseDate.After(time.Now()) {
		rtutil.JsonSerrWithError(c, serr.CodeUnusablePeriod, gErrUnreleasedSummonItem)
		return nil
	}
	if toSelectedRow.ItemNoRow.MateNoRow != nil {
		if toSelectedRow.ItemNoRow.MateNoRow.ReleaseDate.After(time.Now()) {
			rtutil.JsonSerrWithError(c, serr.CodeUnusablePeriod, gErrUnreleasedMate)
			return nil
		}
	}

	return &fGlobalSelectSummonItemYard{
		fGlobalYard:   vYard,
		toSelectedRow: toSelectedRow,
	}
}

func validateGlobalPacket(c *gin.Context, packNo cms.FSummonGlobalPackNo) *fGlobalYard {
	s := session.Default(c)

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return nil
	}

	if !wunlock.IsSummonGlobalUnlocked(s.Store()) {
		rtutil.JsonSerr(c, serr.CodeUnlockFirst)
		return nil
	}

	mySummon := s.Store().Summon
	board := mySummon.FindGlobalBoard(packNo)
	if board == nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, gErrNoSummonPack)
		return nil
	}

	return &fGlobalYard{
		c:     c,
		s:     s,
		inven: s.Store().Inven,
		board: board,
	}
}

func validateGlobalGazuaCost(packRow *cms.FSummonGlobalPackRow,
	packet *c2l.FSummonGlobalGazua) (*cms.FItemRow, int) {

	if packRow.ItemNo == packet.CostItemNo && packRow.Amount == packet.CostAmount {
		return packRow.ItemNoRow, int(packRow.SummonCount)
	}

	if packRow.Item2No == packet.CostItemNo && packRow.Amount2 == packet.CostAmount {
		return packRow.Item2NoRow, int(packRow.SummonCount2)
	}

	return nil, 0
}

func consumeGlobalGazua(yard *fGlobalGazuaYard) *serr.FError {
	consumeItem := witem.GetStackable(yard.inven, yard.costItemRow.No)
	if consumeItem == nil {
		return serr.New(serr.CodeInsufficientItem, nil)
	}

	witem.ConsumeStackItemToDiff(consumeItem, yard.costAmount, yard.itemDiff)
	if err := witem.ValidateDiff(yard.c, yard.s, yard.itemDiff); err != nil {
		return err
	}

	wtrack.AccumulateToDiff(yard.s, cms.TrackingTypeSpendItem, yard.costAmount,
		int(yard.costItemRow.No), 0, yard.trackDiff)

	return nil
}

func globalGazua(yard *fGlobalGazuaYard) {
	// coding mistake would cause panic
	yard.pickIndex = -1

	for range yard.summonCount {
		yard.err = globalGazuaTryOne(yard)
		if yard.err != nil {
			return
		}
	}

	// give bonus items in batch
	packRow := yard.board.Row
	if packRow.BonusItemNoRow != nil {
		witem.IncItemGroupToDiff(yard.s, &genv.FItem{
			Row:    packRow.BonusItemNoRow,
			Amount: int(packRow.BonusItemAmount * int32(yard.summonCount)),
		}, yard.itemDiff)

		if err := witem.ValidateDiff(yard.c, yard.s, yard.itemDiff); err != nil {
			yard.err = err
		}
	}
}

func globalGazuaTryOne(yard *fGlobalGazuaYard) error {
	if err := globalGazuaPickSlot(yard); err != nil {
		return err
	}

	if err := globalGazuaWinOne(yard); err != nil {
		return err
	}

	return globalGazuaAfterTryOne(yard)
}

func globalGazuaPickSlot(yard *fGlobalGazuaYard) error {
	// check 1st time win for tutorial or guild
	if yard.accPickCount == 0 && gconf.GameRule.GlobalSummonWinFirst {
		yard.pickIndex = len(yard.resSlots) - 1
		yard.pickSlotRow = yard.board.Row.SummonGlobalNoRows[yard.pickIndex]
		return nil
	}

	// check pity slot
	for i := len(yard.resSlots) - 1; i >= 0; i-- {
		slot := &yard.resSlots[i]
		row := yard.board.Row.SummonGlobalNoRows[i]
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

	yard.pickIndex = gGlobalGazuaRng.IndexWithTotal(int(yard.board.Row.TotalWeight),
		yard.board.Row.Weights)
	yard.pickSlotRow = yard.board.Row.SummonGlobalNoRows[yard.pickIndex]

	return nil
}

func globalGazuaWinOne(yard *fGlobalGazuaYard) error {
	if err := globalGazuaPickItem(yard); err != nil {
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

func globalGazuaAfterTryOne(yard *fGlobalGazuaYard) error {
	yard.accPickCount++

	// update slot
	slot := &yard.resSlots[yard.pickIndex]
	slot.PickCount++
	slot.PityCount = 0

	for i := range yard.resSlots {
		if i == yard.pickIndex {
			continue
		}

		slot := &yard.resSlots[i]
		row := yard.board.Row.SummonGlobalNoRows[i]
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

func globalGazuaPickItem(yard *fGlobalGazuaYard) error {
	itemPackRow := yard.pickSlotRow.SummonEventItemPackNoRow
	if itemPackRow.Type == cms.SummonEventItemPackTypeSelect {
		for _, row := range itemPackRow.SummonEventItemNoRows {
			if row.No == yard.toSelectedRow.No {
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

func applyGlobalGazua(yard *fGlobalGazuaYard) {
	// apply item diff
	witem.ApplyToInventory(yard.s, yard.itemDiff)

	// apply slots
	copy(yard.board.Slots, yard.resSlots)

	yard.board.SelectedNo = yard.toSelectedRow.No

	wtrack.ApplyTrackDiff(yard.s, yard.trackDiff)
}
*/
