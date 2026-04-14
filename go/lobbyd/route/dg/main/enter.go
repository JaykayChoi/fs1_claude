package dg_main

/*
import (
	"fmt"
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/world/witem"
	"fs1/lobbyd/world/wunlock"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"
	"time"

	"github.com/gin-gonic/gin"
)

func handleEnter(c *gin.Context) {
	packet := &c2l.FDgEnterMain{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	// 패킷의 인자 유효성 검사
	mainCatRow := cms.DgMainCategory[packet.MainCatNo]
	if mainCatRow == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, rtutil.GErrInvalidDgEvtCatNo)
		return
	}
	if cms.IsRaidTypeDgMain(mainCatRow) {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}
	if packet.Step <= 0 || packet.Step > mainCatRow.DgCombatStepPackNoRow.MaxStep {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}
	myInven := s.Store().Inven

	// Check unlock
	if ok := wunlock.IsDgMainUnlocked(mainCatRow, s.Store()); !ok {
		rtutil.JsonSerr(c, serr.CodeUnlockFirst)
		return
	}

	// Check ticket count
	if mainCatRow.ItemTicketNoRow != nil {
		cost := 1
		consumeItem := witem.GetStackable(myInven, mainCatRow.ItemTicketNoRow.TicketItemNo)
		if consumeItem == nil || consumeItem.CanDecAmount(cost) != nil {
			rtutil.JsonSerr(c, serr.CodeInsufficientTicket)
			return
		}
	}

	dgMain, ok := s.Store().Dungeon.Mains[mainCatRow.No]
	if !ok {
		if packet.Step != 1 {
			err := fmt.Errorf("Invalid dungeon step: %d != 1", packet.Step)
			rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
			return
		}
		dgMain = genv.NewDgMainEx(mainCatRow)
		s.Store().Dungeon.SetMain(dgMain)
	} else {
		if dgMain.HighestStep+1 < packet.Step {
			err := fmt.Errorf("Invalid dungeon step: %d", packet.Step)
			rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
			return
		}
		dgMain.ClearStage()
		dgMain.CurCombatStep = packet.Step
	}

	dgMain.PrepareRewards(s)
	dgMain.StartTime = time.Now()
	if err := setNextStageSpawnInfos(dgMain, s.Store().User, myInven); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidState, err)
		return
	}

	rtutil.Log(c, zapper.Int("MainCatNo", int(dgMain.MainCategoryRow.No)),
		zapper.Int("StageNo", int(dgMain.GetStageNo())),
		zapper.Int("CurCombatStep", int(dgMain.CurCombatStep)),
		zapper.Int("HighestStep", int(dgMain.HighestStep)),
	)

	out := &l2c.FDgEnterMain{
		MainCatNo:  dgMain.MainCategoryRow.No,
		StageNo:    dgMain.CurrentStageRow.No,
		Step:       dgMain.CurCombatStep,
		StageUs:    cms.FI64Id(dgMain.StartTime.Unix()),
		SpawnWaves: dgMain.CurrentStageSpawns,
	}

	c.JSON(http.StatusOK, out)
}
*/
