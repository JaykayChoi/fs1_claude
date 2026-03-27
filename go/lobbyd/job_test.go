package main

// FS1: 이전 프로젝트의 테스트 코드. 주석 처리된 패키지 의존으로 전체 주석 처리. 차후 복원 예정.

/*

import (
	"fmt"
	"fs1/botm/kaiju"
	"fs1/cms"
	"fs1/common/color"
	"fs1/common/num"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
	"testing"
)

func TestJob(t *testing.T) {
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

	myJob := k.GetJob()
	if err := validateNewAccountJobStatus(myJob); err != nil {
		t.Fatalf(color.Red("creating job: %v"), err)
	}

	completeCount := len(myJob.GirlQuestPack.Quests) / 2
	for i := 0; i < completeCount; i++ {
		k.ContinueOnNoError(func() { k.CheatJobCompleteQuest(cms.HeroStanceGirl) })
	}
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat job complete quest: %v"), k.GetLastErr())
	}
	if err := validateGirlQuests(myJob, completeCount); err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	k2, err := prepareDevCloneToPlay(k)
	if err != nil {
		t.Fatalf(color.Red("loading job: %v"), err)
	}

	k2Job := k2.GetJob()
	if err := validateNewAccountJobStatus(k2Job); err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if err := validateGirlQuests(k2Job, completeCount); err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
}

func TestUntilFinalJob(t *testing.T) {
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

	maxReqLv := kaiju.MaxReqLvForJob()
	lvRow, _ := cms.GetHeroLv(maxReqLv)
	k.CheatItem(cms.ItemNoExp, int(lvRow.ExpAcc))

	if err := kaiju.CheatToUnlock(k, cms.JobAwakUnlockRow); err != nil {
		t.Fatalf(color.Red("unlock job awak: %v"), err)
	}

	myJob := k.GetJob()

	var finalGirlJobRow *cms.FJobRow
	for i := 0; i < 10; i++ {
		fromJobRow := myJob.GirlJobRow
		if len(fromJobRow.ChildJobNo) == 0 {
			break
		}
		toJobRow := fromJobRow.ChildJobNoRows[0]
		t.Run(fmt.Sprintf("Promote-%dto%d", fromJobRow.No, toJobRow.No), func(t *testing.T) {
			testPromote(t, k, toJobRow)
		})
		finalGirlJobRow = toJobRow
	}

	var finalLordJobRow *cms.FJobRow
	for i := 0; i < 10; i++ {
		fromJobRow := myJob.LordJobRow
		if len(fromJobRow.ChildJobNo) == 0 {
			break
		}
		toJobRow := fromJobRow.ChildJobNoRows[0]
		t.Run(fmt.Sprintf("Promote-%dto%d", fromJobRow.No, toJobRow.No), func(t *testing.T) {
			testPromote(t, k, toJobRow)
		})
		finalLordJobRow = toJobRow
	}

	costRow := cms.JobAwakMaterialRow
	bonusAmount := 10
	k.ContinueOnNoError(func() { k.CheatItem(costRow.ItemNo, cms.MaxJobAwakSlots+bonusAmount) })
	for i := 0; i < cms.MaxJobAwakSlots; i++ {
		k.ContinueOnNoError(func() { k.JobOpenAwak() })
	}
	bonusExchangeBefore := k.CountItem(costRow.ExchangeItemNo)
	bonusExchangeAmount := costRow.ExchangeItemAmount * int32(bonusAmount)
	k.ContinueOnNoError(func() { k.JobExchangeAwak(int64(bonusAmount), int64(bonusExchangeAmount)) })
	bonusExchangeAfter := k.CountItem(costRow.ExchangeItemNo)
	if bonusExchangeAfter != bonusExchangeBefore+int(bonusExchangeAmount) {
		t.Fatalf(color.Red("invalid bonus exchange: %d %d %v"), bonusExchangeBefore, bonusExchangeAfter,
			k.GetLastErr())
	}

	k2, err := prepareDevCloneToPlay(k)
	if err != nil {
		t.Fatalf(color.Red("loading job: %v"), err)
	}

	k2Job := k2.GetJob()
	if k2Job.GirlJobRow.No != finalGirlJobRow.No {
		t.Fatalf(color.Red("unexpected final girl job: %d"), k2Job.GirlJobRow.No)
	}
	if k2Job.LordJobRow.No != finalLordJobRow.No {
		t.Fatalf(color.Red("unexpected final lord job: %d"), k2Job.LordJobRow.No)
	}

	// resetCostRow := cms.JobResetMaterialRow
	// resetCostAmount := int(resetCostRow.ItemAmount) * 2
	// resetItemAmountBefore := k2.CountItem(resetCostRow.ItemNo)
	// if resetItemAmountBefore < resetCostAmount {
	// 	k2.CheatItem(resetCostRow.ItemNo, resetCostAmount)
	// 	resetItemAmountBefore += resetCostAmount
	// }
	k2.ContinueOnNoError(func() { k2.JobReset(cms.HeroStanceGirl) })
	k2.ContinueOnNoError(func() { k2.JobReset(cms.HeroStanceLord) })
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("reset job: %v"), k2.GetLastErr())
	}

	// resetItemAmountAfter := k2.CountItem(resetCostRow.ItemNo)
	// if resetItemAmountAfter != resetItemAmountBefore-resetCostAmount {
	// 	t.Fatalf(color.Red("unexpected reset cost: %d %d"), resetItemAmountBefore, resetItemAmountAfter)
	// }

	if k2Job.GirlJobRow.No != cms.InitialGirlJobRow.No {
		t.Fatalf(color.Red("unexpected initial gir job: %d"), k2Job.GirlJobRow.No)
	}
	if k2Job.LordJobRow.No != cms.InitialLordJobRow.No {
		t.Fatalf(color.Red("unexpected initial lord job: %d"), k2Job.LordJobRow.No)
	}

	for i := 0; i < 10; i++ {
		fromJobRow := k2Job.GirlJobRow
		if len(fromJobRow.ChildJobNo) == 0 {
			break
		}
		toJobRow := fromJobRow.ChildJobNoRows[len(fromJobRow.ChildJobNo)-1]
		t.Run(fmt.Sprintf("ResetPromote-%dto%d", fromJobRow.No, toJobRow.No), func(t *testing.T) {
			testPromote(t, k2, toJobRow)
		})
	}

	for i := 0; i < 10; i++ {
		fromJobRow := k2Job.LordJobRow
		if len(fromJobRow.ChildJobNo) == 0 {
			break
		}
		toJobRow := fromJobRow.ChildJobNoRows[len(fromJobRow.ChildJobNo)-1]
		t.Run(fmt.Sprintf("ResetPromote-%dto%d", fromJobRow.No, toJobRow.No), func(t *testing.T) {
			testPromote(t, k2, toJobRow)
		})
	}
}

func TestJobQuest(t *testing.T) {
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

	myJob := k.GetJob()

	quests := myJob.GirlQuestPack.Quests
	packRow := myJob.GirlQuestPack.Row
	indexCreateTalent := -1
	indexKillMon := -1

	k.AdvCreate()

	for i, quest := range quests {
		questRow := packRow.JobQuestNoRows[i]
		if questRow.QuestType == cms.QuestTypeCreateTalent {
			if indexCreateTalent != -1 {
				continue
			}
			indexCreateTalent = i
			k.ContinueOnNoError(func() { k.CheatItem(cms.ItemNoDarkEnergy, 1) })
			k.ContinueOnNoError(func() { k.CreateTalent() })
			stance := cms.HeroStanceGirl
			k.ContinueOnNoError(func() { k.ConfirmTalent(cms.TalentConfirmTypeAccept, stance) })
			if quest.Count != 1 {
				t.Fatalf(color.Red("invalid create talent quest count:%d %d %v"), i, quest.Count,
					k.GetLastErr())
			}
			if indexKillMon != -1 {
				break
			}

			k.ContinueOnNoError(func() { k.CheatJobCompleteQuest(cms.HeroStanceGirl) })
			k.ContinueOnNoError(func() { k.JobRewardQuest(packRow.JobQuestNoRows[i].No) })
		} else if questRow.QuestType == cms.QuestTypeKillMonGrade {
			if indexKillMon != -1 {
				continue
			}
			indexKillMon = i
			myAdv := k.GetAdv()
			stageNo := myAdv.CurrentStageRow.No
			count := k.CountAdvMon()
			count = num.Min(count, int(questRow.QuestCount))

			k.ContinueOnNoError(func() { k.AdvWin(stageNo, false) })
			if int(quest.Count) != count {
				t.Fatalf(color.Red("invalid kill mon grade quest count:%d %d %v"), i, quest.Count,
					k.GetLastErr())
			}
			if indexCreateTalent != -1 {
				break
			}

			k.ContinueOnNoError(func() { k.CheatJobCompleteQuest(cms.HeroStanceGirl) })
			k.ContinueOnNoError(func() { k.JobRewardQuest(packRow.JobQuestNoRows[i].No) })
		} else {
			k.ContinueOnNoError(func() { k.CheatJobCompleteQuest(cms.HeroStanceGirl) })
			k.ContinueOnNoError(func() { k.JobRewardQuest(packRow.JobQuestNoRows[i].No) })
		}
	}

	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("job quest: %v"), k.GetLastErr())
	}

	if indexCreateTalent == -1 || indexKillMon == -1 {
		t.Fatal(color.Red("no test for first girl job"))
	}

	k2, err := prepareDevCloneToPlay(k)
	if err != nil {
		t.Fatalf(color.Red("loading job: %v"), err)
	}

	k2Job := k2.GetJob()
	k2Quest := k2Job.GirlQuestPack.Quests[indexCreateTalent]
	if k2Quest.Count == 0 {
		t.Fatalf(color.Red("invalid create talent quest count:%d"), indexCreateTalent)
	}
	k2Quest = k2Job.GirlQuestPack.Quests[indexKillMon]
	if k2Quest.Count == 0 {
		t.Fatalf(color.Red("invalid kill mon grade quest count:%d"), indexKillMon)
	}
}

func TestJobAwak(t *testing.T) {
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

	myAwak := k.GetJobAwak()

	for _, entry := range myAwak.Entries {
		if entry.IsOpened {
			t.Fatal(color.Red("unexpected opened entry"))
		}
	}

	kaiju.CheatToUnlock(k, cms.JobAwakUnlockRow)

	tryOpenCount := 3
	costRow := cms.JobAwakMaterialRow
	costAmount := int(costRow.ItemAmount) * tryOpenCount
	k.ContinueOnNoError(func() { k.CheatItem(costRow.ItemNo, costAmount) })

	for i := 0; i < tryOpenCount; i++ {
		k.ContinueOnNoError(func() { k.JobOpenAwak() })
	}
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("open job awakening: %v"), k.GetLastErr())
	}

	openCount := 0
	for _, entry := range myAwak.Entries {
		if entry.IsOpened {
			openCount++
			for _, group := range entry.Groups {
				if group.Lv != 1 {
					t.Fatalf(color.Red("unexpected group lv: %d"), group.Lv)
				}
			}
		}
	}
	if openCount != tryOpenCount {
		t.Fatalf(color.Red("unexpected opened count: %d"), openCount)
	}

	k2, err := prepareDevCloneToPlay(k)
	if err != nil {
		t.Fatalf(color.Red("loading job: %v"), err)
	}

	k2Awak := k2.GetJobAwak()
	k2OpenCount := 0
	for _, entry := range k2Awak.Entries {
		if entry.IsOpened {
			k2OpenCount++
			for _, group := range entry.Groups {
				if group.Lv != 1 {
					t.Fatalf(color.Red("unexpected group lv: %d"), group.Lv)
				}
			}
		}
	}
	if k2OpenCount != tryOpenCount {
		t.Fatalf(color.Red("unexpected opened count: %d"), openCount)
	}
}

func TestJobEnchantAwak(t *testing.T) {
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

	myAwak := k.GetJobAwak()

	kaiju.CheatToUnlock(k, cms.JobAwakUnlockRow)

	costRow := cms.JobAwakMaterialRow
	k.ContinueOnNoError(func() { k.CheatItem(costRow.ItemNo, int(costRow.ItemAmount)) })
	k.ContinueOnNoError(func() { k.JobOpenAwak() })
	entry := kaiju.FindFirstOpenedJobAwakEntry(myAwak)
	if entry == nil {
		t.Fatalf(color.Red("no opened entry: %v"), k.GetLastErr())
	}

	costAmount, maxLv := kaiju.CalcCostOfJobEnchantAwakToMaxLv(entry)
	k.CheatItem(costRow.ExchangeItemNo, costAmount)
	itemAmountBefore := k.CountItem(costRow.ExchangeItemNo)
	for i := 1; i < maxLv; i++ {
		k.ContinueOnNoError(func() { k.JobEnchantAwak(entry.Row.No) })
		for _, group := range entry.Groups {
			if group.Lv != i+1 {
				t.Fatalf(color.Red("unexpected group lv: %d: %v"), group.Lv, k.GetLastErr())
			}
		}
	}
	itemAmountAfter := k.CountItem(costRow.ExchangeItemNo)
	if itemAmountAfter != itemAmountBefore-costAmount {
		t.Fatalf(color.Red("invalid enchant cost: %d %d"), itemAmountBefore, itemAmountAfter)
	}

	k2, err := prepareDevCloneToPlay(k)
	if err != nil {
		t.Fatalf(color.Red("loading job: %v"), err)
	}

	k2Awak := k2.GetJobAwak()
	k2Job := k2.GetJob()
	k2Entry := kaiju.FindFirstOpenedJobAwakEntry(k2Awak)
	if k2Entry == nil {
		t.Fatalf(color.Red("no opened entry: %v"), k2.GetLastErr())
	}
	for _, group := range k2Entry.Groups {
		if group.Lv != maxLv {
			t.Fatalf(color.Red("unexpected group lv: %d"), group.Lv)
		}
	}

	for i := 0; i < 10; i++ {
		fromJobRow := k2Job.GirlJobRow
		if len(fromJobRow.ChildJobNo) == 0 {
			break
		}
		toJobRow := fromJobRow.ChildJobNoRows[0]
		t.Run(fmt.Sprintf("PromoteInEnc-%dto%d", fromJobRow.No, toJobRow.No), func(t *testing.T) {
			testPromote(t, k2, toJobRow)
		})
	}

	resetCostRow := cms.JobResetMaterialRow
	resetCostAmount := int(resetCostRow.ItemAmount)
	k2.CheatItem(resetCostRow.ItemNo, resetCostAmount)
	k2.ContinueOnNoError(func() { k2.JobReset(cms.HeroStanceGirl) })
	for _, group := range k2Entry.Groups {
		if group.Lv != 1 {
			t.Fatalf(color.Red("unexpected group lv: %d %v"), group.Lv, k2.GetLastErr())
		}
	}
}

func validateNewAccountJobStatus(myJob *genv.FJob) error {
	if myJob == nil {
		return fmt.Errorf("no summon")
	}

	if myJob.GirlJobRow != cms.InitialGirlJobRow || myJob.LordJobRow != cms.InitialLordJobRow {
		return fmt.Errorf("invalid initial job")
	}

	packRow := myJob.GirlJobRow.JobQuestPackNoRow
	if packRow != myJob.LordJobRow.JobQuestPackNoRow {
		return fmt.Errorf("initial girl and lord quest pack should be the same")
	}

	if len(packRow.JobQuestNoRows) != len(myJob.GirlQuestPack.Quests) {
		return fmt.Errorf("invalid initial job quest count")
	}

	for i, state := range myJob.QuestPackStates {
		if i == int(packRow.PackIndex) {
			if state != cms.JobQuestPackStateUnlocked {
				return fmt.Errorf("invalid initial quest pack state")
			}
		} else {
			if state != cms.JobQuestPackStateLocked {
				return fmt.Errorf("invalid locked quest pack state")
			}
		}
	}

	return nil
}

func validateGirlQuestComplete(myJob *genv.FJob, questIndex int) error {
	questPack := myJob.GirlQuestPack

	quest := questPack.Quests[questIndex]
	if quest.State != cms.QuestStateComplete {
		return fmt.Errorf("incomplete: %v", quest.State)
	}

	if quest.Count != uint16(questPack.Row.JobQuestNoRows[questIndex].QuestCount) {
		return fmt.Errorf("invalid count: %v", quest.Count)
	}

	return nil
}

func validateGirlQuests(myJob *genv.FJob, completeCount int) error {
	for i := 0; i < len(myJob.GirlQuestPack.Quests); i++ {
		if i < completeCount {
			if err := validateGirlQuestComplete(myJob, i); err != nil {
				return fmt.Errorf("girl quest %d: %v", i, err)
			}
		} else {
			if err := validateGirlQuestInProgress(myJob, i); err != nil {
				return fmt.Errorf("girl quest %d: %v", i, err)
			}
		}
	}
	return nil
}

func validateGirlQuestInProgress(myJob *genv.FJob, questIndex int) error {
	questPack := myJob.GirlQuestPack

	quest := questPack.Quests[questIndex]
	if quest.State != cms.QuestStateInProgress {
		return fmt.Errorf("incomplete: %v", quest.State)
	}

	if quest.Count >= uint16(questPack.Row.JobQuestNoRows[0].QuestCount) {
		return fmt.Errorf("invalid count: %v", quest.Count)
	}

	return nil
}

func testPromote(t *testing.T, k *kaiju.FKaiju, toJobRow *cms.FJobRow) {
	myJob := k.GetJob()

	var questPack *genv.FJobQuestPack
	var fromJobRow *cms.FJobRow

	if toJobRow.HeroStance == cms.HeroStanceGirl {
		questPack = myJob.GirlQuestPack
		fromJobRow = myJob.GirlJobRow
	} else {
		questPack = myJob.LordQuestPack
		fromJobRow = myJob.LordJobRow
	}

	fromPackState := myJob.QuestPackStates[fromJobRow.JobQuestPackNoRow.PackIndex]
	if fromPackState == cms.JobQuestPackStateLocked {
		t.Fatal(color.Red("locked quest pack"))
	}
	if fromPackState == cms.JobQuestPackStateUnlocked {
		if questPack == nil {
			t.Fatal(color.Red("no quest pack"))
		}
		packRow := questPack.Row

		for i := 0; i < len(questPack.Quests); i++ {
			questRow := packRow.JobQuestNoRows[i]
			beforeCount := k.CountItem(questRow.RewardItemNo)

			k.ContinueOnNoError(func() { k.CheatJobCompleteQuest(fromJobRow.HeroStance) })
			k.ContinueOnNoError(func() { k.JobRewardQuest(packRow.JobQuestNoRows[i].No) })

			afterCount := k.CountItem(questRow.RewardItemNo)
			if afterCount-beforeCount != int(questRow.RewardItemAmount) {
				t.Fatalf(color.Red("reward item missing %d: %v"), i, k.GetLastErr())
			}
		}

		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("complete and reward quest: %v"), k.GetLastErr())
		}

		for i := 0; i < len(questPack.Quests); i++ {
			quest := questPack.Quests[i]
			if quest.State != cms.QuestStateRewarded {
				t.Fatalf(color.Red("no rewarded quest: %v"), i)
			}
		}
	}

	k.JobPromote(toJobRow.HeroStance, toJobRow.No)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("promote: %v"), k.GetLastErr())
	}

	if toJobRow.HeroStance == cms.HeroStanceGirl && myJob.GirlJobRow.No != toJobRow.No {
		t.Fatal(color.Red("invalid girl promoted job"))
	}
	if toJobRow.HeroStance == cms.HeroStanceLord && myJob.LordJobRow.No != toJobRow.No {
		t.Fatal(color.Red("invalid lord promoted job"))
	}
}

*/