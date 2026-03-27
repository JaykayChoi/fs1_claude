package dg_ant

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"errors"
	"fmt"
	"fs1/cms"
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
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

var gErrNoAntTrainingBoostAdTicket = errors.New("No ad ticket to boost ant training")

func handleBoostTraining(c *gin.Context) {
	packet := &c2l.FDgBoostTraining{}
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

	boostTicket := getAntAdTicket(s)
	if boostTicket == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, gErrNoAntTrainingBoostAdTicket)
		return
	}

	dbTraining, err := checkIfTrainingIsToBeDone(curTraining, row, cms.DgAnt02TrainingBoostSec)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}
	isLvChanged := dbTraining.Lv > curTraining.Lv

	cstat := world.GetContentStatWithOneMoreTraining(s, dbTraining)
	dbConsume, code := wticket.PrepareConsumeAd(boostTicket, s, cstat)
	if code != serr.CodeNoError {
		rtutil.JsonSerr(c, code)
		return
	}

	itemDiff := genv.NewItemDiff()
	trackDiff := genv.NewTrackDiff(s, cms.QuestDomainGlobal)

	var resetTickets *wdb.FResetTickets

	if isLvChanged {
		if resetTickets, err = wticket.ResetExistingTickets(c, s, cstat, itemDiff); err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}
	}

	wtrack.AccumulateToDiff(s, cms.TrackingTypeDgAntTraining, 1, 0, 0, trackDiff)

	dbTrainings := prepareDbTrainingsToUpdate(myDungeon.Trainings, trainingNo, dbTraining)
	if err := wdb.UpdateBoostedDgTrainings(s.UserId(), dbTrainings, dbConsume, itemDiff, resetTickets, trackDiff); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidState, err)
		return
	}

	wticket.ApplyConsumeAd(boostTicket, dbConsume)
	cand := toProtoDgAntTraining(trainingNo, dbTraining)
	myDungeon.Trainings[trainingNo] = cand

	if isLvChanged {
		witem.ApplyToInventory(s, itemDiff)

		wticket.ApplyResetTickets(myCheckIn, resetTickets)
		// content state는 즉시 업데이트한다.
		world.UpdateContentStat(s, genv.ContentStatFlagTraining)
		// hero state는 dirty flag만 켠다.
		world.SetHeroStatDirty(s, genv.HeroStatFlagDg)
		// 퀘스트
		wtrack.ApplyTrackDiff(s, trackDiff)
	}

	out := &l2c.FDgBoostTraining{
		Training:    *cand,
		ItemStatus:  witem.DiffToProtoStatus(s, itemDiff, s.Store().Inven),
		AdTickets:   genv.AdToProtoContentTickets(myCheckIn.AdTickets),
		ItemTickets: genv.MapItemProtoToContentTickets(myCheckIn.MapByItemTicket),
		TrackDiff:   genv.ToProtoTrackDiff(trackDiff),
	}
	c.JSON(http.StatusOK, out)
}
*/
