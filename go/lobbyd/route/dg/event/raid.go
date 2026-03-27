package dg_event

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
	packet := &c2l.FDgEnterEventRaid{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	// 패킷의 인자 유효성 검사
	evtTemplPackNo := packet.EvtTemplPackNo
	evtTemplPackRow, ok := cms.EventTemplatePack[evtTemplPackNo]
	if !ok {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	evtCatRow := cms.DgEventCategory[packet.EvtCatNo]
	if evtCatRow == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	// 이벤트 기간 검사
	if cms.IsDgEventPlayExpired(evtTemplPackRow.DgEventTemplateNoRow, evtCatRow.DgEventCategoryPackNoRow) {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, fmt.Errorf("dg event is not available"))
		return
	}

	if !cms.IsRaidTypeDgEvent(evtCatRow) {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}
	myHero := s.Store().Hero
	myInven := s.Store().Inven

	if ok := wunlock.IsEventUnlocked(cms.EventTemplatePack[evtTemplPackNo], s.Store()); !ok {
		rtutil.JsonSerr(c, serr.CodeUnlockFirst)
		return
	}

	evt := s.Store().Track.GetDungeon(evtTemplPackNo, evtCatRow.No)
	if evt == nil {
		evt = genv.NewDgEventEx(evtTemplPackRow, evtCatRow)
	} else {
		evt.StartTime = time.Now()
		evt.FinishedTime = time.Time{}
	}

	if err := setRaidStage(evt, myHero, myInven); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	// Check ticket count
	if evt.EvtCategoryRow.ItemTicketNoRow != nil {
		cost := 1
		consumeItem := witem.GetStackable(myInven, evt.EvtCategoryRow.ItemTicketNoRow.TicketItemNo)
		if consumeItem == nil || consumeItem.CanDecAmount(cost) != nil {
			rtutil.JsonSerr(c, serr.CodeInsufficientTicket)
			return
		}
	}

	if err := s.Store().Track.SetDgEvent(evt); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	s.Store().Dungeon.RankingRaidStartTime = time.Now()

	rtutil.Log(c, zapper.Int("EvtCatNo", int(evt.EvtCategoryRow.No)),
		zapper.String("HighScore", num.FormatLargeFloat64(evt.Score.HighestScore)),
		zapper.Int("Rank", int(evt.Score.Rank)),
		zapper.Int("ResetCounter", int(evt.Score.ResetCounter)),
	)

	out := &l2c.FDgEnterEventRaid{
		EvtTemplPackNo: evtTemplPackNo,
		EvtCatNo:       evt.EvtCategoryRow.No,
		StageNo:        evt.CurrentStageRow.No,
		StageUs:        cms.FI64Id(evt.StartTime.Unix()),
		SpawnWaves:     evt.CurrentStageSpawns,
	}

	c.JSON(http.StatusOK, out)
}

func handleEndRaid(c *gin.Context) {
	packet := &c2l.FDgEndEventRaid{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s, evt, _ := validateDgEventProgress(c, packet.EvtTemplPackNo, packet.EvtCatNo)
	if s == nil {
		return
	}

	if packet.Damage == 0 {
		rtutil.JsonSerr(c, serr.CodeDgZeroDamageError)
		return
	}

	if packet.BossLv <= 0 || packet.BossLv > evt.EvtCategoryRow.DgRaidPackNoRow.MaxLv {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	if s.Store().Dungeon.IsRankingRaidTimeout() {
		rtutil.JsonSerr(c, serr.CodeContentTimeout)
		return
	}

	ticket, err := getDgEventItemTicket(s, evt.EvtCategoryRow)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	itemDiff := genv.NewItemDiff()
	dbEvtScore := &wdb.FDbDgEventScore{
		UserId:         s.UserId(),
		EvtTemplPackNo: evt.EvtTemplPackRow.No,
		EvtCatNo:       evt.EvtCategoryRow.No,
		StageNo:        evt.GetStageNo(),
		FinishedTime:   time.Now(),
		Score:          evt.Score,
		TrackDiff:      genv.NewTrackDiff(s, cms.QuestDomainGlobal),
	}

	dbConsume, code := wticket.PrepareConsumeItem(ticket, c, s, &s.Store().Hero.ContentStat, itemDiff)
	if code != serr.CodeNoError {
		rtutil.JsonSerr(c, code)
		return
	}

	rewardItems := wdg.GetDgRaidReward(evt.EvtCategoryRow.DgRaidPackNoRow, packet.BossLv, itemDiff.Rng)
	resetCounter := world.ResetCounter(evt.EvtTemplPackRow.ResetContent)

	if int(evt.Score.ResetCounter) != resetCounter || packet.Damage > evt.Score.HighestScore {
		dbEvtScore.NeedToUpdate = true
		dbEvtScore.Score = co.FDgScore{
			HighestLv:    packet.BossLv,
			HighestScore: packet.Damage,
			ResetCounter: int32(resetCounter),
		}
		wtrack.RegisterDgEventRanking(s, evt.EvtTemplPackRow, dbEvtScore.Score.HighestScore, resetCounter)
	}

	for _, rewardItem := range rewardItems {
		witem.IncItemGroupToDiff(s, rewardItem, itemDiff)
	}
	if err := witem.ValidateDiff(c, s, itemDiff); err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}

	if dbEvtScore.NeedToUpdate {
		if evt.EvtTemplPackRow.DgRankingPackNoRow == nil {
			err := fmt.Errorf("event template packRow has no ranking pack: %d", evt.EvtTemplPackRow.No)
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}
		wdb.InsertIgnoreRankingReward(s.UserId(), evt.EvtTemplPackRow.DgRankingPackNo)
		rank, err := ranking.GetMyEventRank(s.UserId(), s.Store().Hero.RegServer.ServerId,
			evt.EvtTemplPackRow.DgRankingPackNoRow, int(dbEvtScore.Score.ResetCounter))
		if err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}
		dbEvtScore.Score.Rank = int32(rank)
	}

	wtrack.AccumulateToDiff(s, cms.TrackingTypeDgEventClear, 1, int(dbEvtScore.EvtCatNo), 0, dbEvtScore.TrackDiff)
	// 디비 적용
	if err := wdb.EndDgEventScorePlay(dbEvtScore, itemDiff, dbConsume); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	// ant 업데이트
	prevEvtScore := dbEvtScore.Score
	if dbEvtScore.NeedToUpdate {
		evt.FinishedTime = dbEvtScore.FinishedTime
		evt.Score = dbEvtScore.Score
	}
	// 인벤토리 업데이트
	witem.ApplyToInventory(s, itemDiff)
	// 티켓 업데이트
	wticket.ApplyConsumeItem(ticket, dbConsume)
	// 퀘스트 업데이트
	wtrack.ApplyTrackDiff(s, dbEvtScore.TrackDiff)

	rtutil.Log(c, zapper.Int("PackNo", int(evt.EvtCategoryRow.No)),
		zapper.String("Score", num.FormatLargeFloat64(packet.Damage)),
		zapper.Int("BossLv", int(packet.BossLv)),
		zapper.Int("Rank", int(dbEvtScore.Score.Rank)),
		zapper.Bool("HighScoreUpdated", dbEvtScore.NeedToUpdate),
		zapper.Int("ResetCounter", resetCounter),
		zapper.String("PrevScore", num.FormatLargeFloat64(prevEvtScore.HighestScore)),
		zapper.Int("PrevBossLv", int(prevEvtScore.HighestLv)),
		zapper.Int("PrevRank", int(prevEvtScore.Rank)),
		zapper.Int("PrevResetCounter", int(prevEvtScore.ResetCounter)),
	)

	// 응답 패킷 전송
	out := &l2c.FDgEndEventRaid{
		EvtTemplPackNo: evt.EvtTemplPackRow.No,
		EvtCatNo:       evt.EvtCategoryRow.No,
		Score:          evt.Score,
		ItemTicket:     genv.ToProtoContentTicket(ticket),
		ItemDiff:       witem.ItemDiffToProtoItems(s, itemDiff),
		TrackDiff:      genv.ToProtoTrackDiff(dbEvtScore.TrackDiff),
	}
	c.JSON(http.StatusOK, out)
}
*/
