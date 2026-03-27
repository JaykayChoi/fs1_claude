package wtrack

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fmt"
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/session"
	"fs1/serr"
	"strconv"
	"strings"
)

var gPlayTrackKeys map[cms.ETrackingType]map[string]struct{}

func accumulateToPlayTrackDiff(s genv.ISession, trackingType cms.ETrackingType,
	added, cond1, cond2 int, trackDiff *genv.FTrackDiff) {

	condKeys := GetPlayTrackKeys(trackingType)
	if condKeys == nil {
		return
	}

	playTracks := s.Store().Track.PlayTracks
	for _, condKey := range condKeys {
		diffKey := fmt.Sprintf("%d:%s", trackingType, condKey)

		conds := strings.SplitN(condKey, ":", 2)
		cond1Str := conds[0]
		cond2Str := ""
		if len(conds) > 1 {
			cond2Str = conds[1]
		}

		var cmsCond1, cmsCond2 int32
		if v, err := strconv.Atoi(cond1Str); err == nil {
			cmsCond1 = int32(v)
		}
		if v, err := strconv.Atoi(cond2Str); err == nil {
			cmsCond2 = int32(v)
		}

		if !genv.IsConditionMet(trackingType, cmsCond1, cmsCond2, cond1, cond2) {
			continue
		}

		old, ok := trackDiff.PlayTracks[diffKey]
		if !ok {
			old, ok = playTracks[diffKey]
			if !ok {
				old = 0
			}
		}

		trackDiff.PlayTracks[diffKey] = old + int32(added)
	}
}

func applyPlayTrackDiff(s genv.ISession, diff *genv.FTrackDiff) {
	if len(diff.PlayTracks) == 0 {
		return
	}

	track := s.Store().Track
	track.PlayTrackDirtyFlag = true
	for key, value := range diff.PlayTracks {
		track.PlayTracks[key] = value
	}
}

func buildPlayTrackKeys() {
	gPlayTrackKeys = make(map[cms.ETrackingType]map[string]struct{})

	for _, row := range cms.GuideQuest {
		if !row.UsePlayTrack {
			continue
		}

		trackingType, ok := cms.MapQuestTypeToTrackingType(row.QuestType)
		if !ok {
			continue
		}

		if !cms.IsAccumulatingTrackingType(trackingType) {
			continue
		}

		if _, ok := gPlayTrackKeys[trackingType]; !ok {
			gPlayTrackKeys[trackingType] = make(map[string]struct{})
		}

		condKey := fmt.Sprintf("%d:%d", row.ConditionValue1, row.ConditionValue2)
		gPlayTrackKeys[trackingType][condKey] = struct{}{}
	}

	for _, row := range cms.Quest {
		if !row.UsePlayTrack {
			continue
		}

		trackingType, ok := cms.MapQuestTypeToTrackingType(row.QuestType)
		if !ok {
			continue
		}

		if !cms.IsAccumulatingTrackingType(trackingType) {
			continue
		}

		if _, ok := gPlayTrackKeys[trackingType]; !ok {
			gPlayTrackKeys[trackingType] = make(map[string]struct{})
		}

		condKey := fmt.Sprintf("%d:%d", row.ConditionValue1, row.ConditionValue2)
		gPlayTrackKeys[trackingType][condKey] = struct{}{}
	}

	for _, row := range cms.AchvQuest {
		if !row.UsePlayTrack {
			continue
		}

		trackingType, ok := cms.MapQuestTypeToTrackingType(row.QuestType)
		if !ok {
			continue
		}

		if !cms.IsAccumulatingTrackingType(trackingType) {
			continue
		}

		if _, ok := gPlayTrackKeys[trackingType]; !ok {
			gPlayTrackKeys[trackingType] = make(map[string]struct{})
		}

		condKey := fmt.Sprintf("%d:%d", row.ConditionValue1, row.ConditionValue2)
		gPlayTrackKeys[trackingType][condKey] = struct{}{}
	}

	for _, row := range cms.DominoDealPackArr {
		if !row.UseTrackingType {
			continue
		}

		trackingType := row.UnlockTrackingType
		if !cms.IsAccumulatingTrackingType(trackingType) {
			continue
		}

		if _, ok := gPlayTrackKeys[trackingType]; !ok {
			gPlayTrackKeys[trackingType] = make(map[string]struct{})
		}

		condKey := fmt.Sprintf("%d:%d", row.Cond1, row.Cond2)
		gPlayTrackKeys[trackingType][condKey] = struct{}{}

		zapper.Debug("PlayTrackKey added by DominoDealPack",
			"TrackingType", trackingType, "Key", condKey)
	}
}

func IsPlayTrackCompleted(s *session.FSession, trackingType cms.ETrackingType,
	count, cond1, cond2 int32) *serr.FError {

	if cms.IsAccumulatingTrackingType(trackingType) {
		playTrackValue := GetPlayTrackValue(s, trackingType, cond1, cond2)
		if playTrackValue < count {
			err := buildPlayTrackIncompleteError("small count", trackingType, count, cond1, cond2)
			return serr.New(serr.CodeNotFinished, err)
		}
		return nil // ok

	} else {
		value, isNonAccumulating := GetNonAccumulatingValue(s, trackingType, cond1, cond2,
			cms.QuestPackNoInvalid)
		if !isNonAccumulating {
			err := buildPlayTrackIncompleteError("unexpected non-acculmulating",
				trackingType, count, cond1, cond2)
			return serr.New(serr.CodeNotFinished, err)
		}

		if value < count {
			err := buildPlayTrackIncompleteError("non-accumulating small count",
				trackingType, count, cond1, cond2)
			return serr.New(serr.CodeNotFinished, err)
		}

		return nil // ok
	}
}

func IsPlayTrackQuestCompleted(s *session.FSession, questType cms.EQuestType, questCount int32,
	cond1 int32, cond2 int32) *serr.FError {
	err := fmt.Errorf("play track quest is incomplete (questType: %d, questCount: %d, cond1: %d, cond2: %d)",
		questType, questCount, cond1, cond2)

	if cms.IsAccumulatingQuestType(questType) {
		trackingType, ok := cms.MapQuestTypeToTrackingType(questType)
		if !ok {
			return serr.New(serr.CodeInvalidParam, err)
		}

		playTrackValue := GetPlayTrackValue(s, trackingType, cond1, cond2)
		if playTrackValue < questCount {
			return serr.New(serr.CodeQuestIncomplete, err)
		}
		return nil // ok
	} else {
		if !CanRewardQuestInProgress(s, questType, questCount, cond1, cond2, cms.QuestPackNoInvalid) {
			return serr.New(serr.CodeQuestIncomplete, err)
		}
		return nil // ok
	}
}

func GetPlayTrackKeys(trackingType cms.ETrackingType) []string {
	set, ok := gPlayTrackKeys[trackingType]
	if !ok || set == nil {
		return nil
	}

	keys := make([]string, 0, len(set))
	for k := range set {
		keys = append(keys, k)
	}

	return keys
}

func GetPlayTrackValue(s genv.ISession, trackingType cms.ETrackingType,
	cond1 int32, cond2 int32) int32 {

	playTracks := s.Store().Track.PlayTracks

	playTrackKey := GetPlayTrackKey(trackingType, cond1, cond2)
	playTrack, ok := playTracks[playTrackKey]
	if ok {
		return playTrack
	}

	return 0
}

func GetPlayTrackKey(trackingType cms.ETrackingType, cond1 int32, cond2 int32) string {
	return fmt.Sprintf("%d:%d:%d", trackingType, cond1, cond2)
}

func buildPlayTrackIncompleteError(reason string, trackingType cms.ETrackingType,
	count, cond1, cond2 int32) error {

	return fmt.Errorf("incomplete play track: %s: type: %s, count: %d, cond1: %d, cond2: %d",
		reason, trackingType.String(), count, cond1, cond2)
}
*/
