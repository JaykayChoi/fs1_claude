package dg_ant

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fs1/cms"
	"fs1/common/num"
	"fs1/common/zapper"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/social/guild"
	"fs1/lobbyd/social/ranking"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world"
	"fs1/lobbyd/world/wdg"
	"fs1/lobbyd/world/witem"
	"fs1/lobbyd/world/wticket"
	"fs1/lobbyd/world/wtrack"
	"fs1/proto/c2l"
	"fs1/proto/co"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"
	"time"

	"github.com/gin-gonic/gin"
)

func handleStartReyjaPlay(c *gin.Context) {
	packet := &c2l.FDgStartReyjaPlay{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s, ant := validateAntProgress(c, cms.ReyjaAntPackNo)
	if s == nil {
		return
	}

	// 실제 플레이 시작 시간으로 교체
	ant.StartTime = time.Now()
	clientStartTime := time.Unix(int64(packet.StartedUs), 0)
	// 더 오래된 시간만 받아들인다.
	if clientStartTime.Before(ant.StartTime) {
		ant.StartTime = clientStartTime
	}

	out := &l2c.FDgStartReyjaPlay{
		StartedUs: cms.FI64Id(ant.StartTime.Unix()),
	}

	c.JSON(http.StatusOK, out)
}

func handleEndReyjaPlay(c *gin.Context) {
	packet := &c2l.FDgEndReyjaPlay{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s, ant := validateAntProgress(c, cms.ReyjaAntPackNo)
	if s == nil {
		return
	}
	myHero := s.Store().User

	ticket, err := getAntItemTicket(s, ant)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	itemDiff := genv.NewItemDiff()
	dbAntScore := &wdb.FDgAntScore{
		FDgAntBasicInfo: wdb.FDgAntBasicInfo{
			UserId:       s.UserId(),
			AntPackNo:    ant.AntPackNo,
			FinishedTime: time.Now(),
		},
		TrackDiff: genv.NewTrackDiff(s, cms.QuestDomainGlobal),
	}

	dbConsume, code := wticket.PrepareConsumeItem(ticket, c, s, &s.Store().User.ContentStat, itemDiff)
	if code != serr.CodeNoError {
		rtutil.JsonSerr(c, code)
		return
	}

	resetCounter := world.ResetCounter(cms.ResetContentDgWeekly)
	if int(ant.DgScore.ResetCounter) != resetCounter {
		ant.DgScore.HighestScore = 0
	}

	score := float64(0)
	highestLv, rewardItem := wdg.GetReyjaReward(myHero, ant.StartTime, packet.RewardCount)
	if rewardItem != nil {
		score = float64(rewardItem.Amount)
		if int(ant.DgScore.ResetCounter) != resetCounter || score > ant.DgScore.HighestScore {
			dbAntScore.NeedToUpdate = true
			dbAntScore.DgScore = co.FDgScore{
				HighestScore: float64(rewardItem.Amount),
				HighestLv:    highestLv,
				ResetCounter: int32(resetCounter),
			}
		}

		if err := saveRayjaRanking(s, resetCounter, score); err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}

		witem.IncItemGroupToDiff(s, rewardItem, itemDiff)
		if err := witem.ValidateDiff(c, s, itemDiff); err != nil {
			rtutil.JsonSerrFull(c, err)
			return
		}
	}

	wtrack.AccumulateToDiff(s, cms.TrackingTypeDgAntClear, 1, int(ant.AntPackNo), 0, dbAntScore.TrackDiff)

	// 디비 적용
	if err := wdb.EndDgAntScorePlay(dbAntScore, itemDiff, dbConsume); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	// ant 업데이트
	if dbAntScore.NeedToUpdate {
		ant.FinishedTime = dbAntScore.FinishedTime
		ant.DgScore = dbAntScore.DgScore
	}
	// 인벤토리 업데이트
	witem.ApplyToInventory(s, itemDiff)
	// 티켓 업데이트
	wticket.ApplyConsumeItem(ticket, dbConsume)
	// 퀘스트
	wtrack.ApplyTrackDiff(s, dbAntScore.TrackDiff)

	rtutil.Log(c, zapper.Int("PackNo", int(ant.AntPackNo)),
		zapper.String("Score", num.FormatLargeFloat64(score)),
		zapper.Bool("HighScoreUpdated", dbAntScore.NeedToUpdate),
		zapper.Int("ResetCounter", resetCounter),
	)

	// 응답 패킷 전송
	out := &l2c.FDgEndReyjaPlay{
		Score:      ant.DgScore,
		ItemTicket: genv.ToProtoContentTicket(ticket),
		ItemDiff:   witem.ItemDiffToProtoItems(s, itemDiff),
		TrackDiff:  genv.ToProtoTrackDiff(dbAntScore.TrackDiff),
	}
	c.JSON(http.StatusOK, out)
}

func saveRayjaRanking(s *session.FSession, resetCounter int, score float64) error {
	if !gconf.IsToggleContentOn(cms.ToggleContentGuildReyja) {
		return nil
	}

	if score == 0 {
		return nil
	}

	guildId := guild.GetGuildIdByUser(s.UserId())
	s.Store().User.UserGuild.GuildId = guildId

	if guildId.IsInvalid() {
		return nil
	}

	wdb.InsertIgnoreDgAntRankingReward(s.UserId(), cms.ReyjaAntPackNo)

	return ranking.IncGuildReyja(s, resetCounter, score)
}
*/
