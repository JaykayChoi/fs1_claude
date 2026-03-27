package wtrack

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
	"time"
)

func RefreshHuntWantedQuest(userId cms.FUserId, store *genv.FStore) error {
	trackStore := store.Track
	now := time.Now()
	if cms.ShouldReset(cms.ResetCycleWeekly, trackStore.HuntWantedQuests.QuestUpdatedTime,
		now, gconf.ResetCycleHour, gconf.ResetCycleWeekday, gconf.ResetCycleDay) {

		trackStore.HuntWantedQuests.Quests = make(map[cms.FHuntWantedNo]*genv.FHuntWantedQuest)
		trackStore.HuntWantedQuests.QuestUpdatedTime = now
	}
	return nil
}

func accumulateToHuntWantedQuestDiff(s genv.ISession, trackingType cms.ETrackingType,
	added, cond1 int, now time.Time, trackDiff *genv.FTrackDiff) {

	trackStore := s.Store().Track
	itemStore := s.Store().Inven
	monVariationPackNo := cms.FMonVariationPackNo(cond1)
	monVariationPackRow := cms.MonVariationPack[monVariationPackNo]

	// 퀘스트가 없는 경우
	if monVariationPackRow == nil || monVariationPackRow.MonToFindNoRow == nil {
		return
	}

	// 발견안된 몬스터
	monItem, ok := itemStore.MapByMonToFindNo[monVariationPackRow.MonToFindNo]
	if !ok || monItem.Amount == 0 {
		return
	}

	questType, ok := cms.MapTrackingTypeToQuestType(trackingType)
	if !ok {
		return
	}

	// 퀘스트가 없는 경우
	huntWantedNoRow := monVariationPackRow.HuntWantedNoRow
	if huntWantedNoRow == nil {
		return
	}

	// 퀘스트 타입이 다른 경우
	if huntWantedNoRow.QuestType != questType {
		return
	}

	// 리셋 주기가 지난 경우
	if cms.ShouldReset(cms.ResetCycleWeekly, trackStore.HuntWantedQuests.QuestUpdatedTime,
		now, gconf.ResetCycleHour, gconf.ResetCycleWeekday, gconf.ResetCycleDay) {

		trackStore.HuntWantedQuests.Quests = make(map[cms.FHuntWantedNo]*genv.FHuntWantedQuest)
		trackStore.HuntWantedQuests.QuestUpdatedTime = now
	}

	// 이미 퀘스트 진행이 완료된 경우
	oldQuest, oldQuestOk := trackStore.HuntWantedQuests.Quests[huntWantedNoRow.No]
	if oldQuestOk && oldQuest.State != cms.QuestStateInProgress {
		return
	}

	oldDiff, oldDiffOk := trackDiff.HuntWantedQuest.Quests[huntWantedNoRow.No]
	oldCount := 0
	if oldDiffOk {
		if oldDiff.State != cms.QuestStateInProgress {
			return
		}
		oldCount = oldDiff.Count
	} else if oldQuestOk {
		oldCount = oldQuest.Count
	}
	newCount := oldCount + added

	questState := cms.QuestStateInProgress
	if newCount >= int(huntWantedNoRow.QuestCount) {
		newCount = int(huntWantedNoRow.QuestCount)
		questState = cms.QuestStateComplete
	}

	trackDiff.HuntWantedQuest.Quests[huntWantedNoRow.No] = &genv.FHuntWantedQuest{
		Row:   huntWantedNoRow,
		Count: newCount,
		State: questState,
	}
	trackDiff.HuntWantedQuest.QuestUpdatedTime = now
}

func applyHuntWantedQuestDiff(s genv.ISession, diff *genv.FTrackDiff) {
	if len(diff.HuntWantedQuest.Quests) == 0 {
		return
	}
	trackStore := s.Store().Track
	for no, questDiff := range diff.HuntWantedQuest.Quests {
		trackStore.HuntWantedQuests.Quests[no] = questDiff
	}

	trackStore.HuntWantedQuests.QuestUpdatedTime = diff.HuntWantedQuest.QuestUpdatedTime
	trackStore.HuntWantedQuestDirtyFlag = true
}

func RewardHuntWantedQuest(s genv.ISession, no cms.FHuntWantedNo, now time.Time) {
	trackStore := s.Store().Track
	quest, ok := trackStore.HuntWantedQuests.Quests[no]
	if !ok {
		zapper.Error("RewardHuntWantedQuest: quest not found",
			"HuntWantedNo", no,
			"AccountId", s.NumAccountId(),
			"UserId", s.NumUserId())
		return
	}

	quest.State = cms.QuestStateRewarded
	trackStore.HuntWantedQuests.QuestUpdatedTime = now
}
*/
