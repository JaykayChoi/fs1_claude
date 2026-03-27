package dg_event

/*
import (
	"fs1/cms"
	"fs1/common/num"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world"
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

func handleWin(c *gin.Context) {
	packet := &c2l.FDgWinEvent{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	evtTemplPackNo := packet.EvtTemplPackNo
	evtCatNo := packet.EvtCatNo
	s, evt, _ := validateDgEventProgress(c, evtTemplPackNo, evtCatNo)
	if s == nil {
		return
	}

	// 패킷 인자 유효성 검증
	if evt.CurrentStageRow == nil || evt.CurrentStageRow.No != packet.StageNo {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	ticket, err := getDgEventItemTicket(s, evt.EvtCategoryRow)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	uiOnce := make([]co.FStackDropItem, 0)
	uiReward := make([]co.FStackDropItem, 0)
	uiDrop := make([]co.FStackDropItem, 0)

	isLastStage := cms.IsLastDungeonStage(evt.CurrentStageRow)

	killed := evt.Killed
	world.ProcKillWithKillInfo(s, cms.QuestDomainDgEvent, evt.CurrentStageSpawns, packet.WaveRecords, evt.CurrentStageRng, killed, isLastStage)

	if isLastStage {
		dbDgEvt := &wdb.FDbDgEventWin{
			UserId:         s.UserId(),
			FinishedTime:   time.Now(),
			EvtTemplPackNo: evt.EvtTemplPackRow.No,
			EvtCatNo:       evt.EvtCategoryRow.No,
			StageNo:        evt.CurrentStageRow.No,
			HighestStep:    num.Max(evt.HighestStep, evt.CurCombatStep),
			MonKillInfo:    killed,
		}

		for _, dropItem := range witem.DiffToProtoDiffWithoutState(killed.ItemDiff) {
			uiDrop = append(uiDrop, co.FStackDropItem{
				No:     dropItem.No,
				Amount: dropItem.Amount,
			})
		}
		for _, rewardItem := range evt.FirstRewardItems {
			uiOnce = append(uiOnce, co.FStackDropItem{
				No:     rewardItem.Row.No,
				Amount: cms.FI64Id(rewardItem.Amount),
			})
			witem.IncItemGroupToDiff(s, rewardItem, killed.ItemDiff)
		}
		for _, rewardItem := range evt.ClearRewardItems {
			uiReward = append(uiReward, co.FStackDropItem{
				No:     rewardItem.Row.No,
				Amount: cms.FI64Id(rewardItem.Amount),
			})
			witem.IncItemGroupToDiff(s, rewardItem, killed.ItemDiff)
		}

		dbConsume, code := wticket.PrepareConsumeItem(ticket, c, s, &s.Store().Hero.ContentStat, killed.ItemDiff)
		if code != serr.CodeNoError {
			rtutil.JsonSerr(c, code)
			return
		}

		if err := witem.ValidateDiff(c, s, killed.ItemDiff); err != nil {
			rtutil.JsonSerrFull(c, err)
			return
		}

		wtrack.AccumulateToDiff(s, cms.TrackingTypeDgAntClear, 1, int(dbDgEvt.EvtCatNo), 0, killed.TrackDiff)
		if err := wdb.WinDgEvent(dbDgEvt, dbConsume); err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}

		// 디비에 저장된 내용을 메모리에 적용한다.
		world.ApplyKilledToStore(s, killed)
		wticket.ApplyConsumeItem(ticket, dbConsume)
		wtrack.ApplyTrackDiff(s, killed.TrackDiff)
		evt.HighestStep = dbDgEvt.HighestStep
		evt.FinishedTime = dbDgEvt.FinishedTime
	}

	// 다음 스테이지 설정
	if err := setNextStageSpawnInfos(evt, s.Store().Hero, s.Store().Inven); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidState, err)
		return
	}

	out := &l2c.FDgWinEvent{
		EvtTemplPackNo: evt.EvtTemplPackRow.No,
		EvtCatNo:       evt.EvtCategoryRow.No,
		StageNo:        evt.GetStageNo(),
		Step:           evt.CurCombatStep,
		HighestStep:    evt.HighestStep,
		StageUs:        cms.FI64Id(evt.StartTime.Unix()),
		SpawnWaves:     evt.CurrentStageSpawns,
		ItemTicket:     genv.ToProtoContentTicket(ticket),
		UiOnce:         uiOnce,
		UiReward:       uiReward,
		UiDrop:         uiDrop,
	}
	if isLastStage {
		out.TrackDiff = genv.ToProtoTrackDiff(killed.TrackDiff)
		world.MakeReward(s, killed, &out.Reward)
		// 최종 스테이지가 완료되고, 패킷을 생성한 후, 보상관련 리셋 수행
		evt.PrepareRewards(s)
	} else {
		world.MakeEmptyReward(s, &out.Reward)
	}

	c.JSON(http.StatusOK, out)
}
*/
