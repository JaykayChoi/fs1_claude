package dg_main

/*
import (
	"errors"
	"fs1/cms"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world"
	"fs1/lobbyd/world/wdg"
	"fs1/lobbyd/world/witem"
	"fs1/lobbyd/world/wmon"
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

var gErrNonClearedDgMain = errors.New("clear this main dungeon before trying to sweep")

// 개미굴과 달리 메인 던전과 이벤트 던전은 소탕이 1회이다.
func handleSweep(c *gin.Context) {
	packet := &c2l.FDgSweepMain{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	mainCatNo := packet.MainCatNo
	s, dgMain := validateDgMainProgress(c, mainCatNo)
	if s == nil {
		return
	}
	myInven := s.Store().Inven
	myHero := s.Store().Hero

	if ok := wunlock.IsDgMainUnlocked(cms.DgMainCategory[mainCatNo], s.Store()); !ok {
		rtutil.JsonSerr(c, serr.CodeUnlockFirst)
		return
	}

	if cms.IsRaidTypeDgMain(dgMain.MainCategoryRow) {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}
	if packet.Step <= 0 || packet.Step > dgMain.MainCategoryRow.DgCombatStepPackNoRow.MaxStep || dgMain.HighestStep < packet.Step {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	ticket, err := getDgMainItemTicket(s, dgMain.MainCategoryRow)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	dgMain.PrepareRewards(s)
	killed := dgMain.Killed
	stageCnt := len(dgMain.MainCategoryRow.DgAreaNoRow.DgStageNoRows)

	for i := 0; i < stageCnt; i++ {
		curStage := dgMain.MainCategoryRow.DgAreaNoRow.DgStageNoRows[i]
		spawnWaves := make([]co.FSpawnWave, 0)
		yard := wdg.SpawnForStageByDg(curStage, dgMain.CurrentStageRng, myHero, myInven)
		if yard.Err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, yard.Err)
			return
		}
		spawnWaves = append(spawnWaves, yard.SpawnWaves...)
		wmon.ProcKillImpl(spawnWaves, world.NewKillDelegateWithDiff(s, killed.ItemDiff, killed.TrackDiff), killed, i == stageCnt-1)
	}

	dbConsume, code := wticket.PrepareMultipleConsumeItem(ticket, c, s, &s.Store().Hero.ContentStat, killed.ItemDiff, 1)
	if code != serr.CodeNoError {
		rtutil.JsonSerr(c, code)
		return
	}

	// 소탕은 첫 1회 보상이 존재할 수 없다.
	clearRewardItems := make([]*genv.FItem, 0)
	combatStepRow := cms.GetDgMainCombatStep(dgMain.MainCategoryRow, packet.Step)
	citems := wdg.GetDgReward(combatStepRow.DgRewardItemPack2NoRow, dgMain.CurrentStageRng)
	clearRewardItems = append(clearRewardItems, citems...)

	uiReward := make([]co.FStackDropItem, 0)
	uiDrop := make([]co.FStackDropItem, 0)
	for _, dropItem := range witem.DiffToProtoDiffWithoutState(killed.ItemDiff) {
		uiDrop = append(uiDrop, co.FStackDropItem{
			No:     dropItem.No,
			Amount: dropItem.Amount,
		})
	}
	for _, rewardItem := range clearRewardItems {
		uiReward = append(uiReward, co.FStackDropItem{
			No:     rewardItem.Row.No,
			Amount: cms.FI64Id(rewardItem.Amount),
		})
		witem.IncItemGroupToDiff(s, rewardItem, killed.ItemDiff)
	}
	if err := witem.ValidateDiff(c, s, killed.ItemDiff); err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}

	wtrack.AccumulateToDiff(s, cms.TrackingTypeDgMainClear, 1, int(dgMain.MainCategoryRow.No), 0, killed.TrackDiff)
	dbDgMain := &wdb.FDbDgMainWin{
		UserId:       s.UserId(),
		FinishedTime: time.Now(),
		MainCatNo:    dgMain.MainCategoryRow.No,
		StageNo:      dgMain.GetStageNo(),
		HighestStep:  dgMain.HighestStep,
		MonKillInfo:  killed,
	}

	if err := wdb.WinDgMain(dbDgMain, dbConsume); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	world.ApplyKilledToStore(s, killed)

	// 디비에 저장된 내용을 메모리에 적용한다.
	dgMain.StartTime = time.Now()
	dgMain.FinishedTime = time.Now()
	wticket.ApplyConsumeItem(ticket, dbConsume)
	wtrack.ApplyTrackDiff(s, killed.TrackDiff)

	// 응답 패킷 설정
	// Step은 스테이지를 선택하는 데는 영향을 미치지 않는다. 클라에서 난이도 결정할 때만 사용된다.
	out := &l2c.FDgSweepMain{
		MainCatNo: dgMain.MainCategoryRow.No,
		Step:      packet.Step,
	}
	out.ItemTicket = genv.ToProtoContentTicket(ticket)
	out.TrackDiff = genv.ToProtoTrackDiff(killed.TrackDiff)
	out.UiReward = uiReward
	out.UiDrop = uiDrop
	world.MakeReward(s, killed, &out.Reward)

	// 만에 하나 sweep이 enter와 win 사이에 들어와도 문제를 일으키지 않게 killDiff 클리어
	dgMain.PrepareRewards(s)

	// 응답 패킷 전송
	c.JSON(http.StatusOK, out)
}
*/
