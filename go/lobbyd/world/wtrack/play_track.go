package wtrack

// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/World/LocalTrackWorld.cs#LocalTrackWorld — change both sides
// FS1: japchae play_track.go 포팅 (트리밍).
// play track = 퀘스트 도달 전 행동을 사전 적립해 두는 누적 카운터.
// 키 집합은 서버 Init 시 CMS 에서 한 번 만들어지며(buildPlayTrackKeys),
// UsePlayTrack && 적립형 타입인 모든 MainQuest 행이 대상이다 — 미래 퀘스트 포함(사전 적립이 목적).
// 키 포맷: diff/store 키 = "trackingType:cond1:cond2", 키 집합 내부 condKey = "cond1:cond2".

import (
	"fmt"
	"fs1/cms"
	"fs1/lobbyd/genv"
	"fs1/serr"
	"maps"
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

	// DB 저장은 즉시 하지 않고 dirty flag 만 세운다 — 세션 주기 flush/로그아웃에서
	// FTrack.FlushDirty 가 일괄 저장 (localbackend 빌드는 같은 tx 에서 저장하는 별도 구현)
	track := s.Store().Track
	track.PlayTrackDirtyFlag = true
	maps.Copy(track.PlayTracks, diff.PlayTracks)
}

func buildPlayTrackKeys() {
	gPlayTrackKeys = make(map[cms.ETrackingType]map[string]struct{})

	// FS1: japchae 는 GuideQuest/Quest/AchvQuest/DominoDealPack 4개 테이블을 스캔했으나
	// fs1 에는 MainQuest 만 존재한다. 향후 테이블(achievement 등) 추가 시 여기에 루프 추가.
	for _, row := range cms.MainQuest {
		if !row.UsePlayTrack {
			continue
		}

		if !cms.IsAccumulatingTrackingType(row.TrackingType) {
			continue
		}

		if _, ok := gPlayTrackKeys[row.TrackingType]; !ok {
			gPlayTrackKeys[row.TrackingType] = make(map[string]struct{})
		}

		condKey := fmt.Sprintf("%d:%d", row.ConditionValue1, row.ConditionValue2)
		gPlayTrackKeys[row.TrackingType][condKey] = struct{}{}
	}
}

// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/World/LocalTrackWorld.cs#IsPlayTrackQuestCompleted — change both sides
// UsePlayTrack 퀘스트의 완료 판정.
// FS1: 적립형 분기만 구현 — current-state(Production/HasItem) + UsePlayTrack 조합은
// 미설계 상태라 항상 미완료를 반환한다 (japchae 의 GetNonAccumulatingValue 분기 미복원).
func IsPlayTrackQuestCompleted(s genv.ISession, trackingType cms.ETrackingType, questCount int32,
	cond1 int32, cond2 int32) *serr.FError {

	err := fmt.Errorf("play track quest is incomplete (trackingType: %d, questCount: %d, cond1: %d, cond2: %d)",
		trackingType, questCount, cond1, cond2)

	if cms.IsAccumulatingTrackingType(trackingType) {
		playTrackValue := GetPlayTrackValue(s, trackingType, cond1, cond2)
		if playTrackValue < questCount {
			return serr.New(serr.CodeQuestIncomplete, err)
		}
		return nil // ok
	}

	// TODO: current-state 타입의 play track 판정 미구현 — 설계 후 복원
	return serr.New(serr.CodeQuestIncomplete, err)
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

// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/World/LocalTrackWorld.cs#GetPlayTrackValue — change both sides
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

// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/World/LocalTrackWorld.cs#GetPlayTrackKey — change both sides
func GetPlayTrackKey(trackingType cms.ETrackingType, cond1 int32, cond2 int32) string {
	return fmt.Sprintf("%d:%d:%d", trackingType, cond1, cond2)
}
