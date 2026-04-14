package main

// FS1: 이전 프로젝트의 테스트 코드. 주석 처리된 패키지 의존으로 전체 주석 처리. 차후 복원 예정.

/*

import (
	"fs1/botm/kaiju"
	"fs1/cms"
	"fs1/common/color"
	"fs1/common/random"
	"fs1/lobbyd/gconf"
	"fs1/proto/c2l"
	"testing"
	"time"
)

func TestHuntAreaApi(t *testing.T) {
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

	DisableUserInitialItems()
	defer RestoreUserInitialItems()

	deleteHunt(k.UserId())

	k.ReqStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	k.ContinueOnNoError(func() { kaiju.CheatToUnlock(k, cms.HuntButtonUnlockRow) })
	k.ReqStatus()

	k.AdvCreate()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("adv start: %v"), k.GetLastErr())
	}

	// Create hunting
	createPacket := &c2l.FHuntCreate{
		Area1No:    102,
		HuntCondNo: 2,
	}

	cheatWinLastStage(t, k, createPacket.Area1No)

	huntCondRow := cms.HuntCond[createPacket.HuntCondNo]

	prevItemNo := huntCondRow.ItemNo
	prevItemAmount := huntCondRow.Amount
	defer restoreHuntCond(huntCondRow, prevItemNo, prevItemAmount)
	huntCondRow.ItemNo = cms.ItemArr[0].No
	huntCondRow.ItemNoRow = cms.ItemArr[0]
	huntCondRow.Amount = 1

	k.HuntCreate(createPacket)
	if k.GetLastErr() == nil {
		t.Fatal(color.Red("Hunt starting must be failed without cost"))
	}

	k2, err := prepareDevCloneToPlay(k)
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	costItem := huntCondRow.ItemNoRow.No
	costAmount := int(huntCondRow.Amount)
	k2.CheatItem(costItem, costAmount)
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat/item inc req failed: %v"), k2.GetLastErr())
	}

	countBefore := k2.CountItem(costItem)

	k2.HuntCreate(createPacket)
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("Hunt starting failed: %v"), k2.GetLastErr())
	}

	countAfter := k2.CountItem(costItem)

	if countBefore != countAfter+costAmount {
		t.Fatalf("Item consume amount error: %d != %d + %d", countBefore, countAfter, costAmount)
	}

	k2.HuntCreate(createPacket)
	if k2.GetLastErr() == nil {
		t.Fatalf(color.Red("Duplicated hunt starting must be failed: %v"), k2.GetLastErr())
	}

	k3, err := prepareDevCloneToPlay(k)
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	// Win the hunting
	req2 := &c2l.FHuntWin{
		StageNo: k3.GetHunt().CurrentStageRow.No,
	}
	k3.HuntResume(req2.StageNo)
	k3.ContinueOnNoError(func() { k3.HuntWin(req2) })
	k3.ContinueOnNoError(func() { k3.HuntStatus() })

	if k3.GetLastErr() != nil {
		t.Fatalf(color.Red("hunt resume, win, status: %v"), k3.GetLastErr())
	}

	if len(k3.GetHunt().AccRewards.Items) == 0 {
		t.Fatal(color.Red("No accumulated hunt rewards."))
	}

	// HuntWin signifies the beginning of another hunt, so we can refer to HuntLose here.
	loseReq := &c2l.FHuntLose{
		StageNo: k3.GetHunt().CurrentStageRow.No,
		WaveNo:  k3.GetHunt().CurrentStageRow.AdvWaveNo[0],
	}
	k3.HuntLose(loseReq)
	if k3.GetLastErr() != nil {
		t.Fatalf(color.Red("hunt lose: %v"), k3.GetLastErr())
	}

	changeReq := &c2l.FHuntChange{
		Area1No: 103,
	}

	k3.HuntChange(changeReq)
	if k3.GetLastErr() == nil {
		t.Fatal(color.Red("hunt change with unexpolored area should be failed"))
	}

	k4, err := prepareDevCloneToPlay(k)
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	changeReq = &c2l.FHuntChange{
		Area1No: 101,
	}
	k4.HuntChange(changeReq)
	if k4.GetLastErr() != nil {
		t.Fatalf(color.Red("hunt change: %v"), k.GetLastErr())
	}
}

func TestHuntClearAfterTimeout(t *testing.T) {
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

	DisableUserInitialItems()
	defer RestoreUserInitialItems()

	deleteHunt(k.UserId())

	k.ReqStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	k.ContinueOnNoError(func() { kaiju.CheatToUnlock(k, cms.HuntButtonUnlockRow) })
	k.ReqStatus()

	k.AdvCreate()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("adv start: %v"), k.GetLastErr())
	}

	// Prepare Hunt start packet
	createPacket := &c2l.FHuntCreate{
		Area1No:    101,
		Area2No:    102,
		Area3No:    103,
		HuntCondNo: 2,
	}

	cheatWinLastStage(t, k, createPacket.Area3No)

	huntCondRow := cms.HuntCond[createPacket.HuntCondNo]

	prevLimitTime := huntCondRow.LimitTime
	huntCondRow.LimitTime = 1
	defer rollbackHuntLimitTime(huntCondRow, prevLimitTime)

	// Give items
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

	time.Sleep(time.Millisecond * 1100)

	req := &c2l.FHuntWin{
		StageNo: k.GetHunt().CurrentStageRow.No,
	}
	k.HuntWin(req)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Last HuntWin must succeed: %v"), k.GetLastErr())
	}
	if k.GetHunt().RemainTimeInSec != 0 {
		t.Fatalf(color.Red("Remaining time must be 0 not %d"), k.GetHunt().RemainTimeInSec)
	}
}

func TestHuntTimeout(t *testing.T) {
	// login first
	config := &kaiju.FConfig{
		HttpClient: newTestHttpClient(),
	}
	k := kaiju.New(config)
	k.DevLogin("TestHunt", "Pa1234$!")
	if k.GetLastErr() != nil {
		t.Fatalf("login failed: %v", k.GetLastErr())
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	DisableUserInitialItems()
	defer RestoreUserInitialItems()

	deleteHunt(k.UserId())

	k.ReqStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	k.ContinueOnNoError(func() { kaiju.CheatToUnlock(k, cms.HuntButtonUnlockRow) })
	k.ReqStatus()

	k.AdvCreate()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("adv start: %v"), k.GetLastErr())
	}

	// Prepare Hunt start packet
	startPacket := &c2l.FHuntCreate{
		Area1No:    101,
		Area2No:    102,
		Area3No:    103,
		HuntCondNo: 2,
	}

	cheatWinLastStage(t, k, startPacket.Area3No)

	huntCondRow := cms.HuntCond[startPacket.HuntCondNo]

	prevLimitTime := huntCondRow.LimitTime
	huntCondRow.LimitTime = 1
	defer rollbackHuntLimitTime(huntCondRow, prevLimitTime)

	// Give items
	costItem := huntCondRow.ItemNoRow.No
	costAmount := int(huntCondRow.Amount)
	k.CheatItem(costItem, costAmount)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat/item inc req failed: %v"), k.GetLastErr())
	}

	alignExecutionAtBeginOfSecond()

	k.HuntCreate(startPacket)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Hunt starting failed: %v"), k.GetLastErr())
	}

	// Logout is going to extend Hunt timeout.
	k.Logout()
	time.Sleep(time.Millisecond * 1100)
	k.DevLogin(k.DevAccount(), k.DevPassword())

	k.ReqStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}
	if k.GetHunt().HuntState != cms.HuntStatePaused {
		t.Fatal(color.Red("Hunt must be paused before timeout"))
	}

	k.HuntResume(k.GetHunt().CurrentStageRow.No)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	// Check whether Hunt is timeout
	req := &c2l.FHuntWin{
		StageNo: k.GetHunt().CurrentStageRow.No,
	}

	k.HuntWin(req)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}
	if k.GetHunt().CurrentStageRow == nil {
		t.Fatal(color.Red("Hunt must not be nil before timeout"))
	}
}

func TestHuntPause(t *testing.T) {
	// login first
	config := &kaiju.FConfig{
		HttpClient: newTestHttpClient(),
	}
	k := kaiju.New(config)
	k.DevLogin("TestHunt", "Pa1234$!")
	if k.GetLastErr() != nil {
		t.Fatalf("login failed: %v", k.GetLastErr())
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	DisableUserInitialItems()
	defer RestoreUserInitialItems()

	deleteHunt(k.UserId())

	k.ReqStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	k.ContinueOnNoError(func() { kaiju.CheatToUnlock(k, cms.HuntButtonUnlockRow) })
	k.ReqStatus()

	k.AdvCreate()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("adv start: %v"), k.GetLastErr())
	}

	myHunt := k.GetHunt()

	// Prepare Hunt start packet
	createPacket := &c2l.FHuntCreate{
		Area1No:    101,
		Area2No:    102,
		Area3No:    103,
		HuntCondNo: 2,
	}

	cheatWinLastStage(t, k, createPacket.Area3No)

	huntCondRow := cms.HuntCond[createPacket.HuntCondNo]

	prevLimitTime := huntCondRow.LimitTime
	huntCondRow.LimitTime = 1
	defer rollbackHuntLimitTime(huntCondRow, prevLimitTime)

	// Give items
	costItem := huntCondRow.ItemNoRow.No
	costAmount := int(huntCondRow.Amount)
	k.CheatItem(costItem, costAmount)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat/item inc req failed: %v"), k.GetLastErr())
	}

	alignExecutionAtBeginOfSecond()

	k.HuntCreate(createPacket)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Hunt starting failed: %v"), k.GetLastErr())
	}
	if myHunt.HuntState != cms.HuntStatePlaying {
		t.Fatal(color.Red("Hunt should be playing"))
	}

	k.HuntPause(k.GetHunt().CurrentStageRow.No)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Hunt pause failed: %v"), k.GetLastErr())
	}
	if myHunt.HuntState != cms.HuntStateStopped {
		t.Fatal(color.Red("Hunt should be stopped"))
	}

	time.Sleep(time.Millisecond * 1100)

	req := &c2l.FHuntWin{
		StageNo: k.GetHunt().CurrentStageRow.No,
	}
	k.HuntWin(req)
	if k.GetLastErr() == nil {
		t.Fatal(color.Red("Cannot win during paused"))
	}

	k2, err := prepareDevCloneToPlay(k)
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	myHunt = k2.GetHunt()
	if myHunt.HuntState != cms.HuntStateStopped {
		t.Fatalf(color.Red("Hunt should be stopped: %v"), myHunt.HuntState)
	}

	req2 := &c2l.FHuntLose{
		StageNo: myHunt.CurrentStageRow.No,
	}
	k2.HuntLose(req2)
	if k2.GetLastErr() == nil {
		t.Fatal(color.Red("Cannot lose during paused"))
	}

	k3, err := prepareDevCloneToPlay(k)
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	myHunt = k3.GetHunt()

	k3.HuntResume(k3.GetHunt().CurrentStageRow.No)
	if k3.GetLastErr() != nil {
		t.Fatalf(color.Red("Hunt resume failed: %v"), k3.GetLastErr())
	}
	if myHunt.HuntState != cms.HuntStatePlaying {
		t.Fatal(color.Red("Hunt should be playing"))
	}

	req.Finish = true
	k3.HuntWin(req)
	if k3.GetLastErr() != nil {
		t.Fatal(color.Red("Hunt win failed"))
	}
}

func TestHuntDailyReset(t *testing.T) {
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
	k.DevLogin("TestHunt", "Pa1234$!")
	if k.GetLastErr() != nil {
		t.Fatalf("login failed: %v", k.GetLastErr())
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	DisableUserInitialItems()
	defer RestoreUserInitialItems()

	deleteHunt(k.UserId())

	k.ReqStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	k.ContinueOnNoError(func() { kaiju.CheatToUnlock(k, cms.HuntButtonUnlockRow) })
	k.ReqStatus()

	k.AdvCreate()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("adv start: %v"), k.GetLastErr())
	}

	myHunt := k.GetHunt()

	createHunt(t, k)
	todayResetCounter := myHunt.ResetCounter
	yesterdayResetCounter := todayResetCounter - 1

	// Make an yesterday's hunt
	k.Logout()
	modifyHuntRecord(k.UserId(), int32(yesterdayResetCounter), myHunt.RemainTimeInSec, cms.HuntStatePlaying)

	// If you try to login yesterday's hunt will be gone
	k.DevLogin(k.DevAccount(), k.DevPassword())
	k.ReqStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}
	if k.GetHunt().HuntState != cms.HuntStateReady {
		t.Fatal(color.Red("Hunt must be ready to create after reset time"))
	}

	// Rollback to a today's hunt
	k.Logout()
	modifyHuntRecord(k.UserId(), int32(todayResetCounter), myHunt.HuntConditionRow.LimitTime, cms.HuntStatePaused)

	// Hunt status must be succeeded since one seccond is left.
	k.DevLogin(k.DevAccount(), k.DevPassword())
	k.ReqStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}
	if k.GetHunt().HuntState != cms.HuntStatePaused {
		t.Fatal(color.Red("Hunt must be paused"))
	}

	k.HuntResume(k.GetHunt().CurrentStageRow.No)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Hunt resume failed: %v"), k.GetLastErr())
	}
	if k.GetHunt().HuntState != cms.HuntStatePlaying {
		t.Fatal(color.Red("Hunt must be playing"))
	}

	// Win hunt should succeed since one second is left.
	req := &c2l.FHuntWin{
		StageNo: k.GetHunt().CurrentStageRow.No,
	}
	k.HuntWin(req)
	if k.GetLastErr() != nil {
		t.Fatal(color.Red("Win hunt failed"))
	}

	req2 := &c2l.FHuntLose{
		StageNo: k.GetHunt().CurrentStageRow.No,
	}
	k.HuntLose(req2)
	if k.GetLastErr() != nil {
		t.Fatal(color.Red("Lose hunt failed"))
	}

	k.Logout()
	modifyHuntRecord(k.UserId(), int32(todayResetCounter), 0, cms.HuntStatePlaying)
	k.DevLogin(k.DevAccount(), k.DevPassword())
	k.ReqStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}
	if k.GetHunt().HuntState != cms.HuntStateFinished {
		t.Fatal(color.Red("Hunt must be finish state"))
	}
}

func TestHuntRewards(t *testing.T) {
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
	k.DevLogin("TestHunt", "Pa1234$!")
	if k.GetLastErr() != nil {
		t.Fatalf("login failed: %v", k.GetLastErr())
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	DisableUserInitialItems()
	defer RestoreUserInitialItems()

	deleteHunt(k.UserId())

	k.ReqStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	k.ContinueOnNoError(func() { kaiju.CheatToUnlock(k, cms.HuntButtonUnlockRow) })
	k.ReqStatus()

	k.AdvCreate()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("adv start: %v"), k.GetLastErr())
	}

	myHunt := k.GetHunt()

	// Prepare hunt rewards
	createHunt(t, k)
	todayResetCount := myHunt.ResetCounter

	req := &c2l.FHuntWin{
		StageNo: myHunt.CurrentStageRow.No,
		Finish:  true,
	}
	k.HuntWin(req)
	if k.GetLastErr() != nil {
		t.Fatal(color.Red("Win hunt failed"))
	}

	k.Logout()

	// Make an yesterday's hunt
	yesterdayResetCount := todayResetCount - 1
	modifyHuntRecord(k.UserId(), int32(yesterdayResetCount), myHunt.HuntConditionRow.LimitTime, cms.HuntStatePlaying)

	// Check hunt rewards
	k.DevLogin(k.DevAccount(), k.DevPassword())
	k.ReqStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}
	if k.GetHunt().HuntState != cms.HuntStateReady {
		t.Fatal(color.Red("Hunt must be ready to create after reset time"))
	}
	if len(k.GetHunt().AccRewards.Items) == 0 {
		t.Fatal(color.Red("No accumulated hunt rewards."))
	}

	k.ContinueOnNoError(func() { kaiju.CheatToUnlock(k, cms.HuntButtonUnlockRow) })
	k.ReqStatus()

	createHunt(t, k)
	if k.GetHunt().HuntState != cms.HuntStatePlaying {
		t.Fatal(color.Red("Hunt must be playing"))
	}
	k.Logout()

	k.DevLogin(k.DevAccount(), k.DevPassword())
	k.ReqStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}
	if len(k.GetHunt().AccRewards.Items) != 0 {
		t.Fatal(color.Red("Accumulated hunt rewards must be cleared after hunt creation."))
	}
}

func TestHuntTraining(t *testing.T) {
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
	k.DevLogin("TestHuntTr", "Pa1234$!")
	if k.GetLastErr() != nil {
		t.Fatalf("login failed: %v", k.GetLastErr())
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	DisableUserInitialItems()
	defer RestoreUserInitialItems()

	k.ReqStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	k.ContinueOnNoError(func() { kaiju.CheatToUnlock(k, cms.HuntButtonUnlockRow) })
	k.ReqStatus()

	row := cms.HuntTrainingPackArr[0]

	k.ReqHuntTraining(row.No)
	if k.GetLastErr() == nil {
		t.Fatal(color.Red("hunt training must be failed without cost item"))
	}

	grade := int32(1)
	lv1 := int32(1)

	toBeFailed := false
	maxStep := cms.GetHuntTrainingMaxStep(row.No, grade, lv1)
	for i := 0; i < int(maxStep); i++ {
		stepUpHuntTraining(t, k, row, toBeFailed)
	}

	// 레벨업은 다른 훈련들도 모두 max step이어야 가능하다.
	toBeFailed = true
	stepUpHuntTraining(t, k, row, toBeFailed)

	k2, _ := prepareDevCloneToPlay(k)
	k2.ContinueOnNoError(func() { kaiju.CheatToUnlock(k2, cms.HuntButtonUnlockRow) })
	k2.ReqStatus()

	// 나머지도 max step으로 올린다.
	toBeFailed = false
	for i, row := range cms.HuntTrainingPackArr {
		if i == 0 {
			continue
		}
		maxStep := cms.GetHuntTrainingMaxStep(row.No, grade, lv1)
		for i := 0; i < int(maxStep); i++ {
			stepUpHuntTraining(t, k2, row, toBeFailed)
		}
	}
	// 이제 레벨업이 성공해야 한다.
	stepUpHuntTraining(t, k2, row, toBeFailed)

	if k2.Store().HuntContent.TrainingInfo.Lv != 2 {
		t.Fatalf("hunt training lv up failed")
	}

	// Grade up은 루프를 많이 돌아야해서 유닛테스틀 건너뛴다.
}

func rollbackHuntLimitTime(huntCondRow *cms.FHuntCondRow, preVal int32) {
	huntCondRow.LimitTime = preVal
}

func createHunt(t *testing.T, k *kaiju.FKaiju) {
	createPacket := &c2l.FHuntCreate{
		Area1No:    101,
		Area2No:    201,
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
}

func restoreHuntCond(huntCondRow *cms.FHuntCondRow, prevItemNo cms.FItemNo, prevAmount int32) {
	huntCondRow.ItemNo = prevItemNo
	huntCondRow.ItemNoRow = cms.Item[prevItemNo]
	huntCondRow.Amount = prevAmount
}

// prevent hunt timeout of 1 second
// server calculates the remaining time in seconds
// consider this case when we set hunt time to 1 second for fast testing
//  1. server creates the hunt at 0.7 sec
//  2. server set the start time 0 in seconds
//  3. client receives the response and the next request arrives to server at 1.1 sec (slow)
//  4. server set hunt time 1 in seconds, 1 sec passed, and the hunt is finished
//
// use following function before creating the hunt
// because almost all machines can process creating hunt and next request before next second comes
func alignExecutionAtBeginOfSecond() {
	milli := time.Now().Nanosecond() / 1e6
	if milli > 500 {
		time.Sleep(time.Millisecond * time.Duration(1000-milli))
	}
}

func stepUpHuntTraining(t *testing.T, k *kaiju.FKaiju, packRow *cms.FHuntTrainingPackRow, toBeFailed bool) {
	myTrainingInfo := k.Store().HuntContent.TrainingInfo

	reqGrade := myTrainingInfo.Grade
	reqLv := myTrainingInfo.Lv
	reqStep := int32(0)
	if curTraining, ok := myTrainingInfo.Trainings[packRow.No]; ok {
		reqStep = curTraining.Step
	}

	costItem, costAmount := cms.GetRequiredHuntTrainingCost(packRow, reqGrade, reqLv, reqStep)
	k.CheatItem(costItem, int(costAmount))
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat/item inc req failed: %v"), k.GetLastErr())
	}

	k.ReqHuntTraining(packRow.No)
	if toBeFailed {
		if k.GetLastErr() == nil {
			t.Fatalf(color.Red("must be failed: (%d, %d)"), packRow.No)
		}
		return
	}

	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	retGrade := myTrainingInfo.Grade
	retLv := myTrainingInfo.Lv
	retStep := myTrainingInfo.Trainings[packRow.No].Step

	maxLv := cms.GetHuntTrainingMaxLv(packRow.No, reqGrade)
	maxStep := cms.GetHuntTrainingMaxStep(packRow.No, reqGrade, reqLv)

	if reqLv == maxLv && reqStep == maxStep {
		if retGrade != reqGrade+1 || retLv != 1 || retStep != 0 {
			t.Fatalf("wrong hunt training result for grade up: (%d, %d, %d) -> (%d, %d, %d)", reqGrade, reqLv, reqStep, retGrade, retLv, retStep)
		}
	} else if reqStep == maxStep {
		if retGrade != reqGrade || retLv != reqLv+1 || retStep != 0 {
			t.Fatalf("wrong hunt training result for lv up: (%d, %d, %d) -> (%d, %d, %d)", reqGrade, reqLv, reqStep, retGrade, retLv, retStep)
		}
	} else {
		if retGrade == reqGrade+1 {
			if retLv != 1 || retStep != 0 {
				t.Fatalf("wrong hunt training result for step up: (%d, %d, %d) -> (%d, %d, %d)", reqGrade, reqLv, reqStep, retGrade, retLv, retStep)
			}
		} else if retGrade == reqGrade && retLv == reqLv+1 {
			if retStep != 0 {
				t.Fatalf("wrong hunt training result for step up: (%d, %d, %d) -> (%d, %d, %d)", reqGrade, reqLv, reqStep, retGrade, retLv, retStep)
			}
		} else if retGrade == reqGrade && retLv == reqLv {
			if retStep != reqStep+1 {
				t.Fatalf("wrong hunt training result for step up: (%d, %d, %d) -> (%d, %d, %d)", reqGrade, reqLv, reqStep, retGrade, retLv, retStep)
			}
		} else {
			t.Fatalf("wrong hunt training result for step up: (%d, %d, %d) -> (%d, %d, %d)", reqGrade, reqLv, reqStep, retGrade, retLv, retStep)
		}
	}
}

*/