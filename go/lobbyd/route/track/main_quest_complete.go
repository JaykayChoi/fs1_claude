package track

// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalTrackBackend.cs#LocalTrackBackend — change both sides
// 메인 퀘스트 완료(auto-finish): IsAutoFinishOnComplete 퀘스트가 questcount 도달 시 보상 없이
// 다음 퀘스트로 전진한다 — /track/mainquest/reward 의 대체(보상 아이템 지급만 제거). reward 와
// 동일한 완료 판정(IsMainQuestCompleted)·다음 퀘스트 계산·메모리 전진(RewardMainQuest)을 재사용한다.
// 클라는 questcount 도달을 감지하면 이 API 를 호출한다(보상 팝업/클레임 UI 없음, 무음 전진).

import (
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/wtrack"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

func handleMainQuestComplete(c *gin.Context) {
	packet := &c2l.FTrackMainQuestComplete{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	// validate
	s := session.Default(c)

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	mainQuest := s.Store().Track.MainQuest

	// 전체 완료(마지막 퀘스트 수령) 후에는 완료시킬 퀘스트가 없다
	if mainQuest.Rewarded {
		rtutil.JsonSerr(c, serr.CodeAlreadyRewarded)
		return
	}

	// Row nil 방어 — status 의 RefreshMainQuest 가 항상 기본값을 채우지만,
	// Track 로드 직후 다른 경로로 들어온 경우를 대비해 같은 lazy 파생을 적용한다 (accept 미러).
	if mainQuest.Row == nil {
		mainQuest.Row = cms.MainQuestArr[0]
		mainQuest.State = genv.DeriveMainQuestState(mainQuest.Row)
	}

	// 가드: complete 는 auto-finish 퀘스트 전용. 일반 퀘스트는 reward 를 써야 한다.
	if !mainQuest.Row.IsAutoFinishOnComplete {
		rtutil.JsonSerr(c, serr.CodeQuestNotAutoFinish)
		return
	}

	// Stale quest-no 가드 (accept 와 동일): 클라가 앞서나간 경우 현재 활성 퀘스트와 다른 no 를 보낼
	// 수 있다 — 멱등 no-op(현재 스냅샷, DB write 없음). MainQuestNo == 0 이면 미지정 — 검사 건너뜀.
	if packet.MainQuestNo != 0 && packet.MainQuestNo != mainQuest.Row.No {
		c.JSON(http.StatusOK, &l2c.FTrackMainQuestComplete{
			NewMainQuestNo: mainQuest.Row.No,
			Rewarded:       mainQuest.Rewarded,
			State:          mainQuest.State,
		})
		return
	}

	// 완료 판정 (reward 와 동일: questcount/조건). auto-finish 이벤트 타입은
	// GetNonAccumulatingValue 가 아직 0 // TODO 라 값 구현 전까지 미완료로 거부된다.
	if err := wtrack.IsMainQuestCompleted(s); err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}

	// 다음 퀘스트 계산 — validateMainQuestReward 미러: No+1 행이 있으면 진행(state 는 부여 규칙
	// 파생), 없으면(마지막 퀘스트) 현재 행에 머물며 rewarded=true + 현재 state 유지.
	newMainQuestNo := cms.FMainQuestNo(int(mainQuest.Row.No) + 1)
	newCount := 0
	newRewarded := false
	var newState cms.EQuestState
	if nextRow := cms.MainQuest[newMainQuestNo]; nextRow == nil {
		newMainQuestNo = mainQuest.Row.No
		newCount = mainQuest.Count
		newRewarded = true
		newState = mainQuest.State
	} else {
		newState = genv.DeriveMainQuestState(nextRow)
	}

	// update db — main_quests 만. nil itemDiff = 보상 미지급; auto-finish 퀘스트는 보상이 없다
	// (cms test 가 강제). 단일 테이블 tx(main_quests rank 14) — lock-order 무관.
	if err := wdb.SaveMainQuestReward(s.UserId(), nil,
		newMainQuestNo, newCount, newState, newRewarded); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeTrackSaveFailed, err)
		return
	}

	// logging
	rtutil.Log(c, zapper.Int("MainQuestNo", int(mainQuest.Row.No)))

	// update memory — reward 와 동일 전진 헬퍼 재사용(지급분만 없음): rewarded=true 면 머무름,
	// false 면 다음 퀘스트로 Row 교체 + Count 리셋 + state 파생.
	wtrack.RewardMainQuest(s, newMainQuestNo, newRewarded)

	// resp — State 는 전진한 새 퀘스트의 연출 게이트 (클라가 status 재조회 없이 판단)
	c.JSON(http.StatusOK, &l2c.FTrackMainQuestComplete{
		NewMainQuestNo: newMainQuestNo,
		Rewarded:       newRewarded,
		State:          newState,
	})
}
