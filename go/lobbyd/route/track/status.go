package track

// FS1: japchae status.go 의 MainQuest + play track 경로만 복원.
// 읽기 API — main_quests 행이 없어도 INSERT 하지 않는다 (lazy, R1):
// 메모리 기본값(quest 1)으로 응답하고, 첫 진행/보상 upsert 가 최초 DB 기록이 된다.

import (
	"fs1/common/timeop"
	"fs1/common/zapper"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/social/server"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/wtrack"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"
	"time"

	"github.com/gin-gonic/gin"
)

func handleStatus(c *gin.Context) {
	packet := &c2l.FTrackStatus{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	now := time.Now()

	s := session.Default(c)

	// load (lazy)
	if s.Store().Track == nil {
		myTrack, err := getOrCreateTrack(s)
		if err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}
		// FS1: postDgEventLoad(이벤트 던전 랭크) 미복원

		s.Store().Track = myTrack
	}

	// update server age (server age 위치를 user에서 track으로 이동해야 할지 고민)
	userStore := s.Store().User
	if userStore != nil {
		userStore.RegServer.ServerAge = int32(server.GetAge(userStore.RegServer.ServerId, now))
	} else {
		zapper.Error("userStore is nil", "UserId", s.NumUserId(), "AccountId", s.NumAccountId())
	}

	// 갱신 — FS1: festival/event/pass/quest/hunt/achievement Refresh 미복원
	if err := wtrack.RefreshMainQuest(s.UserId(), s.Store()); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	// 데일리 리셋 시간
	todayResetTime := timeop.TimeAtHour(now, gconf.ResetCycleHour)
	dailyResetTimer := int32(0)
	if now.Before(todayResetTime) {
		dailyResetTimer = int32(todayResetTime.Sub(now).Seconds())
	} else {
		dailyResetTimer = int32(todayResetTime.Add(24 * time.Hour).Sub(now).Seconds())
	}

	// resolve pending track diffs — Track 미로드 상태에서 적립된 분량을 여기서 반영한다.
	// NOTE: japchae 의 resolver 는 인자 순서가 어긋나(addCnt←Cond1, cond1←Cond2, cond2←Added)
	// 항상 잘못된 값을 적립하는 버그가 있었다 — fs1 은 올바른 순서로 전달한다 (R4)
	if len(s.Store().PendingTrackDiffs) > 0 {
		trackDiff := genv.NewTrackDiff()
		for _, pendingDiff := range s.Store().PendingTrackDiffs {
			wtrack.AccumulateToDiff(s, pendingDiff.TrackingType, pendingDiff.Added,
				pendingDiff.Cond1, pendingDiff.Cond2, trackDiff)
		}
		s.Store().PendingTrackDiffs = []genv.FPendingTrackDiff{}
		if err := wdb.SaveTrackDiff(s.UserId(), trackDiff); err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}
		wtrack.ApplyTrackDiff(s, trackDiff)
	}

	// resp
	trackStore := s.Store().Track
	out := &l2c.FTrackStatus{
		PlayTracks:      genv.ToProtoPlayTracks(trackStore.PlayTracks),
		MainQuest:       genv.ToProtoMainQuest(trackStore.MainQuest),
		DailyResetTimer: dailyResetTimer + 1,
		RegServer:       userStore.RegServer,
	}

	rtutil.Log(c,
		zapper.Int("ServerAge", int(userStore.RegServer.ServerAge)),
	)

	c.JSON(http.StatusOK, out)
}

func getOrCreateTrack(s *session.FSession) (*genv.FTrack, error) {
	return wtrack.GetTrack(s.UserId(), s)
}

// FS1: 이하 미복원 japchae 코드 (이벤트 던전 랭크 로드).
// 복원 시 reference/old_japchae/go/lobbyd/route/track/status.go 참조.

/*
func postDgEventLoad(userId cms.FUserId, myHero *genv.FUser, myTrack *genv.FTrack) error {
	for _, evt := range myTrack.EventMap {
		for _, dgEvt := range evt.Dungeon {
			tryResetAndGetRank(userId, myHero, dgEvt)
		}
	}
	return nil
}

func tryResetAndGetRank(userId cms.FUserId, myHero *genv.FUser, dgEvt *genv.FDgEventEx) error {
	resetCounter := world.ResetCounter(dgEvt.EvtTemplPackRow.ResetContent)
	if int(dgEvt.Score.ResetCounter) == resetCounter {
		return tryGetRank(userId, myHero, dgEvt)
	}

	// Reset score table
	dgScore := co.FDgScore{
		ResetCounter: int32(resetCounter),
	}
	if err := wdb.UpdateDgEventScore(&wdb.FDbDgEventScore{
		UserId:         userId,
		EvtTemplPackNo: dgEvt.EvtTemplPackRow.No,
		EvtCatNo:       dgEvt.EvtCategoryRow.No,
		Score:          dgScore,
	}); err != nil {
		return err
	}

	return nil
}

func tryGetRank(userId cms.FUserId, myHero *genv.FUser, dgEvt *genv.FDgEventEx) error {
	if dgEvt.EvtTemplPackRow.DgRankingPackNoRow == nil {
		return nil
	}
	if dgEvt.Score.HighestScore == 0 {
		return nil
	}

	rank, err := ranking.GetMyEventRank(userId, myHero.RegServer.ServerId,
		dgEvt.EvtTemplPackRow.DgRankingPackNoRow, int(dgEvt.Score.ResetCounter))

	if err != nil {
		return err
	}

	dgEvt.Score.Rank = int32(rank)
	return nil
}
*/
