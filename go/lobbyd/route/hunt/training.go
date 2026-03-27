package hunt

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
package hunt

import (
	"fmt"
	"fs1/cms"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world"
	"fs1/lobbyd/world/witem"
	"fs1/lobbyd/world/wunlock"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

func handleTraining(c *gin.Context) {
	packet := &c2l.FHuntTrain{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}
	myInven := s.Store().Inven
	myHuntTrainingInfo := s.Store().HuntContent.TrainingInfo

	if ok := wunlock.IsHuntTrainingUnlocked(s.Store()); !ok {
		rtutil.JsonSerr(c, serr.CodeUnlockFirst)
		return
	}

	packNo := packet.PackNo
	if _, ok := cms.HuntTrainingPack[packNo]; !ok {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	// 패킷 인자 유효성 검사
	curTraining, ok := myHuntTrainingInfo.Trainings[packNo]
	if !ok {
		curTraining = genv.NewHuntTrainingEx(packNo)
	}

	reqStep := curTraining.Step + 1
	reqItemNo, reqAmount := cms.GetRequiredHuntTrainingCost(curTraining.Row, myHuntTrainingInfo.Grade, myHuntTrainingInfo.Lv, reqStep)

	consumeItem := witem.GetStackable(myInven, reqItemNo)
	if consumeItem == nil {
		rtutil.JsonSerr(c, serr.CodeInsufficientItem)
		return
	}

	upType, err := stepUpHuntTraining(myHuntTrainingInfo, curTraining)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeMaxStep, err)
		return
	}

	itemDiff := genv.NewItemDiff()
	witem.ConsumeStackItemToDiff(consumeItem, int(reqAmount), itemDiff)
	if err := witem.ValidateDiff(c, s, itemDiff); err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}

	dbTraining := &wdb.FDbHuntTraining{
		UserId:       s.UserId(),
		Grade:        myHuntTrainingInfo.Grade,
		Lv:           myHuntTrainingInfo.Lv,
		NextTraining: curTraining.Copy(),
		UpType:       upType,
	}
	switch upType {
	case cms.HuntTrainingUpTypeGrade:
		dbTraining.Grade += 1
		dbTraining.Lv = 1
		dbTraining.NextTraining.Step = 0
	case cms.HuntTrainingUpTypeLv:
		dbTraining.Lv += 1
		dbTraining.NextTraining.Step = 0
	default:
		dbTraining.NextTraining.Step += 1
	}

	if err := wdb.UpsertHuntTraining(dbTraining, itemDiff); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidState, err)
		return
	}

	witem.ApplyToInventory(s, itemDiff)
	myHuntTrainingInfo.Grade = dbTraining.Grade
	myHuntTrainingInfo.Lv = dbTraining.Lv
	cand := genv.NewHuntTrainingEx(dbTraining.NextTraining.Row.No)
	cand.Step = dbTraining.NextTraining.Step
	myHuntTrainingInfo.SetTraining(cand)
	myHuntTrainingInfo.ResetStep(dbTraining.UpType)

	world.SetHeroStatDirty(s, genv.HeroStatFlagMastery)

	out := &l2c.FHuntTrain{
		Grade:    myHuntTrainingInfo.Grade,
		Lv:       myHuntTrainingInfo.Lv,
		Training: cand.ToProto(),
		ItemDiff: witem.ItemDiffToProtoItems(s, itemDiff),
	}

	c.JSON(http.StatusOK, out)
}

func stepUpHuntTraining(myHuntTrainingInfo *genv.FHuntTrainingInfo,
	training *genv.FHuntTrainingEx) (cms.EHuntTrainingUpType, error) {

	myGrade := myHuntTrainingInfo.Grade
	myLv := myHuntTrainingInfo.Lv
	myStep := training.Step

	maxGrade, maxLv, maxStep, err := cms.GetHuntTrainingMaxEnchants(training.Row.No, myGrade, myLv)
	if err != nil {
		return cms.HuntTrainingUpTypeStep, err
	}

	if myStep < maxStep-1 {
		return cms.HuntTrainingUpTypeStep, nil
	}

	// max인 step에 대해 클라가 요청할 수 없음
	if myStep == maxStep {
		return cms.HuntTrainingUpTypeStep, fmt.Errorf("hunt training reached maximum step: %d",
			training.Row.No)
	}

	// step이 max가 되려 함

	// 다른 트레이닝들도 모두 max step이 아니면 max가 됨
	if !HaveAllOtherStepsMax(myHuntTrainingInfo, training, maxStep) {
		return cms.HuntTrainingUpTypeStep, nil
	}

	if myLv != maxLv {
		return cms.HuntTrainingUpTypeLv, nil
	}

	if myGrade != maxGrade {
		return cms.HuntTrainingUpTypeGrade, nil
	}

	// grade, lv가 max이면 내 step이 max가 됨
	return cms.HuntTrainingUpTypeStep, nil
}

func HaveAllOtherStepsMax(myHuntTrainingInfo *genv.FHuntTrainingInfo,
	nextTraining *genv.FHuntTrainingEx, maxStep int32) bool {

	if len(myHuntTrainingInfo.Trainings) != len(cms.HuntTrainingPackArr) {
		return false
	}

	for _, tr := range myHuntTrainingInfo.Trainings {
		if tr.Row.No == nextTraining.Row.No {
			continue
		}
		if tr.Step != maxStep {
			return false
		}
	}

	return true
}
*/
