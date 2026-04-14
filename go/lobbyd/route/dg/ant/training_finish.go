package dg_ant

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fmt"
	"fs1/cms"
	"fs1/common/timeop"
	"fs1/common/zapper"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world"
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

func handlefinishTraining(c *gin.Context) {
	packet := &c2l.FDgFinishTraining{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}
	myDungeon := s.Store().Dungeon
	myCheckIn := s.Store().CheckIn

	if ok := wunlock.IsDgAntUnlocked(cms.TrainingAntPackNo, s.Store()); !ok {
		rtutil.JsonSerr(c, serr.CodeUnlockFirst)
		return
	}

	trainingNo := packet.TrainingNo
	row, _ := cms.DgTraining[trainingNo]
	curTraining, ok := myDungeon.Trainings[trainingNo]
	if !ok {
		err := fmt.Errorf("Training is not started: %d", trainingNo)
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	dbTraining, err := checkIfTrainingIsToBeDone(curTraining, row, 0)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	cand := toProtoDgAntTraining(trainingNo, dbTraining)
	success := dbTraining.Lv > curTraining.Lv

	itemDiff := genv.NewItemDiff()
	trackDiff := genv.NewTrackDiff(s, cms.QuestDomainGlobal)

	var resetTickets *wdb.FResetTickets

	if success {
		var err error
		cstat := world.GetContentStatWithOneMoreTraining(s, dbTraining)
		resetTickets, err = wticket.ResetExistingTickets(c, s, cstat, itemDiff)
		if err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}

		// 퀘스트
		wtrack.AccumulateToDiff(s, cms.TrackingTypeDgAntTraining, 1, 0, 0, trackDiff)

		dbTrainings := prepareDbTrainingsToUpdate(myDungeon.Trainings, trainingNo, dbTraining)
		if err := wdb.UpdateDgTrainings(s.UserId(), dbTrainings, itemDiff, resetTickets, trackDiff); err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeInvalidState, err)
			return
		}

		witem.ApplyToInventory(s, itemDiff)
		myDungeon.Trainings[trainingNo] = cand

		wticket.ApplyResetTickets(myCheckIn, resetTickets)
		// content state는 즉시 업데이트한다.
		world.UpdateContentStat(s, genv.ContentStatFlagTraining)
		// hero state는 dirty flag만 켠다.
		world.SetHeroStatDirty(s, genv.UserStatFlagDg)
		// 퀘스트
		wtrack.ApplyTrackDiff(s, trackDiff)
	}

	rtutil.Log(c,
		zapper.Bool("Success", success),
		zapper.Int("OldLv", int(curTraining.Lv)),
		zapper.Int("NewLv", int(cand.Lv)),
	)

	out := &l2c.FDgFinishTraining{
		Success:     success,
		Training:    *cand,
		ItemStatus:  witem.DiffToProtoStatus(s, itemDiff, s.Store().Inven),
		AdTickets:   genv.AdToProtoContentTickets(myCheckIn.AdTickets),
		ItemTickets: genv.MapItemProtoToContentTickets(myCheckIn.MapByItemTicket),
		TrackDiff:   genv.ToProtoTrackDiff(trackDiff),
	}

	c.JSON(http.StatusOK, out)
}

func checkIfTrainingIsToBeDone(src *co.FDgTraining, trainingRow *cms.FDgTrainingRow, boostTime int32) (*wdb.FDbDgTraining, error) {
	if timeop.IsZeroEpoch(int64(src.StartedUs)) {
		return nil, fmt.Errorf("training is not started yet")
	}
	if src.Lv >= cms.DgTraining[src.TrainingNo].TrainingMaxLv {
		return nil, fmt.Errorf("already reached max level")
	}

	elapsedTimeSec := time.Now().Unix() - int64(src.StartedUs)

	reqTime, _, ok := cms.GetRequiredDgAntTrainingCost(trainingRow.TrainingCostPackNoRow, src.Lv+1)
	if !ok {
		return nil, fmt.Errorf("cannot get training cost")
	}

	target := &wdb.FDbDgTraining{
		No:        src.TrainingNo,
		StartedUs: int64(src.StartedUs),
		Lv:        src.Lv,
	}

	marginSec := int64(gconf.GameRule.DgTrainingFinishMarginSec)
	if elapsedTimeSec+int64(boostTime)+marginSec >= int64(reqTime) {
		target.StartedUs = timeop.GetZeroEpoch()
		target.Lv = src.Lv + 1
	} else {
		target.StartedUs -= int64(boostTime)
	}

	return target, nil
}
*/
