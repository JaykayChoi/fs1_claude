package summon

/*
import (
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world"
	"fs1/lobbyd/world/witem"
	"fs1/lobbyd/world/wtrack"
	"fs1/proto/c2l"
	"fs1/proto/co"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

type fGazuaYard struct {
	// input, set by validateGazuaPacket
	c           *gin.Context
	s           *session.FSession
	was         *genv.FWas
	packRow     *cms.FSummonWasPackRow
	costRow     *cms.FSummonCostRow
	btn         *co.FSummonBtn
	costAmount  int
	costAmount2 int

	// intermediate
	summonCount int
	lvWasRow    *cms.FSummonWasRow
	lvRow       *cms.FSummonLvRow
	pityLvRow   *cms.FSummonLvRow
	winPack     *cms.FSummonItemPackRow
	winItem     *cms.FSummonItemRow
	usePityPack bool

	// for debugging or information
	isPityReset bool
	isLvUp      bool

	// output
	itemDiff       *genv.FItemDiff
	trackDiff      *genv.FTrackDiff
	resItems       []co.FStackDropItem
	exchangedItems []co.FExchangedSummonItem
	resButtons     [cms.SummonBtnSeqMax]co.FSummonBtn
	resBtnIndex    int
	resExp         int
	resLv          int
	resPityCount   int
	resPityLv      int
	err            error
}

func handleWasGazua(c *gin.Context) {
	packet := &c2l.FSummonWasGazua{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	yard := validateGazuaPacket(c, packet)
	if yard == nil {
		return
	}

	if err := consumeGazua(yard); err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}

	gazua(yard)

	if yard.err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, yard.err)
		return
	}

	trackingType, ok := cms.MapSummonCategoryToTrackingType(yard.packRow.SummonCategoryType)
	if ok {
		wtrack.AccumulateToDiff(yard.s, trackingType, yard.summonCount, 0, 0, yard.trackDiff)
	}

	if err := wdb.SaveSummonWasLv(&wdb.FSaveSummonWasLv{
		FSaveSummonWas: &wdb.FSaveSummonWas{
			UserId:       yard.s.UserId(),
			WasNo:        yard.packRow.No,
			ResetCounter: yard.was.ResetCounter, // TODO
			Buttons:      &yard.resButtons,
			IsWasLoaded:  yard.was.IsWasLoaded,
		},
		LvNo:       yard.packRow.SummonLvPackNoRow.No,
		ItemDiff:   yard.itemDiff,
		TrackDiff:  yard.trackDiff,
		Lv:         yard.resLv,
		Exp:        yard.resExp,
		PityCount:  yard.resPityCount,
		PityLv:     yard.resPityLv,
		IsLvLoaded: yard.was.IsLvLoaded,
	}); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	applyGazua(yard)

	rtutil.Log(c, zapper.Int("PackNo", int(packet.No)), zapper.Int("BtnNo", int(packet.BtnNo)),
		zapper.Int("SummonLv", yard.resLv), zapper.Int("SummonExp", yard.resExp))

	out := &l2c.FSummonWasGazua{
		No:              packet.No,
		BtnNo:           packet.BtnNo,
		BtnCount:        yard.btn.Count,
		BtnAccCount:     yard.btn.AccCount,
		DisplayResults:  yard.resItems,
		ExchagedResults: yard.exchangedItems,
		ItemDiff:        witem.ItemDiffToProtoItems(yard.s, yard.itemDiff),
		FestivalDiff:    genv.ToProtoFestivalsFromDiff(yard.trackDiff.Festival),
		Lv:              int32(yard.resLv),
		Exp:             int32(yard.resExp),
		TrackDiff:       genv.ToProtoTrackDiff(yard.trackDiff),
	}

	c.JSON(http.StatusOK, out)
}

func validateGazuaPacket(c *gin.Context, packet *c2l.FSummonWasGazua) *fGazuaYard {
	vYard := validateWasPacket(c, packet.No, packet.BtnNo, int(packet.ResetCounter))
	if vYard == nil {
		return nil
	}

	if vYard.btn.Count != packet.BtnCount {
		rtutil.JsonSerr(c, serr.CodeSummonDuplicateAction)
		return nil
	}

	if vYard.costRow.DailyLimit > 0 && vYard.btn.Count >= vYard.costRow.DailyLimit {
		rtutil.JsonSerr(c, serr.CodeSummonDailyLimit)
		return nil
	}

	if !validateGazuaCost(vYard.costRow, packet) {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return nil
	}

	return &fGazuaYard{
		c:            c,
		s:            vYard.s,
		was:          vYard.was,
		packRow:      vYard.packRow,
		costRow:      vYard.costRow,
		btn:          vYard.btn,
		costAmount:   int(packet.CostAmount),
		costAmount2:  int(packet.CostAmount2),
		itemDiff:     genv.NewItemDiff(),
		trackDiff:    genv.NewTrackDiff(vYard.s, cms.QuestDomainGlobal),
		resButtons:   vYard.was.Buttons,
		resBtnIndex:  int(vYard.costRow.BtnSeq) - 1,
		resExp:       vYard.was.Exp,
		resLv:        vYard.was.Lv,
		resPityCount: vYard.was.PityCount,
		resPityLv:    vYard.was.PityLv,
	}
}

func validateGazuaCost(costRow *cms.FSummonCostRow, packet *c2l.FSummonWasGazua) bool {
	required := costRow.Amount
	if required == 0 {
		return (packet.CostAmount == 0 && packet.CostAmount2 == 0)
	}

	provided := packet.CostAmount
	if provided == required {
		return packet.CostAmount2 == 0
	}
	if provided < 0 {
		return false
	}

	if costRow.Amount2 == 0 {
		return packet.CostAmount2 == 0
	}

	if packet.CostAmount2 <= 0 {
		return false
	}
	if packet.CostAmount2%costRow.ExchangeRate != 0 {
		return false
	}

	provided += packet.CostAmount2 / costRow.ExchangeRate
	return provided == required
}

func consumeGazua(yard *fGazuaYard) *serr.FError {
	if yard.costAmount+yard.costAmount2 == 0 {
		if yard.costRow.PayType == cms.PayTypeFree {
			return nil
		}
		err := world.ConsumeAd(yard.s)
		if err != nil {
			return serr.New(serr.CodeUnavailable, err)
		}
		return nil
	}

	myInven := yard.s.Store().Inven
	diff := yard.itemDiff

	if yard.costAmount > 0 {
		consumeItem := witem.GetStackable(myInven, yard.costRow.ItemNo)
		if consumeItem == nil {
			return serr.New(serr.CodeInsufficientItem, nil)
		}

		witem.ConsumeStackItemToDiff(consumeItem, yard.costAmount, diff)
		if err := witem.ValidateDiff(yard.c, yard.s, diff); err != nil {
			return err
		}

		wtrack.AccumulateToDiff(yard.s, cms.TrackingTypeSpendItem, yard.costAmount,
			int(consumeItem.Row.No), 0, yard.trackDiff)
	}

	if yard.costAmount2 > 0 {
		consumeItem := witem.GetStackable(myInven, yard.costRow.Item2No)
		if consumeItem == nil {
			return serr.New(serr.CodeInsufficientItem, nil)
		}

		witem.ConsumeStackItemToDiff(consumeItem, yard.costAmount2, diff)
		if err := witem.ValidateDiff(yard.c, yard.s, diff); err != nil {
			return err
		}

		wtrack.AccumulateToDiff(yard.s, cms.TrackingTypeSpendItem, yard.costAmount2,
			int(consumeItem.Row.No), 0, yard.trackDiff)
	}

	yard.itemDiff = diff
	return nil
}

func gazua(yard *fGazuaYard) {
	gazuaDecideCount(yard)

	if yard.err = gazuaDecideSummonLv(yard); yard.err != nil {
		return
	}

	if yard.err = gazuaDecidePityLv(yard); yard.err != nil {
		return
	}

	for i := 0; i < yard.summonCount; i++ {
		yard.err = gazuaTryOne(yard)
		if yard.err != nil {
			return
		}
	}

	if err := witem.ValidateDiff(yard.c, yard.s, yard.itemDiff); err != nil {
		yard.err = err
		return
	}

	gazuaAfterAllTry(yard)
}

func applyGazua(yard *fGazuaYard) {
	witem.ApplyToInventory(yard.s, yard.itemDiff)
	wtrack.ApplyTrackDiff(yard.s, yard.trackDiff)
	btnIndex := yard.costRow.BtnSeq - 1
	yard.btn.Count = yard.resButtons[btnIndex].Count
	yard.btn.AccCount = yard.resButtons[btnIndex].AccCount
	yard.was.Lv = yard.resLv
	yard.was.Exp = yard.resExp
	yard.was.PityCount = yard.resPityCount
	yard.was.PityLv = yard.resPityLv
	yard.was.IsWasLoaded = true
	yard.was.IsLvLoaded = true
}

func gazuaDecideCount(yard *fGazuaYard) {
	yard.summonCount = world.CalcSummonCount(yard.costRow, yard.btn.AccCount)
	yard.resItems = make([]co.FStackDropItem, 0, yard.summonCount)
	yard.exchangedItems = make([]co.FExchangedSummonItem, 0)
}

func gazuaDecideSummonLv(yard *fGazuaYard) error {
	lvGradePacks := yard.packRow.SummonWasNoRows
	if yard.resLv > len(lvGradePacks) {
		yard.lvWasRow = lvGradePacks[len(lvGradePacks)-1]
	} else {
		yard.lvWasRow = lvGradePacks[yard.resLv-1]
	}

	lvRow, err := cms.GetSummonLv(yard.packRow, yard.resLv)
	if err != nil {
		return err
	}

	yard.lvRow = lvRow

	return nil
}

func gazuaDecidePityLv(yard *fGazuaYard) error {
	lvRow, err := cms.GetSummonLv(yard.packRow, yard.resPityLv)
	if err != nil {
		return err
	}

	yard.pityLvRow = lvRow

	return nil
}

func gazuaTryOne(yard *fGazuaYard) error {
	if err := gazuaDecideWinPack(yard); err != nil {
		return err
	}

	if err := gazuaWinOne(yard); err != nil {
		return err
	}

	return gazuaAfterTryOne(yard)
}

func gazuaDecideWinPack(yard *fGazuaYard) error {
	if yard.pityLvRow.PityCount > 0 && yard.resPityCount >= int(yard.pityLvRow.PityCount) {
		yard.winPack = yard.pityLvRow.SummonItemPackNoRow
		yard.usePityPack = true
		return nil
	}

	dice := gInterimRng.Index10M(yard.lvWasRow.GradeWeights)
	yard.winPack = yard.lvWasRow.SummonWasGradeRatioNoRows[dice].SummonItemPackNoRow

	return nil
}

func needDropItemExchange(yard *fGazuaYard, itemRow *cms.FSummonItemRow) bool {
	if itemRow.ExchangeItemNoRow == nil {
		return false
	}

	if _, ok := yard.s.Store().Inven.MapByItemNo[itemRow.SummonItemNo]; ok {
		return true
	}
	for _, v := range yard.resItems {
		if v.No == itemRow.SummonItemNo {
			return true
		}
	}
	return false
}

func gazuaWinOne(yard *fGazuaYard) error {
	dice := gFinalRng.Index10M(yard.winPack.Weights)
	itemRow := yard.winPack.SummonItemNoRows[dice]

	var amount int
	if itemRow.AmountMin != itemRow.AmountMax {
		amount = gInterimRng.RangeInc(int(itemRow.AmountMin), int(itemRow.AmountMax))
	} else {
		amount = int(itemRow.AmountMin)
	}

	cand := &genv.FItem{
		Row:    itemRow.SummonItemNoRow,
		Amount: amount,
	}

	if needDropItemExchange(yard, itemRow) {
		// 실제 지급하는 아이템 교체하기
		cand.Row = itemRow.ExchangeItemNoRow
		cand.Amount = int(itemRow.ExchangeItemAmount)
		// 교체된 소환 아이템 정보
		exchanged := &co.FExchangedSummonItem{
			Slot:         int32(len(yard.resItems)),
			SummonItemNo: itemRow.No,
		}
		// ui 출력시 원본 아이템에서 수정된 아이템을 추론할 수 있는 정보
		yard.exchangedItems = append(yard.exchangedItems, *exchanged)
	}

	// 메모리에 적용할 최종 결과인 수정된 아이템
	witem.IncItemGroupToDiff(yard.s, cand, yard.itemDiff)

	// ui 출력에 사용할 원본 아이템 정보
	yard.resItems = append(yard.resItems, co.FStackDropItem{
		No:     itemRow.SummonItemNo,
		Amount: cms.FI64Id(amount),
	})

	yard.winItem = itemRow
	return nil
}

func gazuaAfterTryOne(yard *fGazuaYard) error {
	if err := gazuaPityCountAfterTryOne(yard); err != nil {
		return err
	}

	if err := gazuaExpAfterTryOne(yard); err != nil {
		return err
	}

	if err := gazuaPityLvAfterTryOne(yard); err != nil {
		return err
	}

	yard.winItem = nil
	yard.winPack = nil
	yard.usePityPack = false
	yard.isPityReset = false
	yard.isLvUp = false

	return nil
}

func gazuaAfterAllTry(yard *fGazuaYard) {
	yard.resButtons[yard.resBtnIndex].Count = yard.btn.Count + 1
	yard.resButtons[yard.resBtnIndex].AccCount = yard.btn.AccCount + 1
}

func gazuaPityCountAfterTryOne(yard *fGazuaYard) error {
	if yard.usePityPack {
		yard.resPityCount = 0
		yard.isPityReset = true
		return nil
	}

	if yard.lvRow.PityCount == 0 {
		return nil
	}

	if yard.winItem.UsePity == true {
		yard.resPityCount = 0
		yard.isPityReset = true
		return nil
	}

	yard.resPityCount++
	return nil
}

func gazuaExpAfterTryOne(yard *fGazuaYard) error {
	yard.resExp += 1
	newLv := int(cms.GetSummonLvByExp(yard.packRow, int(yard.resExp)).Lv)
	if newLv == yard.resLv {
		return nil
	}

	yard.resLv = newLv
	yard.isLvUp = true

	return gazuaDecideSummonLv(yard)
}

func gazuaPityLvAfterTryOne(yard *fGazuaYard) error {
	oldLv := yard.resPityLv
	newLv := yard.resLv

	if oldLv == newLv {
		return nil
	}

	if yard.resPityCount != 0 && yard.pityLvRow.PityCount > 0 {
		// keep pity lv
		return nil
	}

	yard.resPityLv = newLv
	return gazuaDecidePityLv(yard)
}
*/
