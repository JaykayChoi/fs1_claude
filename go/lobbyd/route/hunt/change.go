package hunt

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
package hunt

import (
	"fs1/cms"
	"fs1/common/random"
	"fs1/common/timeop"
	"fs1/common/zapper"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/wmon"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

func handleChange(c *gin.Context) {
	packet := &c2l.FHuntChange{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	if s.Store().HuntContent.Hunt == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	myHunt := s.Store().HuntContent.Hunt
	myAdv := s.Store().Adv

	if !isResetCounterEqual(myHunt.ResetCounter) {
		rtutil.JsonSerr(c, serr.CodeHuntResetTime)
		return
	}

	remainTimeInSec, errCode := checkExpired(myHunt, s)
	if errCode != serr.CodeNoError {
		rtutil.JsonSerr(c, errCode)
		return
	}

	// Fetch first hunt stage
	areaNos := []cms.FAdvAreaNo{packet.Area1No, packet.Area2No, packet.Area3No}
	firstStageRow, err := getFristHuntStage(areaNos)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidState, err)
		return
	}

	if ok := checkAvailableAreas(myAdv.HighestStageNo, myAdv.HighestStageDiff, areaNos); !ok {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	stageRng := random.NewUnlocked()
	curTime := timeop.UnixSecNow()

	dbHunt := &wdb.FHuntChange{
		UserId:           s.UserId(),
		Area1No:          int32(packet.Area1No),
		Area2No:          int32(packet.Area2No),
		Area3No:          int32(packet.Area3No),
		CurrentStageNo:   firstStageRow.No,
		CurrentStageSeed: stageRng.State(),
		RemainTimeInSec:  remainTimeInSec,
	}

	if err := wdb.ChangeHunt(dbHunt); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	myHunt.Area1No = cms.FAdvAreaNo(dbHunt.Area1No)
	myHunt.Area2No = cms.FAdvAreaNo(dbHunt.Area2No)
	myHunt.Area3No = cms.FAdvAreaNo(dbHunt.Area3No)
	myHunt.CurrentStageRow = firstStageRow
	myHunt.CurrentStageTime = curTime
	myHunt.CurrentStageRng = stageRng
	myHunt.RemainTimeInSec = remainTimeInSec

	yard := wmon.SpawnForStageByHunt(myHunt, s.Store().User, s.Store().Inven)
	if yard.Err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, yard.Err)
		return
	}

	myHunt.CurrentStageSpawns = yard.SpawnWaves

	out := &l2c.FHuntChange{
		StageNo:       myHunt.CurrentStageRow.No,
		StageUs:       cms.FI64Id(myHunt.CurrentStageTime.Unix()),
		SpawnWaves:    yard.SpawnWaves,
		RemainTimeSec: remainTimeInSec,
		HuntState:     myHunt.HuntState,
	}

	rtutil.Log(c,
		zapper.Int("CurrentStageNo", int(myHunt.CurrentStageRow.No)),
		zapper.Int("RemainTimeSec", int(myHunt.RemainTimeInSec)),
		zapper.String("HuntState", myHunt.HuntState.String()),
	)

	c.JSON(http.StatusOK, out)
}
*/
