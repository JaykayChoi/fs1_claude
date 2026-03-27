package dg_main

/*
import (
	"fmt"
	"fs1/cms"
	"fs1/common/num"
	"fs1/common/zapper"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/social/ranking"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world"
	"fs1/lobbyd/world/wdg"
	"fs1/lobbyd/world/witem"
	"fs1/lobbyd/world/wticket"
	"fs1/lobbyd/world/wtrack"
	"fs1/lobbyd/world/wunlock"
	"fs1/proto/c2l"
	"fs1/proto/co"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"
	"time"

	"github.com/gin-gonic/gin"
)

func handleEnterRaid(c *gin.Context) {
	packet := &c2l.FDgEnterMainRaid{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	// 패킷의 인자 유효성 검사
	mainCatRow := cms.DgMainCategory[packet.MainCatNo]
	if mainCatRow == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	if !cms.IsRaidTypeDgMain(mainCatRow) {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}
	myHero := s.Store().Hero
	myInven := s.Store().Inven

	if ok := wunlock.IsDgMainUnlocked(mainCatRow, s.Store()); !ok {
		rtutil.JsonSerr(c, serr.CodeUnlockFirst)
		return
	}

	dgMain, ok := s.Store().Dungeon.Mains[mainCatRow.No]
	if !ok {
		dgMain = genv.NewDgMainEx(mainCatRow)
	} else {
		dgMain.StartTime = time.Now()
		dgMain.FinishedTime = time.Time{}
	}

	if err := setRaidStage(dgMain, myHero, myInven); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	// Check ticket count
	if dgMain.MainCategoryRow.ItemTicketNoRow != nil {
		cost := 1
		consumeItem := witem.GetStackable(myInven, dgMain.MainCategoryRow.ItemTicketNoRow.TicketItemNo)
		if consumeItem == nil || consumeItem.CanDecAmount(cost) != nil {
			rtutil.JsonSerr(c, serr.CodeInsufficientTicket)
			return
		}
	}

	s.Store().Dungeon.Mains[mainCatRow.No] = dgMain
	s.Store().Dungeon.RankingRaidStartTime = time.Now()

	rtutil.Log(c, zapper.Int("MainCatNo", int(dgMain.MainCategoryRow.No)),
		zapper.String("HighScore", num.FormatLargeFloat64(dgMain.Score.HighestScore)),
		zapper.Int("Rank", int(dgMain.Score.Rank)),
		zapper.Int("ResetCounter", int(dgMain.Score.ResetCounter)),
	)

	out := &l2c.FDgEnterMainRaid{
		MainCatNo:  dgMain.MainCategoryRow.No,
		StageNo:    dgMain.CurrentStageRow.No,
		StageUs:    cms.FI64Id(dgMain.StartTime.Unix()),
		SpawnWaves: dgMain.CurrentStageSpawns,
	}

	c.JSON(http.StatusOK, out)
}

func handleEndRaid(c *gin.Context) {
	packet := &c2l.FDgEndMainRaid{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s, dgMain := validateDgMainProgress(c, packet.MainCatNo)
	if s == nil {
		return
	}

	if packet.Damage == 0 {
		rtutil.JsonSerr(c, serr.CodeDgZeroDamageError)
		return
	}

	if packet.BossLv <= 0 || packet.BossLv > dgMain.MainCategoryRow.DgRaidPackNoRow.MaxLv {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	if s.Store().Dungeon.IsRankingRaidTimeout() {
		rtutil.JsonSerr(c, serr.CodeContentTimeout)
		return
	}

	needTicket := dgMain.MainCategoryRow.ItemTicketNoRow != nil
	var ticket *genv.FItemTicket

	if needTicket {
		var err error
		ticket, err = getDgMainItemTicket(s, dgMain.MainCategoryRow)
		if err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeInsufficientTicket, err)
			return
		}
	}

	itemDiff := genv.NewItemDiff()

	dbDgMainScore := &wdb.FDbDgMainScore{
		UserId:       s.UserId(),
		MainCatRow:   dgMain.MainCategoryRow,
		StageNo:      dgMain.GetStageNo(),
		FinishedTime: time.Now(),
		Score:        dgMain.Score,
		TrackDiff:    genv.NewTrackDiff(s, cms.QuestDomainGlobal),
	}

	var dbConsume *wdb.FConsumeItemTicket
	if needTicket {
		var code serr.ECodeType
		dbConsume, code = wticket.PrepareConsumeItem(ticket, c, s, &s.Store().Hero.ContentStat, itemDiff)
		if code != serr.CodeNoError {
			rtutil.JsonSerr(c, code)
			return
		}
	}

	rewardItems := wdg.GetDgRaidReward(dgMain.MainCategoryRow.DgRaidPackNoRow, packet.BossLv, itemDiff.Rng)
	resetCounter := world.ResetCounter(cms.ResetContentDgWeekly)
	if int(dgMain.Score.ResetCounter) != resetCounter || packet.Damage > dgMain.Score.HighestScore {
		dbDgMainScore.NeedToUpdate = true

		dbDgMainScore.Score = co.FDgScore{
			HighestLv:    packet.BossLv,
			HighestScore: packet.Damage,
			ResetCounter: int32(resetCounter),
		}

		if err := ranking.SaveDgMain(s, dbDgMainScore); err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}
	}

	if needTicket || len(rewardItems) > 0 {
		for _, rewardItem := range rewardItems {
			witem.IncItemGroupToDiff(s, rewardItem, itemDiff)
		}
		if err := witem.ValidateDiff(c, s, itemDiff); err != nil {
			rtutil.JsonSerrFull(c, err)
			return
		}
	}

	if dbDgMainScore.NeedToUpdate {
		if dgMain.MainCategoryRow.RankingPackNoRow == nil {
			err := fmt.Errorf("DgMainCategory has no ranking pack: %d", dgMain.MainCategoryRow.No)
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}
		wdb.InsertIgnoreRankingReward(s.UserId(), dgMain.MainCategoryRow.RankingPackNoRow.No)
		rank, err := ranking.GetMyDgMainRank(s.UserId(), s.Store().Hero.RegServer.ServerId,
			dbDgMainScore.MainCatRow.RankingPackNoRow, int(dbDgMainScore.Score.ResetCounter))
		if err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}
		dbDgMainScore.Score.Rank = int32(rank)
	}

	wtrack.AccumulateToDiff(s, cms.TrackingTypeDgMainClear, 1, int(dbDgMainScore.MainCatRow.No), 0, dbDgMainScore.TrackDiff)
	// 디비 적용
	if err := wdb.EndDgMainScorePlay(dbDgMainScore, itemDiff, dbConsume); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	// ant 업데이트
	if dbDgMainScore.NeedToUpdate {
		dgMain.FinishedTime = dbDgMainScore.FinishedTime
		dgMain.Score = dbDgMainScore.Score
	}
	// 인벤토리 업데이트
	witem.ApplyToInventory(s, itemDiff)
	// 티켓 업데이트
	wticket.ApplyConsumeItem(ticket, dbConsume)
	// 퀘스트 업데이트
	wtrack.ApplyTrackDiff(s, dbDgMainScore.TrackDiff)

	rtutil.Log(c, zapper.Int("MainCatNo", int(dgMain.MainCategoryRow.No)),
		zapper.String("Score", num.FormatLargeFloat64(packet.Damage)),
		zapper.Int("Rank", int(dbDgMainScore.Score.Rank)),
		zapper.Bool("HighScoreUpdated", dbDgMainScore.NeedToUpdate),
		zapper.Int("ResetCounter", resetCounter),
	)

	// 응답 패킷 전송
	out := &l2c.FDgEndMainRaid{
		MainCatNo: dbDgMainScore.MainCatRow.No,
		Score:     dbDgMainScore.Score,
		ItemDiff:  witem.ItemDiffToProtoItems(s, itemDiff),
		TrackDiff: genv.ToProtoTrackDiff(dbDgMainScore.TrackDiff),
	}
	if ticket != nil {
		out.ItemTicket = genv.ToProtoContentTicket(ticket)
	}
	c.JSON(http.StatusOK, out)
}
*/
