package main

// FS1: 치트 테스트 코드. 존재하는 CMS 심볼을 사용하는 테스트만 활성화.
// TestCheatItem, TestLvUpByCheatItem, TestCheatUniqueItem:
//   cms.ItemNoMonCore, cms.ItemNoExp, cms.ItemNoAdRemover, cms.Equip, GetEquipItem,
//   CheatNewSeasonPass 등 미구현 심볼 사용으로 주석 유지.

import (
	"fs1/cms"
	"fs1/common/color"
	"testing"
)

// FS1: TestLvUpByCheatItem — cms.ItemNoExp 미구현
// FS1: TestCheatUniqueItem — cms.ItemNoAdRemover, CheatNewSeasonPass 미구현
// FS1: TestAdvGoTo — adv 시스템 미구현
// FS1: TestClearHunt — hunt 시스템 미구현
// FS1: TestHackAdvStage, TestHackAntMagic — ranking 시스템 미구현

func TestCheatItem(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	// FS1: cms.ItemNoMonCore 미구현 → cms.ItemNoGold 사용
	countBefore := k.CountItem(cms.ItemNoGold)

	k.CheatItem(cms.ItemNoGold, 123)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat/item inc req failed: %v"), k.GetLastErr())
	}

	countAfter := k.CountItem(cms.ItemNoGold)
	if countAfter != countBefore+123 {
		t.Fatalf(color.Red("cheat/item inc unexpected: %v"), k.GetLastErr())
	}

	countBefore = countAfter

	k.CheatItem(cms.ItemNoGold, -9)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat/item dec req failed: %v"), k.GetLastErr())
	}

	countAfter = k.CountItem(cms.ItemNoGold)
	if countAfter != countBefore-9 {
		t.Fatalf(color.Red("cheat/item dec unexpected: %v"), k.GetLastErr())
	}

	// FS1: cms.Equip, GetEquipItem 미구현으로 장비 테스트 주석 처리
	/*
		const sampleWand = 5
		countBefore = k.CountItem(sampleWand)
		itemNo := cms.Equip[sampleWand].ItemNo
		k.CheatItemLv(itemNo, 10, 20)
		sampleWandItem := k.GetEquipItem(sampleWand)
		if sampleWandItem == nil {
			t.Fatalf(color.Red("wand not found: no %d"), sampleWand)
		}
		if sampleWandItem.Lv != 20 {
			t.Fatal(color.Red("wand lv unexpected"))
		}
		if sampleWandItem.Amount != countBefore+10 {
			t.Fatal(color.Red("wand amount unexpected"))
		}
	*/
}

// func TestLvUpByCheatItem(t *testing.T) {
// 	k, err := prepareDevToPlay()
// 	if err != nil {
// 		t.Fatalf(color.Red("%v"), err)
// 	}

// 	if !gKeepTestDb {
// 		defer removeKaijuFromDb(k)
// 	}

// 	oldLvRow := k.GetUser().LvRow
// 	if oldLvRow.Lv != 1 {
// 		t.Fatal(color.Red("first level should be 1"))
// 	}

// 	k.CheatItem(cms.ItemNoExp, int(oldLvRow.Exp))
// 	if k.GetLastErr() != nil {
// 		t.Fatalf(color.Red("cheat/item exp req failed: %v"), k.GetLastErr())
// 	}

// 	newLv := k.GetUser().LvRow.Lv
// 	if newLv != 2 {
// 		t.Fatalf(color.Red("level up failed: %v"), newLv)
// 	}
// }

func TestCheatItemBigAmount(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	testItemNo := cms.ItemArr[0].No
	countBefore := k.CountItem(testItemNo)
	// Fill exactly to the item's MaxAmount cap. The original math.MaxInt64-1000
	// amount relied on the old lenient cap semantics (a single grant could cross
	// MaxAmount); CanIncItemAmount now enforces owned+amount <= max (storage AC1
	// uniqueness fix), so the biggest grantable amount is cap - owned. Still an
	// int64-scale value (9e17 for vault items) — the big-amount round-trip intent
	// (no int32/float truncation through cheat -> DB -> memory) is preserved.
	testAmount := cms.GetItemMaxAmount(cms.Item[testItemNo]) - countBefore

	k.CheatItem(testItemNo, testAmount)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat/item amount %d failed: %v"), testAmount, k.GetLastErr())
	}

	countAfter := k.CountItem(testItemNo)
	if countAfter != countBefore+testAmount {
		t.Fatalf(color.Red("cheat/item amount unexpected: %v"), k.GetLastErr())
	}
}

/*
func TestCheatUniqueItem(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	const sampleUniqueItemNo = cms.ItemNoAdRemover
	itemRow := cms.Item[sampleUniqueItemNo]
	if itemRow == nil || !cms.IsUniqueType(itemRow.ItemType) {
		t.Fatalf(color.Red("sample unique item not found: no %d"), sampleUniqueItemNo)
	}

	t.Run("new-unique", func(t *testing.T) {
		testNewUniqueItem(t, k, sampleUniqueItemNo, 9)
	})

	ug := k.GetInven().MapByItemNo[sampleUniqueItemNo].ToUniqueGroup()
	t.Run("del-unique", func(t *testing.T) {
		testDelUniqueItem(t, k, ug, 8)
	})

	t.Run("season-pass-1", func(t *testing.T) {
		testNewSeasonPass(t, k)
	})

	t.Run("season-pass-2", func(t *testing.T) {
		testNewSeasonPass(t, k)
	})

	for _, row := range cms.ItemArr {
		if row.ItemType != cms.ItemTypeMaseki {
			continue
		}
		t.Run(fmt.Sprintf("new-maseki-%d", row.No), func(t *testing.T) {
			testNewUniqueItem(t, k, row.No, 1)
		})
	}

	t.Run("test-unique-item", func(t *testing.T) {
		testUniqueItemValid(t, k)
	})
}

func TestAdvGoTo(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	k.AdvCreate()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("adv start: %v"), k.GetLastErr())
	}

	myAdv := k.GetAdv()
	k.AdvWin(myAdv.CurrentStageRow.No, false)
	gotoStageRow := cms.FindStageByName("9-1")
	if gotoStageRow == nil {
		t.Fatal(color.Red("no test stage found"))
	}
	gotoDifficulty := int(gotoStageRow.AdvAreaNoRow.OpenDifficulty + 10)
	stageNo := myAdv.CurrentStageRow.No
	k.ContinueOnNoError(func() { k.CheatAdvGoTo(gotoDifficulty, 9, 1) })
	k.ContinueOnNoError(func() { k.AdvWin(stageNo, false) })
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("adv cheat: %v"), k.GetLastErr())
	}

	stageNo = myAdv.CurrentStageRow.No
	if stageNo != gotoStageRow.No {
		t.Fatal(color.Red("unexpected stage progress"))
	}
}

func TestClearHunt(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	k.ContinueOnNoError(func() { kaiju.CheatToUnlock(k, cms.HuntButtonUnlockRow) })
	k.ReqStatus()

	k.AdvCreate()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("adv start: %v"), k.GetLastErr())
	}

	createPacket := &c2l.FHuntCreate{
		Area1No:    101,
		Area2No:    102,
		HuntCondNo: 2,
	}

	cheatWinLastStage(t, k, createPacket.Area2No)

	huntCondRow := cms.HuntCond[createPacket.HuntCondNo]

	prevItemNo := huntCondRow.ItemNo
	prevItemAmount := huntCondRow.Amount
	defer restoreHuntCond(huntCondRow, prevItemNo, prevItemAmount)
	huntCondRow.ItemNo = cms.ItemArr[0].No
	huntCondRow.ItemNoRow = cms.ItemArr[0]
	huntCondRow.Amount = 1

	costItem := huntCondRow.ItemNoRow.No
	costAmount := int(huntCondRow.Amount)
	k.CheatItem(costItem, costAmount)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat/item inc req failed: %v"), k.GetLastErr())
	}

	k.HuntCreate(createPacket)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Hunt starting failed: %v"), k.GetLastErr())
	}

	req := &c2l.FHuntWin{
		StageNo: k.GetHunt().CurrentStageRow.No,
		Finish:  true,
	}
	k.HuntWin(req)
	if k.GetLastErr() != nil {
		t.Fatal(color.Red("Win hunt failed"))
	}

	k.HuntCreate(createPacket)
	if k.GetLastErr() == nil {
		t.Fatal(color.Red("You can create a hunt once per day."))
	}

	// k logout

	k2, err := prepareDevCloneToPlay(k)
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	k2.CheatClearHunt()
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	if k2.Store().HuntContent.Hunt.HuntState != cms.HuntStateReady {
		t.Fatal(color.Red("Hunt must be ready"))
	}
}

func TestHackAdvStage(t *testing.T) {
	gconf.AntiHack.DetectEnabled = true
	gconf.AntiHack.DevAccountExcluded = false
	oldIsSet := gconf.AntiHack.Ranking[cms.RankingTypeStage].IsSet
	gconf.AntiHack.Ranking[cms.RankingTypeStage].IsSet = true
	defer func() {
		gconf.AntiHack.DetectEnabled = false
		gconf.AntiHack.DevAccountExcluded = true
		gconf.AntiHack.Ranking[cms.RankingTypeStage].IsSet = oldIsSet
	}()

	k, err := prepareSettleAdv(1)
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	k.SocialGetAdvRanking()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("get adv ranking: %v"), k.GetLastErr())
	}

	ranking := k.LastL2cPacket().(*l2c.FSocialGetAdvRanking)
	rankingScore := wdb.ConvertToAdvScore(int(ranking.MyRank.Difficulty), ranking.MyRank.StageNo)
	stageScore := wdb.ConvertToAdvScore(k.GetAdv().HighestStageDiff, k.GetAdv().HighestStageNo)
	if rankingScore >= stageScore {
		t.Fatal(color.Red("ranking score must be less than stage score after hack"))
	}

	k2, err := prepareDevCloneToPlay(k)
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	k2.AdvWin(k2.GetAdv().CurrentStageRow.No, false)
	k2.SocialGetAdvRanking()
	ranking2 := k2.LastL2cPacket().(*l2c.FSocialGetAdvRanking)
	rankingScore2 := wdb.ConvertToAdvScore(int(ranking2.MyRank.Difficulty), ranking2.MyRank.StageNo)
	if rankingScore2 != rankingScore {
		t.Fatal(color.Red("ranking score must be same for hacking user"))
	}
}

func TestHackAntMagic(t *testing.T) {
	k, err := prepareSettleAdv(0)
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	antPackNo := cms.FreyjaMAntPackNo
	kaiju.CheatToUnlock(k, cms.GetDgAntUnlockRow(antPackNo))

	gconf.AntiHack.DetectEnabled = true
	gconf.AntiHack.DevAccountExcluded = false
	defer func() {
		gconf.AntiHack.DetectEnabled = false
		gconf.AntiHack.DevAccountExcluded = true
	}()

	k.ContinueOnNoError(func() { k.ReqDgEnterAnt(antPackNo) })
	damage := gconf.AntiHack.Ranking[cms.RankingTypeAntMagic].BlackVal
	bossLv := int32(1)
	k.ContinueOnNoError(func() { k.ReqDgEndFreyja(antPackNo, damage, int32(bossLv)) })
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	rankingPackRow := cms.RankingPackRowsByType[cms.RankingTypeAntMagic]
	k.SocialGetAntRanking(rankingPackRow.No)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("get adv ranking: %v"), k.GetLastErr())
	}

	ranking := k.LastL2cPacket().(*l2c.FSocialGetAntRanking)
	rankingScore := ranking.MyRank.Score
	stageScore := k.Store().Dungeon.Ants[antPackNo].DgScore.HighestScore
	if rankingScore >= stageScore {
		t.Fatal(color.Red("ranking score must be less than stage score after hack"))
	}
}

func cheatWinLastStage(t *testing.T, k *kaiju.FKaiju, areaNo cms.FAdvAreaNo) {
	myAdv := k.Store().Adv

	rowArea := cms.AdvArea[areaNo]
	if rowArea == nil {
		t.Fatal(color.Red("stage row is null"))
	}

	if len(rowArea.AdvStageNoRows) == 0 {
		t.Fatal(color.Red("no matching stage"))
	}

	stageLen := len(rowArea.AdvStageNoRows)
	rowLastStage := rowArea.AdvStageNoRows[stageLen-1]

	args := strings.Split(rowLastStage.Name, "-")
	if len(args) != 2 {
		t.Fatal(color.Red("invalid area name"))
	}

	areaGroup, err := strconv.Atoi(args[0])
	if err != nil {
		t.Fatalf("convert error")
	}
	stageIndex, err := strconv.Atoi(args[1])
	if err != nil {
		t.Fatalf("convert error")
	}
	k.CheatAdvGoTo(int(rowArea.OpenDifficulty), areaGroup, stageIndex)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	k.AdvWin(myAdv.CurrentStageRow.No, false)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	k.AdvWin(myAdv.CurrentStageRow.No, false)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}
}

func testNewUniqueItem(t *testing.T, k *kaiju.FKaiju, itemNo cms.FItemNo, amount int) {
	countBefore := k.CountItem(itemNo)

	for range amount {
		k.ContinueOnNoError(func() { k.CheatNewUniqueItem(itemNo) })
	}

	countAfter := k.CountItem(itemNo)
	if countAfter != countBefore+amount {
		t.Fatalf(color.Red("cheat/item new unique unexpected: %v"), k.GetLastErr())
	}
}

func testDelUniqueItem(t *testing.T, k *kaiju.FKaiju, ug *genv.FUniqueItemGroup, amount int) {
	countBefore := len(ug.Items)

	itemIds := make([]cms.FItemId, 0, amount)

	for _, item := range ug.Items {
		itemIds = append(itemIds, item.Id)
	}

	for i := 0; i < amount; i++ {
		k.ContinueOnNoError(func() { k.CheatDelUniqueItem(itemIds[i]) })
	}

	countAfter := len(ug.Items)

	if countAfter != countBefore-amount {
		t.Fatalf(color.Red("cheat/item del unique unexpected: %v"), k.GetLastErr())
	}
}

func testNewSeasonPass(t *testing.T, k *kaiju.FKaiju) {
	groupRow := kaiju.PickPassGroupOfPassItemNotOwned(k)
	if groupRow == nil {
		t.Fatal(color.Red("pick pass group failed"))
	}

	k.CheatNewSeasonPass(groupRow.No)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("new season pass failed: %v"), k.GetLastErr())
	}
	if !witem.HasSeasonPass(k.GetInven(), groupRow.PassPackNoRow, groupRow.PassItemNo) {
		t.Fatal(color.Red("new season pass item not found"))
	}
}
*/
