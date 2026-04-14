package dg_event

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
	packet := &c2l.FDgEnterEvent{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	// 패킷의 인자 유효성 검사
	evtTemplPackNo := packet.EvtTemplPackNo
	evtTemplPackRow, ok := cms.EventTemplatePack[evtTemplPackNo]
	if !ok {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, rtutil.GErrInvalidEvtTemplPackNo)
		return
	}

	evtCatNo := packet.EvtCatNo
	evtCatRow, ok := cms.DgEventCategory[evtCatNo]
	if !ok {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, rtutil.GErrInvalidDgEvtCatNo)
		return
	}
	// 이벤트 기간 검사
	if cms.IsDgEventPlayExpired(evtTemplPackRow.DgEventTemplateNoRow, evtCatRow.DgEventCategoryPackNoRow) {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, fmt.Errorf("dg event is not available"))
		return
	}

	if cms.IsRaidTypeDgEvent(evtCatRow) {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}
	if packet.Step <= 0 || packet.Step > evtCatRow.DgCombatStepPackNoRow.MaxStep {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}
	myInven := s.Store().Inven

	if ok := wunlock.IsEventUnlocked(cms.EventTemplatePack[evtTemplPackNo], s.Store()); !ok {
		rtutil.JsonSerr(c, serr.CodeUnlockFirst)
		return
	}

	// Check ticket count
	if evtCatRow.ItemTicketNoRow != nil {
		cost := 1
		consumeItem := witem.GetStackable(myInven, evtCatRow.ItemTicketNoRow.TicketItemNo)
		if consumeItem == nil || consumeItem.CanDecAmount(cost) != nil {
			rtutil.JsonSerr(c, serr.CodeInsufficientTicket)
			return
		}
	}

	evt := s.Store().Track.GetDungeon(evtTemplPackNo, evtCatNo)
	if evt == nil {
		if packet.Step != 1 {
			err := fmt.Errorf("Invalid dungeon step: %d != 1", packet.Step)
			rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
			return
		}
		evt = genv.NewDgEventEx(evtTemplPackRow, evtCatRow)
		if err := s.Store().Track.SetDgEvent(evt); err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}
	} else {
		if evt.HighestStep+1 < packet.Step {
			err := fmt.Errorf("Invalid dungeon step: %d", packet.Step)
			rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
			return
		}
		evt.ClearStage()
		evt.CurCombatStep = packet.Step
	}

	evt.PrepareRewards(s)
	evt.StartTime = time.Now()

	if err := setNextStageSpawnInfos(evt, s.Store().User, myInven); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidState, err)
		return
	}

	rtutil.Log(c, zapper.Int("EvtCatNo", int(evt.EvtCategoryRow.No)),
		zapper.Int("StageNo", int(evt.GetStageNo())),
		zapper.Int("CurCombatStep", int(evt.CurCombatStep)),
		zapper.Int("HighestStep", int(evt.HighestStep)),
	)

	out := &l2c.FDgEnterEvent{
		EvtTemplPackNo: evt.EvtTemplPackRow.No,
		EvtCatNo:       evt.EvtCategoryRow.No,
		StageNo:        evt.CurrentStageRow.No,
		Step:           evt.CurCombatStep,
		StageUs:        cms.FI64Id(evt.StartTime.Unix()),
		SpawnWaves:     evt.CurrentStageSpawns,
	}

	c.JSON(http.StatusOK, out)
}
*/
