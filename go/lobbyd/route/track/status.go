package track

// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalTrackBackend.cs#LocalTrackBackend — change both sides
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
			rtutil.JsonSerrWithError(c, serr.CodeTrackLoadFailed, err)
			return
		}
		s.Store().Track = myTrack
	}

	// update server age (server age 위치를 user에서 track으로 이동해야 할지 고민)
	// A nil User store cannot proceed: the response below reads userStore.RegServer
	// unconditionally, so continuing past this log would panic three uses later. Not
	// reachable in a normal sweep (the login sweep loads User before track/status and
	// RevalidateStoreComplete would reject), so a nil here is genuinely broken state.
	userStore := s.Store().User
	if userStore == nil {
		zapper.Error("userStore is nil", "UserId", s.NumUserId(), "AccountId", s.NumAccountId())
		rtutil.JsonSerr(c, serr.CodeInvalidState)
		return
	}
	userStore.RegServer.ServerAge = int32(server.GetAge(userStore.RegServer.ServerId, now))

	// 갱신 — FS1: festival/event/pass/quest/hunt/achievement Refresh 미복원
	if err := wtrack.RefreshMainQuest(s.UserId(), s.Store()); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeTrackLoadFailed, err)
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

	// track/status is the LAST status in the client's login sweep
	// (item → facility → fleet → mail → crew → track). Latch store completeness here:
	// RevalidateStoreComplete verifies every domain store is loaded and sets IsComplete,
	// after which every mutation API passes ValidateStoreComplete (and trusts the derived
	// assigned_crew_no that crew/status filled, instead of force-loading crew mid-request).
	// If the sweep was incomplete/out-of-order, this rejects and IsComplete stays false.
	if !rtutil.RevalidateStoreComplete(c, s.Store()) {
		return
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

