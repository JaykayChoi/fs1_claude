package main

// FS1: 이전 프로젝트의 테스트 코드. 주석 처리된 패키지 의존으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fmt"
	"fs1/botm/kaiju"
	"fs1/cms"
	"fs1/common/color"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/world"
	"fs1/lobbyd/world/wunlock"
	"fs1/proto/c2l"
	"fs1/proto/co"
	"fs1/proto/l2c"
	"fs1/serr"
	"testing"
)

func TestSummon(t *testing.T) {
	oldCacheEnabled := gconf.CacheEnabled
	gconf.CheatBypassConsumeAd.Store(true)
	gconf.CacheEnabled = false
	defer func() {
		gconf.CheatBypassConsumeAd.Store(false)
		gconf.CacheEnabled = oldCacheEnabled
	}()

	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	mySummon := k.GetSummon()
	if mySummon == nil {
		t.Fatal(color.Red("no summon"))
	}

	if len(mySummon.Wass) != len(cms.SummonWasPackArr) {
		t.Fatalf(color.Red("invalid wass count: %d != %d"),
			len(mySummon.Wass), len(cms.SummonWasPackArr))
	}

	for i, was := range mySummon.Wass {
		if was.Exp != 0 {
			t.Fatalf(color.Red("invalid exp: %d"), was.Exp)
		}
		if was.Row.PackIndex != int32(i) {
			t.Fatalf(color.Red("invalid pack index: %d"), was.Row.PackIndex)
		}
	}

	if cms.SummonUnlockRow.WaveNoRow == nil {
		if err := kaiju.CheatToUnlock(k, cms.SummonUnlockRow); err != nil {
			t.Fatalf(color.Red("%v"), err)
		}
	} else {
		stageName := cms.SummonUnlockRow.WaveNoRow.AdvStageNoRow.Name
		difficulty := int(cms.SummonUnlockRow.ConditionValue1)
		t.Logf("summon unlock stage: difficulty %d %s", difficulty, stageName)

		k.AdvCreate()
		areaSeq, stageSeq, _ := cms.FromStageName(stageName)
		stageSeq--
		k.CheatAdvGoTo(difficulty, areaSeq, stageSeq)
		k.AdvWin(k.GetAdv().CurrentStageRow.No, false)
		t.Logf("current stage: %s", k.GetAdv().CurrentStageRow.Name)
		k.AdvWin(k.GetAdv().CurrentStageRow.No, false)
		t.Logf("current stage: %d %s", k.GetAdv().CurrentStageRow.No, k.GetAdv().CurrentStageRow.Name)
		canGo := cms.CanGoToStageOfDifficulty(difficulty, cms.SummonUnlockRow.WaveNoRow.AdvStageNo,
			k.GetAdv().HighestStageDiff, k.GetAdv().HighestStageNo)
		t.Logf("highest stage: %d canGo: %v", k.GetAdv().HighestStageNo, canGo)
		if canGo {
			t.Fatal(color.Red("should not be able to go to summon unlock stage"))
		}
		k.AdvWin(k.GetAdv().CurrentStageRow.No, false)

		if !wunlock.IsSummonUnlocked(k.Store()) {
			t.Fatal(color.Red("summon not unlocked"))
		}
	}

	for _, packRow := range cms.SummonWasPackArr {
		for _, costRow := range packRow.SummonCostNoRows {
			t.Run(fmt.Sprintf("SummonTest-pack%d-btn%d", packRow.No, costRow.BtnSeq), func(t *testing.T) {
				testSummonPackBtn(t, k, packRow, costRow)
			})
		}
	}

	k2, err := prepareDevCloneToPlay(k)
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	k2Summon := k2.GetSummon()
	for _, packRow := range cms.SummonWasPackArr {
		for _, costRow := range packRow.SummonCostNoRows {
			was := k2Summon.Wass[packRow.PackIndex]
			btn := &was.Buttons[costRow.BtnSeq-1]
			if btn.Count != 1 {
				t.Fatal(color.Red("btn count not saved"))
			}
			if was.Exp == 0 {
				t.Fatal(color.Red("exp not saved"))
			}
		}
	}

	oldResetCounter := k.SummonResetCounter()

	k2.CheatResetContent(cms.ResetContentSummon)
	{
		packRow := cms.SummonWasPackArr[0]
		costRow := kaiju.FindSummonCostOfHighCount(packRow)
		was := k2Summon.Wass[packRow.PackIndex]
		btn := &was.Buttons[costRow.BtnSeq-1]
		costAmount := costRow.Amount
		if costAmount > 0 {
			k2.ContinueOnNoError(func() { k2.CheatItem(costRow.ItemNoRow.No, int(costAmount)) })
		}

		packet := &c2l.FSummonWasGazua{
			ResetCounter: oldResetCounter,
			No:           packRow.No,
			BtnNo:        costRow.No,
			BtnCount:     btn.Count,
			CostAmount:   costAmount,
			CostAmount2:  0,
		}

		k2.ContinueOnNoError(func() { k2.SummonWasGazua(packet) })
		if k2.GetLastErr() == nil {
			t.Fatal(color.Red("summon after reset should fail"))
		}
		if k2.GetLastSerr() != serr.CodeSummonResetTime {
			t.Fatalf(color.Red("unexpected serr after reset summon: %v"), k2.GetLastErr())
		}
	}

	k2.SummonStatus()
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("summon status after reset: %v"), k2.GetLastErr())
	}

	k2Summon = k2.GetSummon()

	if oldResetCounter+1 != k2.SummonResetCounter() {
		t.Fatal(color.Red("reset counter not increased"))
	}

	for _, packRow := range cms.SummonWasPackArr {
		for _, costRow := range packRow.SummonCostNoRows {
			was := k2Summon.Wass[packRow.PackIndex]
			btn := &was.Buttons[costRow.BtnSeq-1]
			if btn.Count != 0 {
				t.Fatal(color.Red("btn count not reset"))
			}
		}
	}
}

func TestSummonLv(t *testing.T) {
	oldCacheEnabled := gconf.CacheEnabled
	gconf.CacheEnabled = false
	defer func() {
		gconf.CacheEnabled = oldCacheEnabled
	}()

	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	packRow := cms.SummonWasPackArr[0]
	costRow := kaiju.FindSummonCostOfHighCount(packRow)
	costAmount := costRow.Amount

	mySummon := k.GetSummon()
	was := mySummon.Wass[packRow.PackIndex]
	btn := &was.Buttons[costRow.BtnSeq-1]
	oldLv := was.Lv

	if oldLv != 1 {
		t.Fatalf(color.Red("invalid lv: %d"), oldLv)
	}

	kaiju.CheatToUnlock(k, cms.SummonUnlockRow)
	if err := kaiju.CheatToUnlock(k, packRow.UnlockNoRow); err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	for i := 0; i < 3; i++ {
		lvRow, _ := cms.GetSummonLv(packRow, was.Lv)

		requiredExp := int(lvRow.ExpAcc) - was.Exp
		requiredCount := (requiredExp / int(costRow.SummonCountMin)) + 1

		if costAmount > 0 {
			k.ContinueOnNoError(func() {
				k.CheatItem(costRow.ItemNoRow.No, int(costAmount)*requiredCount)
			})
		}

		for j := 0; j < requiredCount; j++ {
			packet := &c2l.FSummonWasGazua{
				ResetCounter: k.SummonResetCounter(),
				No:           packRow.No,
				BtnNo:        costRow.No,
				BtnCount:     btn.Count,
				CostAmount:   costAmount,
				CostAmount2:  0,
			}

			k.ContinueOnNoError(func() { k.SummonWasGazua(packet) })
		}
	}

	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("summon lv up: %v"), k.GetLastErr())
	}

	if was.Lv <= oldLv {
		t.Fatal(color.Red("summon lv not increased"))
	}

	k2, err := prepareDevCloneToPlay(k)
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	k2Summon := k2.GetSummon()

	dbLv := k2Summon.Wass[packRow.PackIndex].Lv
	if dbLv != was.Lv {
		t.Fatal(color.Red("summon lv not saved"))
	}
}

func TestSummonPity(t *testing.T) {
	oldCacheEnabled := gconf.CacheEnabled
	gconf.CheatBypassConsumeAd.Store(true)
	gconf.CacheEnabled = false
	defer func() {
		gconf.CheatBypassConsumeAd.Store(false)
		gconf.CacheEnabled = oldCacheEnabled
	}()

	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	if err := kaiju.CheatToUnlock(k, cms.SummonUnlockRow); err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	testedLvPacks := make(map[cms.FSummonLvPackNo]bool)

	mySummon := k.GetSummon()

	for _, packRow := range cms.SummonWasPackArr {
		lvRow := kaiju.FindFirstSummonLvOfPity(packRow)
		if lvRow == nil {
			continue
		}
		if _, ok := testedLvPacks[lvRow.SummonLvPackNo]; ok {
			continue
		}
		testedLvPacks[lvRow.SummonLvPackNo] = true

		kaiju.CheatToUnlock(k, packRow.UnlockNoRow)

		costRow := packRow.SummonCostNoRows[0]
		was := mySummon.Wass[packRow.PackIndex]
		btn := &was.Buttons[costRow.BtnSeq-1]
		costAmount := costRow.Amount
		if costAmount > 0 {
			k.CheatItem(costRow.ItemNoRow.No, int(costAmount))
		}

		lv := int(lvRow.Lv)
		exp := int(lvRow.ExpAcc) - 1 // one summon will increase lv
		pityCount := int(lvRow.PityCount)

		k.ContinueOnNoError(func() { k.CheatWasSetExp(packRow.No, exp) })
		k.ContinueOnNoError(func() { k.CheatWasSetPity(packRow.No, lv, pityCount) })

		packet := &c2l.FSummonWasGazua{
			ResetCounter: k.SummonResetCounter(),
			No:           packRow.No,
			BtnNo:        costRow.No,
			BtnCount:     btn.Count,
			CostAmount:   costAmount,
			CostAmount2:  0,
		}

		k.ContinueOnNoError(func() { k.SummonWasGazua(packet) })

		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("summon cheat of lv and pity: %v"), k.GetLastErr())
		}

		recv := k.LastL2cPacket().(*l2c.FSummonWasGazua)

		// check first item is the result of pity
		pityItem := &recv.DisplayResults[0]
		if !isItemInSummonItemPack(pityItem.No, lvRow.SummonItemPackNoRow) &&
			!shouldItemResetPity(pityItem.No) {
			t.Fatal(color.Red("pity item not found"))
		}
	}

	k2, err := prepareDevCloneToPlay(k)
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	k2Summon := k2.GetSummon()

	for _, packRow := range cms.SummonWasPackArr {
		was := k2Summon.Wass[packRow.PackIndex]
		lvRow := kaiju.FindFirstSummonLvOfPity(packRow)
		if lvRow == nil {
			continue
		}
		if was.Lv != int(lvRow.Lv)+1 {
			t.Fatal(color.Red("summon lv not saved"))
		}
	}
}

func TestSummonExchange(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	if err := kaiju.CheatToUnlock(k, cms.SummonUnlockRow); err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	for _, packRow := range cms.SummonWasPackArr {
		for _, costRow := range packRow.SummonCostNoRows {
			if costRow.Amount == 0 || costRow.Amount2 == 0 {
				continue
			}
			t.Run(fmt.Sprintf("SummonExchange-pack%d-btn%d", packRow.No, costRow.BtnSeq),
				func(t *testing.T) {
					testSummonPackExchange(t, k, packRow, costRow)
				})
		}
	}
}

// go test . -v -run ^TestSummonGlobal -long
func TestSummonGlobal(t *testing.T) {
	if !gLongTesting {
		t.Skip("long testing skipped")
	}

	summonPackRow := cms.DefaultSummonGlobalPackRow
	lastSlot := len(summonPackRow.SummonGlobalNoRows) - 1
	pityCount := summonPackRow.SummonGlobalNoRows[lastSlot].PityCount
	if pityCount == 0 {
		t.Fatal(color.Red("no pity count in last slot of default summon global pack"))
	}

	summonCount := pityCount + 1

	summon2Times := (summonCount / summonPackRow.SummonCount2) - 2
	summon1Times := (summonCount -
		(summon2Times * summonPackRow.SummonCount2)) / summonPackRow.SummonCount
	summon1Count := summon1Times * summonPackRow.SummonCount
	summon2Count := summon2Times * summonPackRow.SummonCount2
	summonCount = summon1Count + summon2Count
	cost1Amount := int(summonPackRow.Amount * summon1Times)
	cost2Amount := int(summonPackRow.Amount2 * summon2Times)

	oldCacheEnabled := gconf.CacheEnabled
	oldGlobalSummonWinFirst := gconf.GameRule.GlobalSummonWinFirst
	gconf.CacheEnabled = false
	gconf.GameRule.GlobalSummonWinFirst = true
	defer func() {
		gconf.CacheEnabled = oldCacheEnabled
		gconf.GameRule.GlobalSummonWinFirst = oldGlobalSummonWinFirst
	}()

	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	mySummon := k.GetSummon()
	if mySummon.Globals == nil {
		t.Fatal(color.Red("no summon globals"))
	}

	board := mySummon.FindGlobalBoard(cms.DefaultSummonGlobalPackRow.No)
	if board == nil {
		t.Fatal(color.Red("default summon global pack not found"))
	}

	t.Logf("%v preparing to try %d %d times / %d %d summons each time: total %d summons", nowString(),
		summon1Times, summon2Times, summonPackRow.SummonCount, summonPackRow.SummonCount2,
		summonCount)
	t.Logf("%v num slots %d pity of last slot %d", nowString(), lastSlot+1, pityCount)

	kaiju.CheatToUnlock(k, cms.SummonGlobalUnlockRow)
	k.ContinueOnNoError(func() { k.CheatItem(summonPackRow.ItemNo, cost1Amount) })
	k.ContinueOnNoError(func() { k.CheatItem(summonPackRow.Item2No, cost2Amount) })
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("%v"), k.GetLastErr())
	}

	t.Logf("%v summon starts", nowString())

	for i := range summon1Times {
		k.ContinueOnNoError(func() { k.SummonGlobalGazua(summonPackRow, true) })
		if i == 0 {
			t.Logf("%v last slot pick count of first summon: %d", nowString(),
				board.Slots[lastSlot].PickCount)
		}
	}
	for range summon2Times {
		k.ContinueOnNoError(func() { k.SummonGlobalGazua(summonPackRow, false) })
	}

	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("%v"), k.GetLastErr())
	}
	t.Logf("%v summon ended", nowString())

	slots := board.Slots
	totalPickCount := int32(0)
	for i := range slots {
		slot := &slots[i]
		totalPickCount += slot.PickCount
	}
	if totalPickCount != int32(summonCount) {
		t.Fatalf(color.Red("total pick count of slots mismatch: %d != %d"), totalPickCount, summonCount)
	}
	t.Logf("%v last slot pick count: %d", nowString(), slots[lastSlot].PickCount)
	if slots[lastSlot].PityCount >= int32(pityCount) {
		t.Fatalf(color.Red("pity count of last slot not reset: %d >= %d"),
			slots[lastSlot].PityCount, pityCount)
	}

	t.Logf("%v verified slot picks", nowString())

	itemPackRow := summonPackRow.SelectedNoRow.SummonEventItemPackNoRow
	if len(itemPackRow.SummonEventItemNo) > 1 {
		t.Logf("%v changing summon item %d times", nowString(), len(itemPackRow.SummonEventItemNo)-1)
		for i := 1; i < len(itemPackRow.SummonEventItemNo); i++ {
			itemNo := itemPackRow.SummonEventItemNo[i]
			k.SummonGlobalSelectSummonItem(summonPackRow, itemNo)
			if board.SelectedNo != itemNo {
				t.Fatalf(color.Red("changing selected no failed: %d != %d"), board.SelectedNo, itemNo)
			}
		}
	}

	k2, err := prepareDevCloneToPlay(k)
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	k2Summon := k2.GetSummon()
	board = k2Summon.FindGlobalBoard(cms.DefaultSummonGlobalPackRow.No)
	if board == nil {
		t.Fatal(color.Red("default summon global pack not found"))
	}

	selectedNo := itemPackRow.SummonEventItemNo[len(itemPackRow.SummonEventItemNo)-1]
	if board.SelectedNo != selectedNo {
		t.Fatal(color.Red("summon global selected no not saved"))
	}

	k2Slots := board.Slots
	for i := range k2Slots {
		slot := &k2Slots[i]
		origSlot := &slots[i]
		if slot.PickCount != origSlot.PickCount {
			t.Fatalf(color.Red("slot %d pick count not saved: %d != %d"),
				i, slot.PickCount, origSlot.PickCount)
		}
		if slot.PityCount != origSlot.PityCount {
			t.Fatalf(color.Red("slot %d pity count not saved: %d != %d"),
				i, slot.PityCount, origSlot.PityCount)
		}
	}
}

func testSummonPackBtn(t *testing.T, k *kaiju.FKaiju,
	packRow *cms.FSummonWasPackRow, costRow *cms.FSummonCostRow) {

	kaiju.CheatToUnlock(k, cms.SummonUnlockRow)
	kaiju.CheatToUnlock(k, packRow.UnlockNoRow)

	mySummon := k.GetSummon()
	was := mySummon.Wass[packRow.PackIndex]
	costAmount := costRow.Amount
	amountOfCostItemBefore := 0
	if costAmount > 0 {
		k.CheatItem(costRow.ItemNoRow.No, int(costAmount))
		amountOfCostItemBefore = k.CountItem(costRow.ItemNoRow.No)
	}

	totalItemsBefore := k.CountTotalItems()

	btn := &was.Buttons[costRow.BtnSeq-1]
	expectedSummonCount := world.CalcSummonCount(costRow, btn.Count)
	oldBtnCount := btn.Count

	// this is first try for every summon
	// no worry about daily limit

	packet := &c2l.FSummonWasGazua{
		ResetCounter: k.SummonResetCounter(),
		No:           packRow.No,
		BtnNo:        costRow.No,
		BtnCount:     btn.Count,
		CostAmount:   costAmount,
		CostAmount2:  0,
	}

	k.ContinueOnNoError(func() { k.SummonWasGazua(packet) })

	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("summon was gazua: %v"), k.GetLastErr())
	}

	if btn.Count != oldBtnCount+1 {
		t.Fatal(color.Red("summon btn count not increased"))
	}

	recv := k.LastL2cPacket().(*l2c.FSummonWasGazua)

	amountOfCostItemAfter := 0
	if costAmount > 0 {
		amountOfCostItemAfter = k.CountItem(costRow.ItemNoRow.No)
	}

	totalItemsAfter := k.CountTotalItems()

	if amountOfCostItemAfter != amountOfCostItemBefore-int(costAmount) {
		t.Logf("display results: %d", len(recv.DisplayResults))
		costReturned := false
		for _, item := range recv.DisplayResults {
			t.Logf("item: %d amount: %d", item.No, item.Amount)
			if item.No == costRow.ItemNoRow.No {
				costReturned = true
			}
		}
		if !costReturned {
			t.Fatalf(color.Red("summon count unexpected: %d != %d"),
				len(recv.DisplayResults), expectedSummonCount)
		}
	}

	if expectedSummonCount != len(recv.DisplayResults) {
		t.Fatalf(color.Red("summon count unexpected: %d != %d"),
			len(recv.DisplayResults), expectedSummonCount)
	}

	summonAmount := 0
	for _, dr := range recv.DisplayResults {
		summonAmount += int(dr.Amount)
	}

	if totalItemsAfter != totalItemsBefore+summonAmount-int(costAmount) {
		t.Fatal(color.Red("summon items not added"))
	}
}

func testSummonPackExchange(t *testing.T, k *kaiju.FKaiju,
	packRow *cms.FSummonWasPackRow, costRow *cms.FSummonCostRow) {

	kaiju.CheatToUnlock(k, packRow.UnlockNoRow)

	exchangeAmount := int(costRow.ExchangeRate * costRow.Amount)
	amountOfCostItemBefore := k.CountItem(costRow.ItemNoRow.No)

	k.CheatItem(costRow.Item2NoRow.No, exchangeAmount)
	amountOfCostItem2Before := k.CountItem(costRow.Item2NoRow.No)

	from := &co.FStackDropItem{
		No:     costRow.Item2NoRow.No,
		Amount: cms.FI64Id(exchangeAmount),
	}

	to := &co.FStackDropItem{
		No:     costRow.ItemNoRow.No,
		Amount: cms.FI64Id(costRow.Amount),
	}

	k.ContinueOnNoError(func() { k.SummonWasExchange(packRow.No, costRow.No, from, to) })

	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("summon was exchange: %v"), k.GetLastErr())
	}

	amountOfCostItemAfter := k.CountItem(costRow.ItemNoRow.No)
	amountOfCostItem2After := k.CountItem(costRow.Item2NoRow.No)

	if amountOfCostItemAfter != amountOfCostItemBefore+int(costRow.Amount) {
		t.Fatal(color.Red("summon was exchange: item not increased"))
	}

	if amountOfCostItem2After != amountOfCostItem2Before-exchangeAmount {
		t.Fatal(color.Red("summon was exchange: item2 not decreased"))
	}
}

func isItemInSummonItemPack(no cms.FItemNo, pack *cms.FSummonItemPackRow) bool {
	for _, item := range pack.SummonItemNoRows {
		if item.SummonItemNo == no {
			return true
		}
	}
	return false
}

func shouldItemResetPity(no cms.FItemNo) bool {
	for _, item := range cms.SummonItemArr {
		if item.SummonItemNo == no && item.UsePity {
			return true
		}
	}

	return false
}
*/
