package track

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fs1/cms"
	"fs1/common/timeop"
	"fs1/common/zapper"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/social/ranking"
	"fs1/lobbyd/social/server"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world"
	"fs1/lobbyd/world/wtrack"
	"fs1/proto/c2l"
	"fs1/proto/co"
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

	// load
	if s.Store().Track == nil {
		myTrack, err := getOrCreateTrack(s)
		if err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}
		if err = postDgEventLoad(s.UserId(), s.Store().User, myTrack); err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}

		s.Store().Track = myTrack
	}

	// update server age (server age 위치를 hero에서 track으로 이동해야 할지 고민)
	heroStore := s.Store().User
	if heroStore != nil {
		heroStore.RegServer.ServerAge = int32(server.GetAge(heroStore.RegServer.ServerId, now))
	} else {
		zapper.Error("heroStore is nil", "UserId", s.NumUserId(), "AccountId", s.NumAccountId())
	}

	// 갱신
	if err := wtrack.RefreshFestival(s, s.Store().Track); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	if err := wtrack.RefreshEvent(s.UserId(), s.Store()); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	if err := wtrack.RefreshPass(s.UserId(), s.Store()); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	if err := wtrack.RefreshQuest(s.UserId(), s.Store()); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	if err := wtrack.RefreshGuideQuest(s.UserId(), s.Store()); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
	}

	if err := wtrack.RefreshHuntWantedQuest(s.UserId(), s.Store()); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	if err := wtrack.RefreshAchievements(s.UserId(), s.Store()); err != nil {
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

	// resolve pending track diffs
	if len(s.Store().PendingTrackDiffs) > 0 {
		trackDiff := genv.NewTrackDiff(s, cms.QuestDomainGlobal)
		for _, pendingDiff := range s.Store().PendingTrackDiffs {
			wtrack.AccumulateToDiff(s, pendingDiff.TrackingType, pendingDiff.Cond1, pendingDiff.Cond2,
				pendingDiff.Added, trackDiff)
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
		Festivals:        genv.ToProtoFestivals(trackStore.FestivalScheduleMap),
		Events:           genv.ToProtoEvents(trackStore.EventMap),
		Passes:           genv.ToProtoPasses(trackStore.PassMap),
		QuestGroups:      genv.ToProtoQuestGroups(trackStore.QuestGroupMap),
		PlayTracks:       genv.ToProtoPlayTracks(trackStore.PlayTracks),
		DayMissions:      genv.ToProtoDayMissions(trackStore.DayMissionMap),
		GuideQuest:       genv.ToProtoGuideQuest(trackStore.GuideQuest),
		HuntWantedQuests: genv.ToProtoHuntWantedQuests(trackStore.HuntWantedQuests),
		Achievements:     genv.ToProtoAchievements(trackStore.AchievementMap),
		DailyResetTimer:  dailyResetTimer + 1,
		RegServer:        heroStore.RegServer,
	}

	rtutil.Log(c,
		zapper.Int("ServerAge", int(s.Store().User.RegServer.ServerAge)),
	)

	c.JSON(http.StatusOK, out)
}

func getOrCreateTrack(s *session.FSession) (*genv.FTrack, error) {
	return wtrack.GetTrack(s.UserId(), s)
}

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
