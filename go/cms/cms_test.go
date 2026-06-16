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

		// auto-finish 퀘스트는 보상이 없어야 한다 — questcount 도달 시 보상 없이 바로 다음
		// 퀘스트로 전진(/track/mainquest/complete)하는 퀘스트이기 때문이다.
		if row.IsAutoFinishOnComplete && len(row.RewardItemNos) > 0 {
			t.Fatalf("MainQuest %d: IsAutoFinishOnComplete=true must NOT define a reward (RewardItemNos: %v)",
				row.No, row.RewardItemNos)
		}

		// auto-finish 퀘스트는 QuestCount >= 1 이어야 한다 — 비적립형 완료 판정이
		// GetNonAccumulatingValue(미구현 타입은 0) >= QuestCount 이므로, QuestCount==0 이면
		// 값 0 으로도 즉시 완료되는 오완료(false-completion)가 발생한다.
		if row.IsAutoFinishOnComplete && row.QuestCount < 1 {
			t.Fatalf("MainQuest %d: IsAutoFinishOnComplete=true must have QuestCount >= 1 (got %d)",
				row.No, row.QuestCount)
		}

		// auto-finish 퀘스트는 "완료 값이 구현된" tracking type 만 허용한다. 미구현(서버
		// GetNonAccumulatingValue 가 0 // TODO 인) Production/ArrivePort/HasCargo/RecruitCrew 를
		// auto-finish 로 표시하면 값 0 < QuestCount 라 영구 미완료(stuck)가 되어 플레이어가 막힌다.
		// 완료 가능 집합: GetItem(적립 카운트), HasItem/PlaceFacility(현재상태 구현),
		// EnterInn(입장=완료, 서버 값 1). IMPORTANT: GetNonAccumulatingValue/적립 경로에 완료 값을
		// 구현해 새 타입을 auto-finish 가능하게 만들면 이 집합도 함께 갱신할 것.
		if row.IsAutoFinishOnComplete {
			switch row.TrackingType {
			case cms.TrackingTypeGetItem, cms.TrackingTypeHasItem,
				cms.TrackingTypePlaceFacility, cms.TrackingTypeEnterInn:
				// ok — 완료 값이 구현된 타입
			default:
				t.Fatalf("MainQuest %d: IsAutoFinishOnComplete=true on tracking type %v has no implemented completion value (would be permanently stuck)",
					row.No, row.TrackingType)
			}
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
