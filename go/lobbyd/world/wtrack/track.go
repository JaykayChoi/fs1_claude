package wtrack

// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/World/LocalTrackWorld.cs#LocalTrackWorld — change both sides
// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/TrackAccumulator.cs#TrackAccumulator — change both sides

import (
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
)

// 서버 기동 시 1회 호출 (lobbyd.go) — play track 키 집합을 CMS 에서 빌드한다.
// 누락 시 모든 play track 적립이 조용히 no-op 이 된다.
func Init() {
	// cms.MainQuestArr[0] is dereferenced at request time in several main-quest
	// paths; an empty main_quest sheet would 500 every user. cms.Init runs before
	// wtrack.Init in lobbyd.go, so fail boot loudly here instead.
	if len(cms.MainQuestArr) == 0 {
		zapper.Fatal("main_quest sheet is empty — at least one main quest is required")
	}

	buildPlayTrackKeys()

	zapper.Info("Initialized track")
}

func GetTrack(userId cms.FUserId, s *session.FSession) (*genv.FTrack, error) {
	myTrack := genv.NewTrack()

	// FS1: festival/event/pass/quest/day mission/hunt/achievement 로드 미복원. 복원 시 주석 해제.

	if err := wdb.GetPlayTracks(userId, myTrack); err != nil {
		return nil, err
	}

	if err := wdb.GetMainQuest(userId, myTrack); err != nil {
		return nil, err
	}

	return myTrack, nil
}

// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/World/LocalTrackWorld.cs#AccumulateToDiff — change both sides
// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/TrackAccumulator.cs#TrackAccumulator — change both sides
// 적립형 트래킹의 단일 진입점. 행동(아이템 획득 등) 발생 시 각 적립 대상에 diff 를 쌓는다.
// 호출 측 계약: 적립을 호출하는 모든 mutation 은 ValidateStoreComplete 게이트라
// (IsComplete = track/status 가 Track 을 로드한 뒤 latch) Track 이 항상 로드돼 있다.
func AccumulateToDiff(s genv.ISession, trackingType cms.ETrackingType, addCnt int,
	cond1Target, cond2Target int, trackDiff *genv.FTrackDiff) {

	if !cms.IsAccumulatingTrackingType(trackingType) {
		// 구현 실수 — abort. 계속 진행하면 현재 퀘스트가 우연히 같은 current-state
		// 타입일 때 TrackingType 일치 체크를 통과해 카운트가 잘못 적립된다
		// (current-state 타입의 진행도는 보상 시점에 현재 상태로 판정하는 것이지
		// 적립이 아니다).
		zapper.Error("Attempted to accumulate a non-accumulating trackingType",
			"TrackingType", trackingType.String())
		return
	}

	// FS1: job quest/festival/pass/quest group/hunt/achievement 적립 미복원

	accumulateToPlayTrackDiff(s, trackingType, addCnt, cond1Target, cond2Target, trackDiff)

	accumulateToMainQuestDiff(s, trackingType, addCnt, cond1Target, cond2Target, trackDiff)
}

// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/World/LocalTrackWorld.cs#ApplyTrackDiff — change both sides
func ApplyTrackDiff(s *session.FSession, diff *genv.FTrackDiff) {
	// FS1: festival/quest/pass/quest group/hunt/achievement apply 미복원
	applyPlayTrackDiff(s, diff)
	applyMainQuestDiff(s, diff)
}

// GetItem 적립은 더 이상 별도 함수(AccumulateGetItems)가 아니다 — 단일 트랜잭션 규칙(GO_RULE.md)에
// 따라 각 획득 write API 가 직접 trackDiff 를 만들어(genv.NewTrackDiff + AccumulateToDiff 루프)
// 자신의 wdb.Save* 동일 tx 에 동봉(saveTrackDiffBatch)하고, tx 성공 후 ApplyTrackDiff 로 메모리에
// 반영한 뒤 응답에 TrackDiff 를 싣는다. 예전의 "본 tx 커밋 후 별도 tx 로 적립" 방식은 제거됐다.
//
// 호출부(획득 mutation)는 전부 ValidateStoreComplete 게이트라 Track 이 항상 로드돼 있다.
// play track 은 여전히 tx 에 쓰지 않고 지연 flush(FTrack.FlushDirty) 된다 — main_quests 만 tx 동봉.

// FS1: 이하 미복원 japchae 코드 (quest group/acc reward/day mission 등).
// 복원 시 reference/old_japchae/go/lobbyd/world/wtrack/track.go 참조.
