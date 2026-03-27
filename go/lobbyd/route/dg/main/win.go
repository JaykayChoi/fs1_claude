package dg_main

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
	packet := &c2l.FDgWinMain{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	mainCatNo := packet.MainCatNo
	s, dgMain := validateDgMainProgress(c, mainCatNo)
	if s == nil {
		return
	}

	// 패킷 인자 유효성 검증
	if dgMain.CurrentStageRow == nil || dgMain.CurrentStageRow.No != packet.StageNo {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	ticket, err := getDgMainItemTicket(s, dgMain.MainCategoryRow)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	uiOnce := make([]co.FStackDropItem, 0)
	uiReward := make([]co.FStackDropItem, 0)
	uiDrop := make([]co.FStackDropItem, 0)

	isLastStage := cms.IsLastDungeonStage(dgMain.CurrentStageRow)

	killed := dgMain.Killed
	world.ProcKillWithKillInfo(s, cms.QuestDomainDgMain, dgMain.CurrentStageSpawns, packet.WaveRecords, dgMain.CurrentStageRng, killed, isLastStage)

	if isLastStage {
		dbDgMain := &wdb.FDbDgMainWin{
			UserId:       s.UserId(),
			FinishedTime: time.Now(),
			MainCatNo:    dgMain.MainCategoryRow.No,
			StageNo:      dgMain.GetStageNo(),
			HighestStep:  num.Max(dgMain.HighestStep, dgMain.CurCombatStep),
			MonKillInfo:  killed,
		}

		for _, dropItem := range witem.DiffToProtoDiffWithoutState(killed.ItemDiff) {
			uiDrop = append(uiDrop, co.FStackDropItem{
				No:     dropItem.No,
				Amount: dropItem.Amount,
			})
		}
		for _, rewardItem := range dgMain.FirstRewardItems {
			uiOnce = append(uiOnce, co.FStackDropItem{
				No:     rewardItem.Row.No,
				Amount: cms.FI64Id(rewardItem.Amount),
			})
			witem.IncItemGroupToDiff(s, rewardItem, killed.ItemDiff)
		}
		for _, rewardItem := range dgMain.ClearRewardItems {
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

		wtrack.AccumulateToDiff(s, cms.TrackingTypeDgMainClear, 1, int(dgMain.MainCategoryRow.No), 0, killed.TrackDiff)
		if err := wdb.WinDgMain(dbDgMain, dbConsume); err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}

		// 디비에 저장된 내용을 메모리에 적용한다.
		world.ApplyKilledToStore(s, killed)
		wticket.ApplyConsumeItem(ticket, dbConsume)
		wtrack.ApplyTrackDiff(s, killed.TrackDiff)
		dgMain.HighestStep = dbDgMain.HighestStep
		dgMain.FinishedTime = dbDgMain.FinishedTime
	}

	// 다음 스테이지 설정
	if err := setNextStageSpawnInfos(dgMain, s.Store().Hero, s.Store().Inven); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidState, err)
		return
	}

	out := &l2c.FDgWinMain{
		MainCatNo:   dgMain.MainCategoryRow.No,
		StageNo:     dgMain.GetStageNo(),
		Step:        dgMain.CurCombatStep,
		HighestStep: dgMain.HighestStep,
		StageUs:     cms.FI64Id(dgMain.StartTime.Unix()),
		SpawnWaves:  dgMain.CurrentStageSpawns,
		ItemTicket:  genv.ToProtoContentTicket(ticket),
		UiOnce:      uiOnce,
		UiReward:    uiReward,
		UiDrop:      uiDrop,
		TrackDiff:   genv.ToProtoTrackDiff(killed.TrackDiff),
	}
	if isLastStage {
		world.MakeReward(s, killed, &out.Reward)
		// 최종 스테이지가 완료되고, 패킷을 생성한 후, 보상관련 리셋 수행
		dgMain.PrepareRewards(s)
	} else {
		world.MakeEmptyReward(s, &out.Reward)
	}

	c.JSON(http.StatusOK, out)
}
*/
