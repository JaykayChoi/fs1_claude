package main

// FS1: 이전 프로젝트의 테스트 코드. 주석 처리된 패키지 의존으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fs1/cms"
	"fs1/lobbyd/wdb"
	"testing"
	"time"
)

func TestDgTrainingDBOps(t *testing.T) {
	accountId, userId, _ := createTestAccount()

	if !gKeepTestDb {
		defer removeTestAccount(accountId, userId)
	}

	trainings := make(wdb.FDbDgTrainings)

	for i := int32(0); i < int32(3); i++ {
		cand := wdb.FDbDgTraining{
			StartedUs: time.Now().Unix(),
			Lv:        1,
		}
		trainings[i] = cand

		if i == 0 {
			if err := wdb.InsertDgTraining(userId, cms.FDgTrainingNo(i), cand, nil, nil); err != nil {
				t.Fatalf("Failed to save trainingState: %v", err)
			}
		} else {
			if err := wdb.UpdateDgTrainings(userId, trainings, nil, nil, nil); err != nil {
				t.Fatalf("Failed to save trainingState: %v", err)
			}
		}
	}

	loadedTrainings, err := wdb.LoadDgTrainings(userId)
	if err != nil {
		t.Fatalf("Failed to load training states: %v", err)
	}

	for key, elem := range trainings {
		trainingNo := cms.FDgTrainingNo(key)

		cand, ok := loadedTrainings[trainingNo]
		if !ok {
			t.Fatalf("Failed to load training states")
		}
		if cand.TrainingNo != trainingNo || cand.StartedUs != cms.FI64Id(elem.StartedUs) || cand.Lv != elem.Lv {
			t.Fatalf("Trainging states mismatched")
		}
	}

	replaceTraining := wdb.FDbDgTraining{
		StartedUs: time.Now().Unix(),
		Lv:        2,
	}
	trainings[1] = replaceTraining

	if err := wdb.UpdateDgTrainings(userId, trainings, nil, nil, nil); err != nil {
		t.Fatalf("Failed to save trainingState: %v", err)
	}

	loadedTrainings, err = wdb.LoadDgTrainings(userId)
	if err != nil {
		t.Fatalf("Failed to load training states: %v", err)
	}

	loadedReplacedTrainging := loadedTrainings[1]
	if loadedReplacedTrainging.StartedUs != cms.FI64Id(replaceTraining.StartedUs) ||
		loadedReplacedTrainging.Lv != replaceTraining.Lv {
		t.Fatalf("Updated training state mismatched")
	}
}
*/
