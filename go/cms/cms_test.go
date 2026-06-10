package cms_test

import (
	"fs1/cms"
	"fs1/common/app"
	"fs1/common/zapper"
	"os"
	"testing"
)

var gVeryVerbose bool
var gLocale string

func TestDefault(t *testing.T) {
	gLocale = "ko"
	if err := cms.Init("", gLocale); err == nil {
		zapper.Debug("Loading done")

		t.Run("MainQuest", testMainQuest)

	} else {
		t.Fatalf("cms.Init() failed: %v", err)
	}
}

// testMainQuest — MainQuestArr 순번 불변식 (japchae testGuideQuest 포팅).
// `MainQuestArr[0]` 기본값(lazy 메모리 default)과 RefreshMainQuest 의 No+1 진행이
// "1부터 연속 오름차순" 불변식에 의존한다 — CSV 작성 실수를 여기서 잡는다.
func testMainQuest(t *testing.T) {
	if len(cms.MainQuestArr) == 0 {
		t.Fatal("MainQuestArr is empty — main quest requires at least one row")
	}

	for i := 0; i < len(cms.MainQuestArr); i++ {
		row := cms.MainQuestArr[i]

		expectedNo := int32(i + 1)
		actualNo := int32(row.No)
		if actualNo != expectedNo {
			t.Fatalf("MainQuestArr is expected to be in consecutive ascending order starting from 1, but element at index %d has No = %d (expected %d)", i, actualNo, expectedNo)
		}

		// 보상 (ItemNo, Amount) 배열 쌍 길이 일치
		if len(row.RewardItemNos) != len(row.RewardItemAmounts) {
			t.Fatalf("MainQuest %d reward arrays length mismatch: nos %d != amounts %d",
				row.No, len(row.RewardItemNos), len(row.RewardItemAmounts))
		}
	}
}

func TestMain(m *testing.M) {
	app.Init(&app.FContext{
		Name:          "cmstest",
		ShortName:     "CT",
		RunEnv:        "development",
		ConfigFolders: []string{"../cmstool/config"},
	})

	ret := m.Run()
	app.Cleanup()

	os.Exit(ret)
}
