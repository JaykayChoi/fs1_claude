package track

// 메인 퀘스트 수락: ready(시작 대화 미시청) → in_progress 전이.
// 클라이언트는 PrevStartDialogueNo 연출을 모두 본 뒤(또는 ready && PrevStartDialogueNo==0
// 가드에서 즉시) 이 API 를 호출한다. 멱등 — 이미 in_progress 면 DB 를 건드리지 않고
// 현재 스냅샷으로 성공 응답한다. ready 인 행 없는(lazy) 유저의 최초 main_quests
// INSERT 가 될 수 있다 (upsert).

import (
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

func handleMainQuestAccept(c *gin.Context) {
	packet := &c2l.FTrackMainQuestAccept{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	// validate
	s := session.Default(c)

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	// 클라이언트는 track/status 를 먼저 호출해야 한다
	if s.Store().Track == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidState)
		return
	}

	mainQuest := s.Store().Track.MainQuest

	// 전체 완료(마지막 퀘스트 보상 수령) 후에는 수락할 퀘스트가 없다
	if mainQuest.Rewarded {
		rtutil.JsonSerr(c, serr.CodeAlreadyRewarded)
		return
	}

	// Row nil 방어 — status 의 RefreshMainQuest 가 항상 기본값을 채우지만,
	// Track 로드 직후 다른 경로로 들어온 경우를 대비해 같은 lazy 파생을 적용한다
	if mainQuest.Row == nil {
		mainQuest.Row = cms.MainQuestArr[0]
		mainQuest.State = genv.DeriveMainQuestState(mainQuest.Row)
	}

	// Stale quest-no 가드: 클라가 앞서나간 경우 현재 활성 퀘스트와 다른 no 를 보낼 수 있다.
	// 현재 활성 퀘스트와 다르면 멱등 no-op (현재 스냅샷, DB write 없음).
	// MainQuestNo == 0 이면 미지정 — 검사를 건너뛴다.
	if packet.MainQuestNo != 0 && packet.MainQuestNo != mainQuest.Row.No {
		c.JSON(http.StatusOK, &l2c.FTrackMainQuestAccept{
			MainQuest: genv.ToProtoMainQuest(mainQuest),
		})
		return
	}

	// 멱등: 이미 in_progress — no-op 성공 (가드 로직의 중복 호출 안전)
	if mainQuest.State != cms.QuestStateReady {
		c.JSON(http.StatusOK, &l2c.FTrackMainQuestAccept{
			MainQuest: genv.ToProtoMainQuest(mainQuest),
		})
		return
	}

	// update db — upsert (행 없는 유저의 최초 기록 가능; 적립된 count 도 함께 보존)
	if err := wdb.SaveMainQuestState(s.UserId(), mainQuest.Row.No, mainQuest.Count,
		cms.QuestStateInProgress); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeTrackSaveFailed, err)
		return
	}

	// logging
	rtutil.Log(c, zapper.Int("MainQuestNo", int(mainQuest.Row.No)))

	// update memory
	mainQuest.State = cms.QuestStateInProgress

	// resp
	c.JSON(http.StatusOK, &l2c.FTrackMainQuestAccept{
		MainQuest: genv.ToProtoMainQuest(mainQuest),
	})
}
