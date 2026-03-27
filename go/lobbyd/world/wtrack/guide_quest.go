package wtrack

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fmt"
	"fs1/cms"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/serr"
)

func accumulateToGuideQuestDiff(s genv.ISession, trackingType cms.ETrackingType,
	added, cond1, cond2 int, trackDiff *genv.FTrackDiff) {

	trackStore := s.Store().Track
	if trackStore.GuideQuest.Rewarded {
		return
	}

	questType, ok := cms.MapTrackingTypeToQuestType(trackingType)
	if !ok {
		return
	}

	guideQuestRow := trackStore.GuideQuest.Row
	if guideQuestRow == nil {
		guideQuestRow = cms.GuideQuestArr[0]
	}

	oldCount := trackStore.GuideQuest.Count
	if trackDiff.GuideQuest != nil && trackDiff.GuideQuest.Row != nil {
		oldCount = int(trackDiff.GuideQuest.Count)
	}

	if guideQuestRow.QuestType != questType {
		return
	}

	if guideQuestRow.UsePlayTrack {
		return
	}

	if oldCount >= int(guideQuestRow.QuestCount) {
		return
	}

	if !genv.IsQuestConditionMet(questType, guideQuestRow.ConditionValue1,
		guideQuestRow.ConditionValue2, cond1, cond2) {
		return
	}

	newCount := oldCount + added
	if newCount > int(guideQuestRow.QuestCount) {
		newCount = int(guideQuestRow.QuestCount)
	}

	trackDiff.GuideQuest.Row = guideQuestRow
	trackDiff.GuideQuest.Count = newCount
}

func applyGuideQuestDiff(s genv.ISession, diff *genv.FTrackDiff) {
	if diff.GuideQuest == nil || diff.GuideQuest.Row == nil {
		return
	}

	s.Store().Track.GuideQuest = diff.GuideQuest
}

func IsGuideQuestCompleted(s *session.FSession) *serr.FError {
	guideQuest := s.Store().Track.GuideQuest
	if guideQuest.Row == nil {
		guideQuest.Row = cms.GuideQuestArr[0]
	}

	if guideQuest.Rewarded {
		return serr.New(serr.CodeAlreadyRewarded, fmt.Errorf("guide quest already rewarded (guideQuestNo: %d)",
			guideQuest.Row.No))
	}

	guideQuestRow := guideQuest.Row
	err := fmt.Errorf("guide quest is incomplete (guideQuestNo: %d, count: %d)",
		guideQuestRow.No, guideQuest.Count)

	if guideQuestRow.UsePlayTrack {
		return IsPlayTrackQuestCompleted(s, guideQuestRow.QuestType, guideQuestRow.QuestCount,
			guideQuestRow.ConditionValue1, guideQuestRow.ConditionValue2)
	}

	if cms.IsAccumulatingQuestType(guideQuestRow.QuestType) {
		if guideQuest.Count >= int(guideQuestRow.QuestCount) {
			return nil // ok
		}
		return serr.New(serr.CodeQuestIncomplete, err)
	} else {
		if !CanRewardQuestInProgress(s, guideQuestRow.QuestType, guideQuestRow.QuestCount,
			guideQuestRow.ConditionValue1, guideQuestRow.ConditionValue2, cms.QuestPackNoInvalid) {
			return serr.New(serr.CodeQuestIncomplete, err)
		}

		return nil // ok
	}
}

func RewardGuideQuest(s genv.ISession, guideQuestNo cms.FGuideQuestNo, rewarded bool) {
	trackStore := s.Store().Track
	if rewarded {
		trackStore.GuideQuest.Rewarded = rewarded
	} else {
		trackStore.GuideQuest.Row = cms.GuideQuest[guideQuestNo]
		trackStore.GuideQuest.Count = 0
	}
}

func RefreshGuideQuest(userId cms.FUserId, store *genv.FStore) error {
	if store.Track.GuideQuest.Row == nil {
		store.Track.GuideQuest.Row = cms.GuideQuestArr[0]
	}

	// 기획 데이터가 새로 추가된 경우 대응
	if store.Track.GuideQuest.Rewarded {
		lastGuideQuestRow := cms.GuideQuestArr[len(cms.GuideQuestArr)-1]
		if lastGuideQuestRow.No > store.Track.GuideQuest.Row.No {
			store.Track.GuideQuest.Row = lastGuideQuestRow
			store.Track.GuideQuest.Count = 0
			store.Track.GuideQuest.Rewarded = false
			if err := wdb.SaveGuideQuestReward(userId, nil, lastGuideQuestRow.No, 0, false); err != nil {
				return err
			}
		}
	}

	return nil
}
*/
