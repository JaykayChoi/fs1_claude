package dg_ant

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fs1/cms"
	"fs1/common/num"
	"fs1/common/zapper"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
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

func handleEndFreyja(c *gin.Context) {
	packet := &c2l.FDgEndFreyja{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	if !cms.IsQueenDgAnt(packet.ActPackNo) {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	s, ant := validateAntProgress(c, packet.ActPackNo)
	if s == nil {
		return
	}

	TryResetWeeklyAndGetRank(s.UserId(), s.Store().Hero, s.Store().Dungeon)

	if packet.Damage == 0 {
		rtutil.JsonSerr(c, serr.CodeDgZeroDamageError)
		return
	}

	if s.Store().Dungeon.IsRankingRaidTimeout() {
		rtutil.JsonSerr(c, serr.CodeContentTimeout)
		return
	}

	needItemTicket := ant.AntPackRow.ContentTicketNoRow != nil
	var ticket *genv.FItemTicket

	if needItemTicket {
		var err error
		ticket, err = getAntItemTicket(s, ant)
		if err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
			return
		}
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

	var dbConsume *wdb.FConsumeItemTicket
	if needItemTicket {
		var code serr.ECodeType
		dbConsume, code = wticket.PrepareConsumeItem(ticket, c, s, &s.Store().Hero.ContentStat, itemDiff)
		if code != serr.CodeNoError {
			rtutil.JsonSerr(c, code)
			return
		}
	}

	rewardItems := wdg.GetDgRaidReward(ant.AntPackRow.DgRaidPackNoRow, packet.BossLv, itemDiff.Rng)
	resetCounter := world.ResetCounter(cms.ResetContentDgWeekly)
	if int(ant.DgScore.ResetCounter) != resetCounter || packet.Damage > ant.DgScore.HighestScore {
		dbAntScore.NeedToUpdate = true

		dbAntScore.DgScore = co.FDgScore{
			HighestScore: packet.Damage,
			HighestLv:    packet.BossLv,
			ResetCounter: int32(resetCounter),
		}

		if err := ranking.SaveAnt(s, dbAntScore); err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}
	}

	if needItemTicket || len(rewardItems) > 0 {
		for _, rewardItem := range rewardItems {
			witem.IncItemGroupToDiff(s, rewardItem, itemDiff)
		}
		if err := witem.ValidateDiff(c, s, itemDiff); err != nil {
			rtutil.JsonSerrFull(c, err)
			return
		}
	}

	if dbAntScore.NeedToUpdate {
		wdb.InsertIgnoreDgAntRankingReward(s.UserId(), ant.AntPackNo)
		rank, err := ranking.GetMyAntRank(s.UserId(), s.Store().Hero.RegServer.ServerId,
			ant.AntPackNo, resetCounter)
		if err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}
		dbAntScore.DgScore.Rank = int32(rank)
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
		ant.RefreshChallengeRewards()
	}
	// 인벤토리 업데이트
	witem.ApplyToInventory(s, itemDiff)
	// 티켓 업데이트
	wticket.ApplyConsumeItem(ticket, dbConsume)
	// 퀘스트
	wtrack.ApplyTrackDiff(s, dbAntScore.TrackDiff)

	rtutil.Log(c, zapper.Int("PackNo", int(ant.AntPackNo)),
		zapper.String("Score", num.FormatLargeFloat64(packet.Damage)),
		zapper.Int("Rank", int(ant.DgScore.Rank)),
		zapper.Bool("HighScoreUpdated", dbAntScore.NeedToUpdate),
		zapper.Int("ResetCounter", resetCounter),
	)

	// 응답 패킷 전송
	out := &l2c.FDgEndFreyja{
		AntPackNo: ant.AntPackNo,
		Score:     ant.DgScore,
		ItemDiff:  witem.ItemDiffToProtoItems(s, itemDiff),
		TrackDiff: genv.ToProtoTrackDiff(dbAntScore.TrackDiff),
	}
	if ticket != nil {
		out.ItemTicket = genv.ToProtoContentTicket(ticket)
	}
	c.JSON(http.StatusOK, out)
}
*/
