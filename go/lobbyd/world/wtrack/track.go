package wtrack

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

// 적립형 트래킹의 단일 진입점. 행동(아이템 획득 등) 발생 시 각 적립 대상에 diff 를 쌓는다.
// 호출 측 계약: s.Store().Track 이 nil 이면 이 함수를 부르지 말고 PendingTrackDiffs 에
// append 할 것 (다음 track/status 에서 resolve — GO_RULE.md GetItem 훅 규칙 참조).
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

func ApplyTrackDiff(s *session.FSession, diff *genv.FTrackDiff) {
	// FS1: festival/quest/pass/quest group/hunt/achievement apply 미복원
	applyPlayTrackDiff(s, diff)
	applyMainQuestDiff(s, diff)
}

// GetItem 적립 훅. 아이템 획득 write API 가 자기 저장/메모리 반영 뒤 명시적으로 호출한다 —
// default~ 지급(유저 생성 시 defaultItem/defaultFacility)만 제외. 누락 방지 규칙과
// 유지 목록은 GO_RULE.md "GetItem accumulation hook" 절 참조.
//   - Track 로드됨: diff 적립 → main_quests 저장(별도 tx; play track 은 지연 flush) → 메모리 반영
//   - Track 미로드: PendingTrackDiffs 에 보관만 (DB 무접근; 다음 track/status 에서 resolve)
//
// 반환 에러는 적립 저장 실패 — 호출측 본 트랜잭션은 이미 커밋된 뒤이므로
// 요청을 실패시키지 말고 로그만 남기는 것을 권장한다.
func AccumulateGetItems(s *session.FSession, items []*genv.FItem) error {
	if s.Store().Track == nil {
		for _, item := range items {
			if item.Row == nil || item.Amount <= 0 {
				continue
			}
			s.Store().PendingTrackDiffs = append(s.Store().PendingTrackDiffs, genv.FPendingTrackDiff{
				TrackingType: cms.TrackingTypeGetItem,
				Cond1:        int(item.Row.No),
				Cond2:        0,
				Added:        item.Amount,
			})
		}
		return nil
	}

	trackDiff := genv.NewTrackDiff()
	for _, item := range items {
		if item.Row == nil || item.Amount <= 0 {
			continue
		}
		AccumulateToDiff(s, cms.TrackingTypeGetItem, item.Amount, int(item.Row.No), 0, trackDiff)
	}

	// 적립된 것이 없으면 DB 왕복 생략
	if trackDiff.MainQuest.Row == nil && len(trackDiff.PlayTracks) == 0 {
		return nil
	}

	if err := wdb.SaveTrackDiff(s.UserId(), trackDiff); err != nil {
		return err
	}
	ApplyTrackDiff(s, trackDiff)
	return nil
}

// FS1: 이하 미복원 japchae 코드 (quest group/acc reward/day mission 등).
// 복원 시 reference/old_japchae/go/lobbyd/world/wtrack/track.go 참조.
