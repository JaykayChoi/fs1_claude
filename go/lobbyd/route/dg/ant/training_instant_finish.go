package dg_ant

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fmt"
	"fs1/cms"
	"fs1/common/timeop"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world"
	"fs1/lobbyd/world/wdg"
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

func handleInstantFinishTraining(c *gin.Context) {
	packet := &c2l.FDgInstantFinishTraining{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}
	myInven := s.Store().Inven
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
	if curTraining.Lv == row.TrainingMaxLv {
		err := fmt.Errorf("Training already reached max level: %d", trainingNo)
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	consumeItem := witem.GetStackable(myInven, cms.ItemNoCrystal)
	if consumeItem == nil {
		rtutil.JsonSerr(c, serr.CodeInsufficientItem)
		return
	}

	reqTime, _, ok := cms.GetRequiredDgAntTrainingCost(row.TrainingCostPackNoRow, curTraining.Lv+1)
	if !ok {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}
	cost := wdg.CalDgTrainingCostToFinish(reqTime, curTraining)

	itemDiff := genv.NewItemDiff()
	trackDiff := genv.NewTrackDiff(s, cms.QuestDomainGlobal)

	witem.ConsumeStackItemToDiff(consumeItem, cost, itemDiff)
	if err := witem.ValidateDiff(c, s, itemDiff); err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}
	wtrack.AccumulateToDiff(s, cms.TrackingTypeSpendItem, cost, int(consumeItem.Row.No), 0, trackDiff)

	dbTraining := &wdb.FDbDgTraining{
		No:        trainingNo,
		StartedUs: timeop.GetZeroEpoch(),
		Lv:        curTraining.Lv + 1,
	}

	cstat := world.GetContentStatWithOneMoreTraining(s, dbTraining)
	resetTickets, err := wticket.ResetExistingTickets(c, s, cstat, itemDiff)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	wtrack.AccumulateToDiff(s, cms.TrackingTypeDgAntTraining, 1, 0, 0, trackDiff)

	dbTrainings := prepareDbTrainingsToUpdate(myDungeon.Trainings, trainingNo, dbTraining)
	if err := wdb.InstantFinishDgTrainings(s.UserId(), dbTrainings, itemDiff, resetTickets, trackDiff); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidState, err)
		return
	}

	witem.ApplyToInventory(s, itemDiff)
	cand := toProtoDgAntTraining(trainingNo, dbTraining)
	myDungeon.Trainings[trainingNo] = cand
	wticket.ApplyResetTickets(myCheckIn, resetTickets)

	// content state는 즉시 업데이트한다.
	world.UpdateContentStat(s, genv.ContentStatFlagTraining)
	// hero state는 dirty flag만 켠다.
	world.SetHeroStatDirty(s, genv.HeroStatFlagDg)
	// 퀘스트
	wtrack.ApplyTrackDiff(s, trackDiff)

	out := &l2c.FDgInstantFinishTraining{
		Training:    *cand,
		ItemStatus:  witem.DiffToProtoStatus(s, itemDiff, myInven),
		AdTickets:   genv.AdToProtoContentTickets(myCheckIn.AdTickets),
		ItemTickets: genv.MapItemProtoToContentTickets(myCheckIn.MapByItemTicket),
		TrackDiff:   genv.ToProtoTrackDiff(trackDiff),
	}

	c.JSON(http.StatusOK, out)
}
*/
