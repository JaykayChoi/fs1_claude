package main

// FS1: 이전 프로젝트의 테스트 코드. 주석 처리된 패키지 의존으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fs1/botm/kaiju"
	"fs1/cms"
	"fs1/common/color"
	"fs1/common/random"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/world/wdg"
	"testing"
	"time"
)

func TestDgAnt(t *testing.T) {
	oldCacheEnabled := gconf.CacheEnabled
	gconf.CacheEnabled = false
	defer func() {
		gconf.CacheEnabled = oldCacheEnabled
	}()

	// login first
	config := &kaiju.FConfig{
		HttpClient: newTestHttpClient(),
	}
	k := kaiju.New(config)
	k.DevLogin(random.Alphabet(6), "Pa1234$!")
	if k.GetLastErr() != nil {
		t.Fatalf("login failed: %v", k.GetLastErr())
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	k.ReqStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	antPackNo := cms.FDgAntPackNo(1)
	antPackRow := cms.DgAntPack[antPackNo]

	costItem := antPackRow.ContentTicketNoRow.TicketItemNo
	countInit := k.CountItem(costItem)
	expectedCnt := int(antPackRow.ContentTicketNoRow.MaxTicketAmount)
	if countInit != expectedCnt {
		t.Fatalf(color.Red("ticket count mismatch %d != %d"), countInit, expectedCnt)
	}

	k.ContinueOnNoError(func() { kaiju.CheatToUnlock(k, cms.GetDgAntUnlockRow(antPackNo)) })

	k.ReqDgEnterAnt(antPackNo)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	ant, ok := k.Store().Dungeon.Ants[antPackNo]
	if !ok {
		t.Fatalf("no ant found")
	}
	if antPackNo != ant.AntPackRow.No {
		t.Fatalf("ant mismatch")
	}

	countAfter := k.CountItem(costItem)
	if countAfter != expectedCnt {
		t.Fatalf(color.Red("ticket count mismatch %d != %d"), countAfter, expectedCnt)
	}

	for i := 0; i < expectedCnt; i++ {
		k.ReqDgWinAnt(antPackNo)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
		}

		countAfter = k.CountItem(costItem)
		if countAfter != expectedCnt-i-1 {
			t.Fatalf(color.Red("cost item count %d != %d"), countAfter, expectedCnt-i-1)
		}
	}

	countAfter = k.CountItem(costItem)
	if countAfter != 0 {
		t.Fatalf(color.Red("cost item count %d != 0"), countAfter)
	}

	k.ReqDgWinAnt(antPackNo)
	if k.GetLastErr() == nil {
		t.Fatalf(color.Red("%s"), "must be failed without cost")
	}

	// Relogin after error

	k2 := kaiju.New(config)
	k2.DevLogin(k.DevAccount(), k.DevPassword())
	if k2.GetLastErr() != nil {
		t.Fatalf("login failed: %v", k2.GetLastErr())
	}

	k2.ReqStatus()
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k2.GetLastErr())
	}

	costAmount := 3
	k2.CheatItem(costItem, costAmount)
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat/item inc req failed: %v"), k2.GetLastErr())
	}

	k2.ReqDgEnterAnt(antPackNo)
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k2.GetLastErr())
	}

	k2.ReqDgWinAnt(antPackNo)
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k2.GetLastErr())
	}

	k2.ReqDgLoseAnt(antPackNo)
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k2.GetLastErr())
	}

	k2.ReqDgWinAnt(antPackNo)
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k2.GetLastErr())
	}

	k2.Logout()
	k2.DevLogin(k2.DevAccount(), k2.DevPassword())

	k2.ReqStatus()
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k2.GetLastErr())
	}

	k2.ReqDgEnterAnt(antPackNo)
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k2.GetLastErr())
	}
}

func TestDgAntEnter(t *testing.T) {
	oldCacheEnabled := gconf.CacheEnabled
	gconf.CacheEnabled = false
	defer func() {
		gconf.CacheEnabled = oldCacheEnabled
	}()

	// login first
	config := &kaiju.FConfig{
		HttpClient: newTestHttpClient(),
	}
	k := kaiju.New(config)
	k.DevLogin(random.Alphabet(6), "Pa1234$!")
	if k.GetLastErr() != nil {
		t.Fatalf("login failed: %v", k.GetLastErr())
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	k.ReqStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	for _, antPackRow := range cms.DgAntPackArr {
		antPackNo := antPackRow.No

		k.ContinueOnNoError(func() { kaiju.CheatToUnlock(k, cms.GetDgAntUnlockRow(antPackNo)) })

		if !cms.NeedEnterProcess(antPackNo) {
			continue
		}

		k.ReqDgEnterAnt(antPackNo)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("Enter failed at anthill%d: %v"), antPackNo, k.GetLastErr())
		}

		ant, ok := k.Store().Dungeon.Ants[antPackNo]
		if !ok {
			t.Fatalf("no ant found")
		}
		if antPackNo != ant.AntPackRow.No {
			t.Fatalf("ant mismatch")
		}
	}
}

func TestDgAnt03Reward(t *testing.T) {
	oldCacheEnabled := gconf.CacheEnabled
	gconf.CacheEnabled = false
	defer func() {
		gconf.CacheEnabled = oldCacheEnabled
	}()

	// login first
	config := &kaiju.FConfig{
		HttpClient: newTestHttpClient(),
	}
	k := kaiju.New(config)
	k.DevLogin(random.Alphabet(6), "Pa1234$!")
	if k.GetLastErr() != nil {
		t.Fatalf("login failed: %v", k.GetLastErr())
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	k.ReqStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	antPackNo := cms.RescureAntPackNo
	antPackRow := cms.DgAntPack[antPackNo]

	costItem := antPackRow.ContentTicketNoRow.TicketItemNo
	costAmount := 3

	k.CheatItem(costItem, costAmount)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat/item inc req failed: %v"), k.GetLastErr())
	}

	k.ContinueOnNoError(func() { kaiju.CheatToUnlock(k, cms.GetDgAntUnlockRow(antPackNo)) })

	k.ReqDgEnterAnt(antPackNo)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	myDungeon := k.Store().Dungeon
	ant := myDungeon.Ants[antPackNo]

	youngBoyRewardPackRow := cms.DgAnt03RewardPackArr[0]
	youngBoyMonTypePackNo := youngBoyRewardPackRow.MonTypePackNo
	youngBoyCnt := int32(0)
	youngBoyMarginCnt := int32(5)

	for _, youngBoyRewardStepRow := range youngBoyRewardPackRow.DgAnt03RewardNoRows {
		if youngBoyRewardStepRow.Step != youngBoyRewardPackRow.MaxStep {
			continue
		}
		for youngBoyCnt < youngBoyRewardStepRow.Count+youngBoyMarginCnt {
			k.ContinueOnNoError(func() { k.CheatItem(costItem, 1) })
			k.ContinueOnNoError(func() { k.ReqDgWinAnt(antPackNo) })

			if qe := ant.GetQuestEntry(int32(youngBoyMonTypePackNo)); qe != nil {
				youngBoyCnt = qe.Count
			}
		}
		break
	}

	dgQuestEntry := ant.GetQuestEntry(int32(youngBoyMonTypePackNo))
	if dgQuestEntry == nil {
		t.Fatalf("No quest entry: %d", youngBoyMonTypePackNo)
	}
	expectedStep, _, rewardItems, found := wdg.GetDgAnt03Reward(dgQuestEntry)
	if !found {
		t.Fatalf("Cannot get ant03 rewards of mon type pack no: %d", youngBoyMonTypePackNo)
	}

	countBefore := make(map[cms.FItemNo]int)
	for _, rewardItem := range rewardItems {
		countBefore[rewardItem.Row.No] = k.CountItem(rewardItem.Row.No)
	}

	k.ReqDgAntReward(antPackNo, int32(youngBoyMonTypePackNo))
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	countAfter := make(map[cms.FItemNo]int)
	for _, rewardItem := range rewardItems {
		countAfter[rewardItem.Row.No] = k.CountItem(rewardItem.Row.No)
	}

	// ReqDgAntReward 응답 처리시 포인터가 바뀌어 다 가져옴
	dgQuestEntry = ant.GetQuestEntry(int32(youngBoyMonTypePackNo))
	if dgQuestEntry.Step != expectedStep {
		t.Fatalf(color.Red("Quest step mismatch: %d != %d"), dgQuestEntry.Step, expectedStep)
	}

	for _, row := range youngBoyRewardPackRow.DgAnt03RewardNoRows {
		if row.Step > expectedStep {
			break
		}
		if countAfter[row.ItemNo]-countBefore[row.ItemNo] != int(row.Amount) {
			t.Fatalf("Reward item count mismatch: %d != %d", countAfter[row.ItemNo]-countBefore[row.ItemNo], row.Amount)
		}
	}

	// 보유한 몬스터 타입의 갯수가 최대 보상 레벨에서 요구하는 값을 넘어서는 경우에 대한 검사
	if dgQuestEntry.Step != 0 {
		t.Fatalf("quest step mismatch after max reward: %d != 0", dgQuestEntry.Step)
	}
	if dgQuestEntry.Count < youngBoyMarginCnt {
		t.Fatalf("quest count mismatch after max reward: %d != %d", dgQuestEntry.Count, youngBoyMarginCnt)
	}

	k.Logout()
	k.DevLogin(k.DevAccount(), k.DevPassword())
	if k.GetLastErr() != nil {
		t.Fatalf("login failed: %v", k.GetLastErr())
	}

	k.ReqStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	myDungeon = k.Store().Dungeon
	ant = myDungeon.Ants[antPackNo]
	if ant == nil {
		t.Fatalf("No ant: %d", antPackNo)
	}
	dgQuestEntry = ant.GetQuestEntry(int32(youngBoyMonTypePackNo))
	if dgQuestEntry == nil {
		t.Fatalf(color.Red("no quest entry for monPackNo: %d"), youngBoyMonTypePackNo)
	}
	if dgQuestEntry.Step != expectedStep {
		t.Fatalf(color.Red("Quest step mismatch: %d != %d"), dgQuestEntry.Step, expectedStep)
	}
}

func TestDgAntSweep(t *testing.T) {
	oldCacheEnabled := gconf.CacheEnabled
	gconf.CacheEnabled = false
	gconf.CheatBypassDgAntInvestPack.Store(true)
	defer func() {
		gconf.CacheEnabled = oldCacheEnabled
		gconf.CheatBypassDgAntInvestPack.Store(false)
	}()

	// login first
	config := &kaiju.FConfig{
		HttpClient: newTestHttpClient(),
	}
	k := kaiju.New(config)
	k.DevLogin(random.Alphabet(6), "Pa1234$!")
	if k.GetLastErr() != nil {
		t.Fatalf("login failed: %v", k.GetLastErr())
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	k.ReqStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	for _, row := range cms.DgAntPackArr {
		if !cms.IsSweepableDgAnt(row.No) {
			continue
		}

		antPackNo := row.No

		k.ContinueOnNoError(func() { k.CheatItem(row.ContentTicketNoRow.TicketItemNo, 1) })
		k.ContinueOnNoError(func() { kaiju.CheatToUnlock(k, cms.GetDgAntUnlockRow(antPackNo)) })

		k.ReqDgSweepAnt(antPackNo)
		if antPackNo == cms.ReyjaAntPackNo {
			if k.GetLastErr() == nil {
				t.Fatalf(color.Red("%s"), "must be failed with non-cleared ant")
			}

			k.ReqDgEnterAnt(antPackNo)
			if k.GetLastErr() != nil {
				t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
			}

			k.ReqDgStartReyjaPlay(cms.FI64Id(time.Now().Unix()))
			if k.GetLastErr() != nil {
				t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
			}

			additionalBearItemCnt := int32(10)
			k.ReqDgEndReyjaPlay(additionalBearItemCnt)
			if k.GetLastErr() != nil {
				t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
			}

			k.ReqDgSweepAnt(antPackNo)
		}

		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
		}
	}
}

func TestDgAnt04Camping(t *testing.T) {
	oldCacheEnabled := gconf.CacheEnabled
	gconf.CacheEnabled = false
	defer func() {
		gconf.CacheEnabled = oldCacheEnabled
	}()

	// login first
	config := &kaiju.FConfig{
		HttpClient: newTestHttpClient(),
	}
	k := kaiju.New(config)
	k.DevLogin(random.Alphabet(6), "Pa1234$!")
	if k.GetLastErr() != nil {
		t.Fatalf("login failed: %v", k.GetLastErr())
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	k.ReqStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	antPackNo := cms.CampingAntPackNo
	var testMateRowArr [5]*cms.FMateRow

	k.ContinueOnNoError(func() { kaiju.CheatToUnlock(k, cms.GetDgAntUnlockRow(4)) })

	kaiju.CheatToUnlock(k, cms.MateSlotUnlockRows[1])
	for i := 0; i < len(testMateRowArr); i++ {
		testMateRowArr[i] = cms.MateArr[i]
		k.ContinueOnNoError(func() { k.CheatItem(testMateRowArr[i].MateItemNo, 1) })

		k.ReqDgEnterAnt(antPackNo)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
		}

		k.ReqDgJoinAntCamping(antPackNo, int32(i), testMateRowArr[i].No)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("set mate failed at slot %d: %v"), i, k.GetLastErr())
		}
	}

	k.Logout()
	k.DevLogin(k.DevAccount(), k.DevPassword())
	if k.GetLastErr() != nil {
		t.Fatalf("login failed: %v", k.GetLastErr())
	}

	k.ReqStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}
	ant := k.Store().Dungeon.Ants[antPackNo]

	for i := int32(0); i < int32(len(testMateRowArr)); i++ {
		if ant.Campers[i].MateNo != testMateRowArr[i].No {
			t.Fatalf("ant04 camper mismatch on status")
		}
	}
}

func TestDgAnt04CampingRewards(t *testing.T) {
	oldCacheEnabled := gconf.CacheEnabled
	gconf.CacheEnabled = false
	defer func() {
		gconf.CacheEnabled = oldCacheEnabled
	}()

	// login first
	config := &kaiju.FConfig{
		HttpClient: newTestHttpClient(),
	}
	k := kaiju.New(config)
	k.DevLogin(random.Alphabet(6), "Pa1234$!")
	if k.GetLastErr() != nil {
		t.Fatalf("login failed: %v", k.GetLastErr())
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	k.ReqStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	k.ContinueOnNoError(func() { k.AdvCreate() })
	k.ContinueOnNoError(func() { kaiju.CheatToUnlock(k, cms.GetDgAntUnlockRow(4)) })

	testMateRow := cms.MateArr[0]
	k.ContinueOnNoError(func() { k.CheatItem(testMateRow.MateItemNo, 1) })
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("set mate preset: %v"), k.GetLastErr())
	}

	kaiju.CheatToUnlock(k, cms.MateSlotUnlockRows[1])
	k.ContinueOnNoError(func() { k.CheatItem(testMateRow.MateItemNo, 1) })

	antPackNo := cms.CampingAntPackNo
	k.ReqDgEnterAnt(antPackNo)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	k.ReqDgJoinAntCamping(antPackNo, 1, testMateRow.No)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("set mate preset: %v"), k.GetLastErr())
	}

	k.ReqEstimateAntCampingRewards(antPackNo, 1)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("set mate preset: %v"), k.GetLastErr())
	}

	k.ReqConfirmAntCampingRewards(antPackNo, []int32{1})
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("set mate preset: %v"), k.GetLastErr())
	}

	k.Logout()
	k.DevLogin(k.DevAccount(), k.DevPassword())
	if k.GetLastErr() != nil {
		t.Fatalf("login failed: %v", k.GetLastErr())
	}

	k.ReqStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	ant := k.Store().Dungeon.Ants[antPackNo]
	if ant != nil {
		if camper, ok := ant.Campers[1]; ok {
			t.Fatalf(color.Red("camper must leave camping after reward at slot: %d"), camper.Slot)
		}
	}
}

// go test . -v -run ^TestDgAnt04CampingBreakTime$ -long
func TestDgAnt04CampingBreakTime(t *testing.T) {
	if !gLongTesting {
		t.Skip("long testing skipped")
	}

	oldCacheEnabled := gconf.CacheEnabled
	gconf.CacheEnabled = false
	defer func() {
		gconf.CacheEnabled = oldCacheEnabled
	}()

	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("clone %v"), err)
	}

	antPackNo := cms.CampingAntPackNo

	k.ContinueOnNoError(func() { kaiju.CheatToUnlock(k, cms.GetDgAntUnlockRow(4)) })

	kaiju.CheatToUnlock(k, cms.MateSlotUnlockRows[1])
	testMateRow := cms.MateArr[0]
	k.ContinueOnNoError(func() { k.CheatItem(testMateRow.MateItemNo, 1) })

	k.ReqDgEnterAnt(antPackNo)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	slot := int32(0)
	k.ReqDgJoinAntCamping(antPackNo, slot, testMateRow.No)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("set mate failed at slot %d: %v"), slot, k.GetLastErr())
	}

	sleepSeconds(61)

	k.ReqConfirmAntCampingRewards(antPackNo, []int32{slot})
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("set mate preset: %v"), k.GetLastErr())
	}

	sleepSeconds(10)

	k.ReqDgJoinAntCamping(antPackNo, slot, testMateRow.No)
	if k.GetLastErr() == nil {
		t.Fatalf(color.Red("set mate must be failed during breakTime: %v"), k.GetLastErr())
	}

	sleepSeconds(22)

	k.ReqDgJoinAntCamping(antPackNo, slot, testMateRow.No)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	ant := k.Store().Dungeon.Ants[antPackNo]
	if ant.Campers[slot].MateNo != testMateRow.No {
		t.Fatalf("ant04 camper mismatch on status")
	}
}

// go test . -v -run ^TestDgAnt04CampingOfflineBreakTime$ -long
func TestDgAnt04CampingOfflineBreakTime(t *testing.T) {
	if !gLongTesting {
		t.Skip("long testing skipped")
	}

	oldCacheEnabled := gconf.CacheEnabled
	gconf.CacheEnabled = false
	defer func() {
		gconf.CacheEnabled = oldCacheEnabled
	}()

	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("clone %v"), err)
	}

	antPackNo := cms.CampingAntPackNo

	k.ContinueOnNoError(func() { kaiju.CheatToUnlock(k, cms.GetDgAntUnlockRow(4)) })

	kaiju.CheatToUnlock(k, cms.MateSlotUnlockRows[1])
	testMateRow := cms.MateArr[0]
	k.ContinueOnNoError(func() { k.CheatItem(testMateRow.MateItemNo, 1) })

	k.ReqDgEnterAnt(antPackNo)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	slot := int32(0)
	k.ReqDgJoinAntCamping(antPackNo, slot, testMateRow.No)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("set mate failed at slot %d: %v"), slot, k.GetLastErr())
	}

	sleepSeconds(61)

	k.ReqConfirmAntCampingRewards(antPackNo, []int32{slot})
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("set mate preset: %v"), k.GetLastErr())
	}

	k.Logout()

	sleepSeconds(32)

	k.DevLogin(k.DevAccount(), k.DevPassword())
	k.ReqStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	k.ReqDgEnterAnt(antPackNo)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	k.ReqDgJoinAntCamping(antPackNo, slot, testMateRow.No)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	ant := k.Store().Dungeon.Ants[antPackNo]
	if ant.Campers[slot].MateNo != testMateRow.No {
		t.Fatalf("ant04 camper mismatch on status")
	}
}

func contains(slice []cms.FMonNo, value cms.FMonNo) bool {
	for _, v := range slice {
		if v == value {
			return true
		}
	}
	return false
}

func TestDgAnt05(t *testing.T) {
	oldCacheEnabled := gconf.CacheEnabled
	gconf.CacheEnabled = false
	defer func() {
		gconf.CacheEnabled = oldCacheEnabled
	}()

	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("clone %v"), err)
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	antPackNo := cms.ReyjaAntPackNo

	k.ContinueOnNoError(func() { kaiju.CheatToUnlock(k, cms.GetDgAntUnlockRow(4)) })

	kaiju.CheatToUnlock(k, cms.MateSlotUnlockRows[1])
	testMateRow := cms.MateArr[0]
	k.ContinueOnNoError(func() { k.CheatItem(testMateRow.MateItemNo, 1) })

	k.ReqDgEnterAnt(antPackNo)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	k.ReqDgStartReyjaPlay(cms.FI64Id(time.Now().Unix()))
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	additionalBearItemCnt := int32(10)
	_, expectedRewardItem := wdg.GetReyjaReward(k.Store().Hero, time.Now(), additionalBearItemCnt)

	k.ReqDgEndReyjaPlay(additionalBearItemCnt)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	ant := k.Store().Dungeon.Ants[antPackNo]
	if ant.DgScore.HighestScore != float64(expectedRewardItem.Amount) {
		t.Fatalf("HighestScore mismatch: %f != %f", ant.DgScore.HighestScore, float64(expectedRewardItem.Amount))
	}

	k.Logout()
	k.DevLogin(k.DevAccount(), k.DevPassword())

	k.ReqStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	ant = k.Store().Dungeon.Ants[antPackNo]
	if ant.DgScore.HighestScore != float64(expectedRewardItem.Amount) {
		t.Fatalf("HighestScore mismatch: %f != %f", ant.DgScore.HighestScore, float64(expectedRewardItem.Amount))
	}
}

func TestDgAnt06(t *testing.T) {
	oldCacheEnabled := gconf.CacheEnabled
	gconf.CacheEnabled = false
	defer func() {
		gconf.CacheEnabled = oldCacheEnabled
	}()

	config := &kaiju.FConfig{
		HttpClient: newTestHttpClient(),
	}
	k := kaiju.New(config)
	k.DevLogin(random.Alphabet(6), "Pa1234$!")
	if k.GetLastErr() != nil {
		t.Fatalf("login failed: %v", k.GetLastErr())
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	k.ReqStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	k.ContinueOnNoError(func() { kaiju.CheatToUnlock(k, cms.GetDgAntUnlockRow(4)) })

	k.ReqDgEnchantShelter()
	if k.GetLastErr() == nil {
		t.Fatalf(color.Red("%s"), "must be failed without cost item")
	}

	k2 := kaiju.New(config)
	k2.DevLogin(k.DevAccount(), k.DevPassword())
	if k2.GetLastErr() != nil {
		t.Fatalf("login failed: %v", k2.GetLastErr())
	}

	k2.ReqStatus()
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k2.GetLastErr())
	}

	for _, row := range cms.DgEnchantPackArr {
		enchantRow, _ := cms.GetDgEnchantRowByLv(row.No, 1)
		k2.ContinueOnNoError(func() { k2.CheatItem(enchantRow.ReqItemNo, int(enchantRow.ReqItemAmount)) })
	}

	k2.ReqDgEnchantShelter()
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k2.GetLastErr())
	}
}

func TestDgAnt07(t *testing.T) {
	oldCacheEnabled := gconf.CacheEnabled
	gconf.CacheEnabled = false
	defer func() {
		gconf.CacheEnabled = oldCacheEnabled
	}()

	k, err := prepareSettleAdv(0)
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	antPackNo := cms.FreyjaMAntPackNo
	kaiju.CheatToUnlock(k, cms.GetDgAntUnlockRow(antPackNo))
	k.ContinueOnNoError(func() { k.ReqDgEnterAnt(antPackNo) })
	damage := float64(1000)
	bossLv := int32(1)
	k.ContinueOnNoError(func() { k.ReqDgEndFreyja(antPackNo, damage, int32(bossLv)) })
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	k2, err := prepareDevCloneToPlay(k)
	if err != nil {
		t.Fatalf(color.Red("Login again: %v"), err)
	}

	ant := k2.Store().Dungeon.Ants[antPackNo]
	if ant.DgScore.HighestScore != damage {
		t.Fatalf(color.Red("No highest score mismatched: %f != %f"), ant.DgScore.HighestScore, damage)
	}
	if ant.DgScore.HighestLv != bossLv {
		t.Fatalf(color.Red("No highest lv mismatched: %d != %d"), ant.DgScore.HighestLv, bossLv)
	}
}

func TestDgAntChallengeReward(t *testing.T) {
	oldCacheEnabled := gconf.CacheEnabled
	gconf.CacheEnabled = false
	defer func() {
		gconf.CacheEnabled = oldCacheEnabled
	}()

	k, err := prepareSettleAdv(0)
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	k.ReqStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	antPackNo := cms.FreyjaMAntPackNo
	antPackRow := cms.DgAntPack[antPackNo]

	if antPackRow.ContentTicketNoRow == nil {
		return
	}

	costItem := antPackRow.ContentTicketNoRow.TicketItemNo
	costAmount := 3

	k.ContinueOnNoError(func() { kaiju.CheatToUnlock(k, cms.GetDgAntUnlockRow(antPackNo)) })

	k.CheatItem(costItem, costAmount)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat/item inc req failed: %v"), k.GetLastErr())
	}

	k.ReqDgEnterAnt(antPackNo)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	challengeCnt := 4

	damage := float64(100000000)
	bossLv := cms.ChallengeRewardArr[challengeCnt-1].Lv
	k.ReqDgEndFreyja(antPackNo, damage, int32(bossLv))
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	k.ReqDgEstimateFreyjaRewards()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	ant := k.Store().Dungeon.Ants[antPackNo]
	if len(ant.ChallengeRewards) != challengeCnt {
		t.Fatalf("Challenge reward count mismatch: %d != %d", len(ant.ChallengeRewards), challengeCnt)
	}

	candNos := make([]cms.FChallengeRewardNo, 0)
	for temp := range ant.ChallengeRewards {
		candNos = append(candNos, temp)
	}

	k.ReqDgConfirmFreyjaRewards(false, antPackNo, []cms.FChallengeRewardNo{candNos[1]})
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}
	if !k.Store().Dungeon.Ants[antPackNo].ChallengeRewards[candNos[1]].Rewarded {
		t.Fatalf("Confirmed reward is not marked as rewarded: %d", candNos[1])
	}

	k.ReqDgConfirmFreyjaRewards(false, antPackNo, []cms.FChallengeRewardNo{candNos[2]})
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}
	if k.Store().Dungeon.Ants[antPackNo].ChallengeRewards[candNos[0]].Rewarded {
		t.Fatalf("Unconfirmed reward is marked as rewarded: %d", candNos[0])
	}
	if !k.Store().Dungeon.Ants[antPackNo].ChallengeRewards[candNos[1]].Rewarded {
		t.Fatalf("Confirmed reward is not marked as rewarded: %d", candNos[1])
	}
	if !k.Store().Dungeon.Ants[antPackNo].ChallengeRewards[candNos[2]].Rewarded {
		t.Fatalf("Confirmed reward is not marked as rewarded: %d", candNos[2])
	}

	k.Logout()
	k.DevLogin(k.DevAccount(), k.DevPassword())

	k.ReqStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	k.ReqDgEstimateFreyjaRewards()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	ant = k.Store().Dungeon.Ants[antPackNo]
	if len(ant.ChallengeRewards) != challengeCnt {
		t.Fatalf("Challenge reward count mismatch: %d != %d", len(ant.ChallengeRewards), challengeCnt)
	}

	if k.Store().Dungeon.Ants[antPackNo].ChallengeRewards[candNos[0]].Rewarded {
		t.Fatalf("Unconfirmed reward is marked as rewarded: %d", candNos[0])
	}
	if !k.Store().Dungeon.Ants[antPackNo].ChallengeRewards[candNos[1]].Rewarded {
		t.Fatalf("Confirmed reward is not marked as rewarded: %d", candNos[1])
	}
	if !k.Store().Dungeon.Ants[antPackNo].ChallengeRewards[candNos[2]].Rewarded {
		t.Fatalf("Confirmed reward is not marked as rewarded: %d", candNos[2])
	}

	k.ReqDgEndFreyja(antPackNo, damage*10, int32(bossLv+1))
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	k.ReqDgEstimateFreyjaRewards()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	for temp := range k.Store().Dungeon.Ants[antPackNo].ChallengeRewards {
		for _, candNo := range candNos {
			if candNo != temp {
				candNos = append(candNos, temp)
			}
		}
	}

	k.ReqDgConfirmFreyjaRewards(false, antPackNo, []cms.FChallengeRewardNo{candNos[2]})
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}
	if k.Store().Dungeon.Ants[antPackNo].ChallengeRewards[candNos[0]].Rewarded {
		t.Fatalf("Unconfirmed reward is marked as rewarded: %d", candNos[0])
	}
	if !k.Store().Dungeon.Ants[antPackNo].ChallengeRewards[candNos[1]].Rewarded {
		t.Fatalf("Confirmed reward is not marked as rewarded: %d", candNos[1])
	}
	if !k.Store().Dungeon.Ants[antPackNo].ChallengeRewards[candNos[2]].Rewarded {
		t.Fatalf("Confirmed reward is not marked as rewarded: %d", candNos[2])
	}
	if k.Store().Dungeon.Ants[antPackNo].ChallengeRewards[candNos[3]].Rewarded {
		t.Fatalf("Unconfirmed reward is marked as rewarded: %d", candNos[3])
	}

	ant = k.Store().Dungeon.Ants[antPackNo]
	if len(ant.ChallengeRewards) == 0 {
		t.Fatalf(color.Red("%s"), "No rewarded challenge rewards")
	}
}
*/
