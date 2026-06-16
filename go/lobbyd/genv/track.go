package genv

import (
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/proto/co"
)

type FTrack struct {
	PlayTracks         map[string]int32
	PlayTrackDirtyFlag bool
	MainQuest          *FMainQuest
}

type FMainQuest struct {
	Row   *cms.FMainQuestRow
	Count int
	// 완료되면 바로 다음 메인 퀘스트가 Row에 할당되기 때문에 마지막 메인 퀘스트가 완료된 경우에만 true 가 된다
	Rewarded bool
	// ready = 시작 대화(PrevStartDialogueNo) 미시청, in_progress = 수락(accept) 완료.
	// complete/rewarded enum 값은 메인 퀘스트에서 미사용 (Rewarded bool 이 전체 완료를 담당).
	// state 는 연출 게이트일 뿐 — 적립과 보상 모두 ready 에서도 동작한다.
	// DB 행이 없는(lazy) 유저는 DeriveMainQuestState 로 메모리에서만 파생한다.
	State cms.EQuestState
}

// 퀘스트 부여 시점의 state 규칙: 시작 대화가 없으면(PrevStartDialogueNo==0) 볼 연출이
// 없으므로 바로 in_progress, 있으면 accept 전까지 ready.
func DeriveMainQuestState(row *cms.FMainQuestRow) cms.EQuestState {
	if row.PrevStartDialogueNo == 0 {
		return cms.QuestStateInProgress
	}
	return cms.QuestStateReady
}

type FTrackDiff struct {
	PlayTracks map[string]int32
	MainQuest  *FMainQuest
}

func NewTrack() *FTrack {
	return &FTrack{
		PlayTracks:         make(map[string]int32),
		PlayTrackDirtyFlag: false,
		MainQuest:          &FMainQuest{},
	}
}

// FS1: japchae 는 NewTrackDiff(s, questDomain) 로 job/dungeon quest domain 을 받았으나
// fs1 에는 quest domain 개념이 없어 무인자
func NewTrackDiff() *FTrackDiff {
	return &FTrackDiff{
		PlayTracks: make(map[string]int32),
		MainQuest:  &FMainQuest{},
	}
}

// HasChange reports whether anything actually accumulated into this diff — a
// main_quest progress write OR at least one play-track delta. The acquisition routes
// use it to decide whether to (a) persist via saveTrackDiffBatch / apply to memory and
// (b) attach TrackDiff to the response (only "when changed"); a no-change diff is left
// off the wire so the client skips it.
func (this *FTrackDiff) HasChange() bool {
	if this == nil {
		return false
	}
	if this.MainQuest != nil && this.MainQuest.Row != nil {
		return true
	}
	return len(this.PlayTracks) > 0
}

// play track 은 지연 저장: 액션마다 dirty flag 만 세우고
// 세션 주기 flush / 로그아웃(flushDirtyStore)에서 저장한다
func (this *FTrack) FlushDirty(userId cms.FUserId) {
	if this.PlayTrackDirtyFlag {
		this.PlayTrackDirtyFlag = false
		if err := GWdbUpdatePlayTrack(userId, this.PlayTracks); err != nil {
			this.PlayTrackDirtyFlag = true
			zapper.Error("Failed to update play track", "Error", err.Error(), "UserId", userId)
		}
	}
}

func IsConditionMet(trackingType cms.ETrackingType, cmsCond1, cmsCond2 int32, cond1, cond2 int) bool {
	// cond1 이 일치해야되는 형태 (GetItem: cond1 = ItemNo 정확 일치)
	switch trackingType {
	case cms.TrackingTypeGetItem:
		return cmsCond1 == int32(cond1)
	}

	// min max 형태 — Production/HasItem 은 current-state 타입이라 적립 경로로 오지 않지만
	// japchae 의 범용 구조를 유지한다 (향후 적립형 타입 추가 시 그대로 사용)
	if cmsCond1 != 0 {
		if cond1 < int(cmsCond1) {
			return false
		}
		if cmsCond2 != 0 {
			if cond1 > int(cmsCond2) {
				return false
			}
		}
	} else if cmsCond2 != 0 {
		if cond1 > int(cmsCond2) {
			return false
		}
	}
	return true
}

func ToProtoPlayTracks(playTracks map[string]int32) []co.FPlayTrack {
	ret := make([]co.FPlayTrack, 0, len(playTracks))
	for k, v := range playTracks {
		ret = append(ret, co.FPlayTrack{
			Key:   k,
			Value: v,
		})
	}
	return ret
}

func ToProtoMainQuest(mainQuest *FMainQuest) co.FMainQuest {
	ret := co.FMainQuest{}
	if mainQuest != nil && mainQuest.Row != nil {
		ret.No = mainQuest.Row.No
		ret.Count = int32(mainQuest.Count)
		ret.Rewarded = mainQuest.Rewarded
		ret.State = mainQuest.State
	}
	return ret
}

// ToProtoTrackDiff maps an accumulated FTrackDiff onto the wire co.FTrackDiff that
// rides each acquisition response. A nil diff yields a zero-value proto (PlayTracks
// empty, MainQuest.No == 0) — the "no change" marker the client reads to skip applying.
// The caller decides whether to attach it (only when something actually accumulated).
func ToProtoTrackDiff(trackDiff *FTrackDiff) co.FTrackDiff {
	if trackDiff == nil {
		return co.FTrackDiff{}
	}
	return co.FTrackDiff{
		PlayTracks: ToProtoPlayTracks(trackDiff.PlayTracks),
		MainQuest:  ToProtoMainQuest(trackDiff.MainQuest),
	}
}
