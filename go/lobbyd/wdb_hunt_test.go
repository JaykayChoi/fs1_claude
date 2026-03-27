package main

// FS1: 이전 프로젝트의 테스트 코드. 주석 처리된 패키지 의존으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"database/sql"
	"errors"
	"fs1/cms"
	"fs1/common/color"
	"fs1/common/random"
	"fs1/lobbyd/wdb"
	"testing"
)

func TestHunts(t *testing.T) {
	accountId, userId, _ := createTestAccount()

	if !gKeepTestDb {
		defer removeTestAccount(accountId, userId)
	}

	// Try to load non-existing record
	_, err := wdb.GetHunt(userId)
	if !errors.Is(err, sql.ErrNoRows) {
		t.Fatalf("Hunts table should be empty")
	}

	// Start hunting
	rng := random.NewUnlocked()
	req := &wdb.FHuntToCreate{
		UserId:           userId,
		Area1No:          101,
		Area2No:          102,
		Area3No:          103,
		CurrentStageNo:   cms.AdvArea[101].AdvStageNo[0],
		CurrentStageSeed: rng.State(),
		HuntCondNo:       1,
		ResetCounter:     1,
	}
	err = wdb.CreateHunt(req)
	if err != nil {
		t.Fatalf("Star hunt failed: %s", err.Error())
	}

	myHunt, err := wdb.GetHunt(userId)
	if err != nil {
		t.Fatalf("Loading Hunts table failed")
	}

	if myHunt.Area1No != cms.FAdvAreaNo(req.Area1No) || myHunt.Area2No != cms.FAdvAreaNo(req.Area2No) ||
		myHunt.Area3No != cms.FAdvAreaNo(req.Area3No) || myHunt.CurrentStageRow.No != req.CurrentStageNo {
		t.Fatalf("Mismatched starting hunt record")
	}
	if myHunt.TotalStageCount != 0 {
		t.Fatalf("Mismatched TotalStageCount")
	}
	if myHunt.ResetCounter != 1 {
		t.Fatalf("Mismatched ResetCounter")
	}

	// Win hunting
	rng = random.NewUnlocked()
	win := &wdb.FHuntToWin{
		UserId:           userId,
		CurrentStageNo:   myHunt.CurrentStageRow.No + 1,
		CurrentStageSeed: rng.State(),
		TotalStageCount:  1,
	}
	err = wdb.WinHunt(win)
	if err != nil {
		t.Fatalf("WinHunt failed")
	}

	myHunt2, err := wdb.GetHunt(userId)

	if win.CurrentStageNo != myHunt2.CurrentStageRow.No || win.TotalStageCount != int32(myHunt2.TotalStageCount) {
		t.Fatalf("Mismatched starting hunt record")
	}

	// Move to another hunting stage
	rng = random.NewUnlocked()
	move := &wdb.FHuntToMove{
		UserId:           userId,
		CurrentStageNo:   myHunt.CurrentStageRow.No + 2,
		CurrentStageSeed: rng.State(),
	}
	err = wdb.MoveToHuntStage(move)
	if err != nil {
		t.Fatalf("MoveToHuntStage failed")
	}

	myHunt3, err := wdb.GetHunt(userId)

	if move.CurrentStageNo != myHunt3.CurrentStageRow.No {
		t.Fatalf("Mismatched hunt record by MoveToHuntStage")
	}
	if myHunt2.TotalStageCount != myHunt3.TotalStageCount {
		t.Fatalf("TotalStageCount must not be modified by MoveToHuntStage")
	}
}

func TestHuntCreationTimeUtil(t *testing.T) {
	accountId, userId, _ := createTestAccount()

	if !gKeepTestDb {
		defer removeTestAccount(accountId, userId)
	}

	rng := random.NewUnlocked()

	req := &wdb.FHuntToCreate{
		UserId:           userId,
		Area1No:          101,
		Area2No:          102,
		Area3No:          103,
		CurrentStageNo:   cms.AdvArea[101].AdvStageNo[0],
		CurrentStageSeed: rng.State(),
		HuntCondNo:       1,
		ResetCounter:     1,
	}
	err := wdb.CreateHunt(req)
	if err != nil {
		t.Fatalf("Star hunt failed: %s", err.Error())
	}

	if _, err := wdb.GetHunt(userId); err != nil {
		t.Fatalf("Loading Hunts table failed")
	}

	huntCondRow, err := cms.GetHuntConditionRow(req.HuntCondNo)
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	remainTimeInSec := huntCondRow.LimitTime
	if err := modifyHuntRecord(userId, 2, remainTimeInSec, cms.HuntStatePlaying); err != nil {
		t.Fatalf("modifyHuntCreationTime failed: %v", err)
	}

	myHunt2, err := wdb.GetHunt(userId)
	if myHunt2.ResetCounter != 2 {
		t.Fatalf("Loaded reset_counter: %d != 2", myHunt2.ResetCounter)
	}
	if myHunt2.RemainTimeInSec != remainTimeInSec {
		t.Fatalf("Loaded remainTimeInSec: %d != %d", myHunt2.RemainTimeInSec, remainTimeInSec)
	}
}

func modifyHuntRecord(userId cms.FUserId, resetCounter int32, remainTime int32, huntState cms.EHuntState) error {
	const query string = `UPDATE hunts SET reset_counter = ?, remain_time_sec = ?, state = ? WHERE user_id = ?`
	return wdb.GetDbe().ModifySingle(query, resetCounter, remainTime, huntState, userId)
}

func deleteHunt(userId cms.FUserId) {
	const query string = `DELETE FROM hunts WHERE user_id = ?`
	wdb.GetDbe().ModifySingle(query, userId)
}
*/
