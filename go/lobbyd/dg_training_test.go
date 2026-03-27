package main

// FS1: 이전 프로젝트의 테스트 코드. 주석 처리된 패키지 의존으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fmt"
	"fs1/botm/kaiju"
	"fs1/cms"
	"fs1/common/color"
	"fs1/common/random"
	"fs1/common/timeop"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/world/wdg"
	"maps"
	"testing"
)

func TestDgTraining(t *testing.T) {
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
		t.Fatalf(color.Red("login failed: %v"), k.GetLastErr())
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	k.ReqStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	k.ContinueOnNoError(func() { kaiju.CheatToUnlock(k, cms.GetDgAntUnlockRow(cms.TrainingAntPackNo)) })

	trainingRow := cms.DgTrainingArr[0]
	trainingNo := trainingRow.No
	trainingNo2 := cms.DgTrainingArr[1].No

	k.ReqDgStartTraining(trainingNo)
	if k.GetLastErr() == nil {
		t.Fatalf(color.Red("must be failed without cost: %v"), k.GetLastErr())
	}

	k1 := kaiju.New(config)
	k1.DevLogin(k.DevAccount(), k.DevPassword())
	if k1.GetLastErr() != nil {
		t.Fatalf(color.Red("login failed: %v"), k1.GetLastErr())
	}

	k1.ReqStatus()
	if k1.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k1.GetLastErr())
	}

	_, reqCost, _ := cms.GetRequiredDgAntTrainingCost(trainingRow.TrainingCostPackNoRow, 1)
	k1.ContinueOnNoError(func() { k1.CheatItem(cms.ItemNoTrainingCost, int(reqCost)) })

	k1.ReqDgStartTraining(trainingNo)
	if k1.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k1.GetLastErr())
	}

	k1.ReqDgStartTraining(trainingNo2)
	if k1.GetLastErr() == nil {
		t.Fatalf(color.Red("Request to on going training must be failed: %v"), k1.GetLastErr())
	}

	k1.Logout()
	k1.DevLogin(k.DevAccount(), k.DevPassword())
	if k1.GetLastErr() != nil {
		t.Fatalf(color.Red("login failed: %v"), k1.GetLastErr())
	}

	k1.ReqStatus()
	if k1.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k1.GetLastErr())
	}

	if loaded, ok := k1.Store().Dungeon.Trainings[trainingNo]; !ok {
		t.Fatalf(color.Red("Saved training is not loaded after relogin: %d"), loaded.TrainingNo)
	}

	prevLv := k1.Store().Dungeon.Trainings[trainingNo].Lv
	k1.ReqDgFinishTraining(trainingNo)
	curLv := k1.Store().Dungeon.Trainings[trainingNo].Lv
	if prevLv != curLv {
		t.Fatalf(color.Red("training must fail without spending time: %d != %d"), prevLv, curLv)
	}

	k2 := kaiju.New(config)
	k2.DevLogin(k.DevAccount(), k.DevPassword())
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("login failed: %v"), k2.GetLastErr())
	}

	k2.ReqStatus()
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k2.GetLastErr())
	}

	curTraining := k2.Store().Dungeon.Trainings[trainingNo]
	prevLv = curTraining.Lv

	adTicketBeforeCnt := genv.GetAdTicket(k2.Store().CheckIn, cms.AntTrainingBoostAdTicketNo).Amount
	k2.ReqDgBoostTraining(trainingNo)
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k2.GetLastErr())
	}
	adTicketAfterCnt := genv.GetAdTicket(k2.Store().CheckIn, cms.AntTrainingBoostAdTicketNo).Amount
	curTraining = k2.Store().Dungeon.Trainings[trainingNo]
	changedLv := curTraining.Lv

	if adTicketAfterCnt != adTicketBeforeCnt-1 {
		t.Fatalf(color.Red("AdTicket count mismatch: %d != %d - 1"), adTicketAfterCnt, adTicketBeforeCnt)
	}
	if changedLv != prevLv+1 {
		t.Fatalf(color.Red("lv up by boosting failed: %d != %d + 1"), changedLv, prevLv)
	}
	if !timeop.IsZeroEpoch(int64(curTraining.StartedUs)) {
		t.Fatalf(color.Red("%s"), "startedUs is not reset")
	}

	k2.ReqDgInstantFinishTraining(trainingNo)
	if k2.GetLastErr() == nil {
		t.Fatalf(color.Red("%s"), "Instant finishing must be failed without cost")
	}

	k3 := kaiju.New(config)
	k3.DevLogin(k.DevAccount(), k.DevPassword())
	if k3.GetLastErr() != nil {
		t.Fatalf(color.Red("login failed: %v"), k3.GetLastErr())
	}

	k3.ReqStatus()
	if k3.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k3.GetLastErr())
	}

	// 1번 training은 TrainingMaxLv인 1에 도달하였으므로 다음번 trainging에서 테스트를 이어나간다.
	trainingRow = cms.DgTrainingArr[1]
	trainingNo = trainingRow.No

	reqTime, startCost, _ := cms.GetRequiredDgAntTrainingCost(trainingRow.TrainingCostPackNoRow, 1)
	k3.ContinueOnNoError(func() { k3.CheatItem(cms.ItemNoTrainingCost, int(startCost)) })

	k3.ReqDgStartTraining(trainingNo)
	if k3.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k3.GetLastErr())
	}

	curTraining = k3.Store().Dungeon.Trainings[trainingNo]

	instantFinishCost := wdg.CalDgTrainingCostToFinish(reqTime, curTraining)
	k3.ContinueOnNoError(func() { k3.CheatItem(cms.ItemNoCrystal, instantFinishCost) })

	k3.ReqDgInstantFinishTraining(trainingNo)
	if k3.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k3.GetLastErr())
	}
}

func TestDgTrainingContentStat(t *testing.T) {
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
		t.Fatalf(color.Red("login failed: %v"), k.GetLastErr())
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	defer restoreTrainingCmsData(prepareTrainingCmsData())
	defer restoreContentTicketCmsData(prepareContentTicketCmsData())

	k.ReqStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	k.ContinueOnNoError(func() { kaiju.CheatToUnlock(k, cms.GetDgAntUnlockRow(cms.TrainingAntPackNo)) })

	// prepareTrainingCmsData에서 설정한 값만 테스트 한다.
	for i := 0; i < 3; i++ {
		row := cms.DgTrainingArr[i]
		trainingNo := row.No

		for lv := int32(0); lv < row.TrainingMaxLv; lv += 1 {
			// reset 타입 티켓은 reset counter가 바뀌어야 리셋된다.
			k.CheatResetContent(cms.ResetContentTicketDaily)

			reqTime, reqCost, _ := cms.GetRequiredDgAntTrainingCost(row.TrainingCostPackNoRow, lv+1)

			k.ContinueOnNoError(func() { k.CheatItem(cms.ItemNoTrainingCost, int(reqCost)) })
			k.ReqDgStartTraining(trainingNo)
			if k.GetLastErr() != nil {
				t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
			}

			//t.Logf("start training: %d, %d", trainingNo, lv+1)

			curTraining := k.Store().Dungeon.Trainings[trainingNo]
			cost := wdg.CalDgTrainingCostToFinish(reqTime, curTraining)

			k.ContinueOnNoError(func() { k.CheatItem(cms.ItemNoCrystal, cost) })
			k.ReqDgInstantFinishTraining(trainingNo)
			if k.GetLastErr() != nil {
				t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
			}

			// curTraining = k.Store().Dungeon.Trainings[trainingNo]
			// t.Logf("finished training instantly: %d, %d", trainingNo, curTraining.Lv)
		}

		if row.No == 21 {
			checkAntTicketMaxCnt(t, k, cms.DgAntPack[cms.FDgAntPackNo(5)], row)
		}
		if row.No == 22 {
			checkAntTicketDuration(t, k, cms.DgAntPack[cms.FDgAntPackNo(1)], row)
		}
	}

	k.Logout()
	k.DevLogin(k.DevAccount(), k.DevPassword())
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("login failed: %v"), k.GetLastErr())
	}

	duration := cms.ContentTicket[cms.FContentTicketNo(1)].DurationTime
	sleepSeconds(duration)

	k.ReqStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	antPack := cms.DgAntPack[cms.FDgAntPackNo(5)]
	trainingRow := cms.DgTraining[cms.FDgTrainingNo(21)]
	checkAntTicketMaxCnt(t, k, antPack, trainingRow)

	antPack = cms.DgAntPack[cms.FDgAntPackNo(1)]
	trainingRow = cms.DgTraining[cms.FDgTrainingNo(22)]
	checkAntTicketDuration(t, k, antPack, trainingRow)

	// regen type 티켓은 시간이 흘러야 티켓이 증가 한다.
	antPack = cms.DgAntPack[cms.FDgAntPackNo(1)]
	trainingRow = cms.DgTraining[cms.FDgTrainingNo(11)]
	checkAntTicketMaxCnt(t, k, antPack, trainingRow)
}

func checkAntTicketMaxCnt(t *testing.T, k *kaiju.FKaiju, antPack *cms.FDgAntPackRow, trainingRow *cms.FDgTrainingRow) {
	ticket := k.Store().CheckIn.MapByItemTicket[antPack.ContentTicketNo]
	training := k.Store().Dungeon.Trainings[trainingRow.No]

	ticketCnt := k.CountItem(ticket.Row.TicketItemNo)
	expectedMaxAmountBoost := int(trainingRow.Value2) + int(trainingRow.IncreaseAmount2*float64(training.Lv-1))
	expectedTicketCnt := int(cms.ContentTicket[antPack.ContentTicketNo].MaxTicketAmount) + expectedMaxAmountBoost

	if ticket.GetMaxAmountBoost() != expectedMaxAmountBoost {
		t.Fatalf(color.Red("ticket maxAmountBoost mismatch: %d, %d != %d"), antPack.No, ticket.GetMaxAmountBoost(), expectedMaxAmountBoost)
	}
	if ticketCnt != expectedTicketCnt {
		t.Fatalf(color.Red("ticket count mismatch: %d, %d != %d"), antPack.No, ticketCnt, expectedTicketCnt)
	}
}

func checkAntTicketDuration(t *testing.T, k *kaiju.FKaiju, antPack *cms.FDgAntPackRow, trainingRow *cms.FDgTrainingRow) {
	training := k.Store().Dungeon.Trainings[trainingRow.No]
	ticket := k.Store().CheckIn.MapByItemTicket[antPack.ContentTicketNo]

	ticketDurationBoost := ticket.GetDurationBoost()
	expectedDurationBoost := int(trainingRow.Value2) + int(trainingRow.IncreaseAmount2*float64(training.Lv-1))
	if ticketDurationBoost < expectedDurationBoost {
		t.Fatalf(color.Red("ticket duration boost: %d, %d < %d"), antPack.No, ticketDurationBoost, expectedDurationBoost)
	}
}

func prepareTrainingCmsData() ([]*cms.FDgTrainingRow, map[cms.FDgTrainingNo]*cms.FDgTrainingRow) {
	// Keep original mail cms data
	rollbackArr := make([]*cms.FDgTrainingRow, 0)
	rollbackMap := make(map[cms.FDgTrainingNo]*cms.FDgTrainingRow)
	rollbackArr = append(rollbackArr, cms.DgTrainingArr...)
	maps.Copy(rollbackMap, cms.DgTraining)

	// Replace mail cms table with test data

	// ant01 max amount count by training 1
	row1 := cms.DgTraining[cms.FDgTrainingNo(11)]
	row1.Attribute = cms.HeroStatTypeNone
	row1.ContentAttribute = cms.ContentStatTypeAnt01Enter
	row1.Value2 = 1
	row1.IncreaseAmount2 = 1

	// ant05 max amount count by training 2
	row2 := cms.DgTraining[cms.FDgTrainingNo(21)]
	row2.Attribute = cms.HeroStatTypeNone
	row2.ContentAttribute = cms.ContentStatTypeAnt05Enter
	row2.Value2 = 1
	row2.IncreaseAmount2 = 1

	// ant01 duration amount by training 3
	row3 := cms.DgTraining[cms.FDgTrainingNo(22)]
	row3.Attribute = cms.HeroStatTypeNone
	row3.ContentAttribute = cms.ContentStatTypeAnt01EnterDuration
	row3.Value2 = 1800
	row3.IncreaseAmount2 = 10

	return rollbackArr, rollbackMap
}

func prepareContentTicketCmsData() ([]*cms.FContentTicketRow, map[cms.FContentTicketNo]*cms.FContentTicketRow) {
	// Keep original mail cms data
	rollbackArr := make([]*cms.FContentTicketRow, 0)
	rollbackMap := make(map[cms.FContentTicketNo]*cms.FContentTicketRow)
	rollbackArr = append(rollbackArr, cms.ContentTicketArr...)
	maps.Copy(rollbackMap, cms.ContentTicket)

	// Replace mail cms table with test data

	// ant01 max amount count by training 1
	row1 := cms.ContentTicket[cms.FContentTicketNo(1)]
	row1.DurationTime = 1

	return rollbackArr, rollbackMap
}

func restoreTrainingCmsData(rollbackArr []*cms.FDgTrainingRow, rollbackMap map[cms.FDgTrainingNo]*cms.FDgTrainingRow) {
	cms.DgTrainingArr = rollbackArr
	cms.DgTraining = rollbackMap
}

func restoreContentTicketCmsData(rollbackArr []*cms.FContentTicketRow, rollbackMap map[cms.FContentTicketNo]*cms.FContentTicketRow) {
	cms.ContentTicketArr = rollbackArr
	cms.ContentTicket = rollbackMap
}

func instantFinishDgTraining(row *cms.FDgTrainingRow, lv int32, k *kaiju.FKaiju) error {
	reqTime, reqCost, _ := cms.GetRequiredDgAntTrainingCost(row.TrainingCostPackNoRow, lv)

	k.ContinueOnNoError(func() { k.CheatItem(cms.ItemNoTrainingCost, int(reqCost)) })
	k.ContinueOnNoError(func() { k.ReqDgStartTraining(row.No) })

	curTraining, ok := k.Store().Dungeon.Trainings[row.No]
	if !ok {
		return fmt.Errorf("no training: %v", k.GetLastErr())
	}

	cost := wdg.CalDgTrainingCostToFinish(reqTime, curTraining)

	k.ContinueOnNoError(func() { k.CheatItem(cms.ItemNoCrystal, cost) })
	k.ReqDgInstantFinishTraining(row.No)

	return k.GetLastErr()
}
*/
