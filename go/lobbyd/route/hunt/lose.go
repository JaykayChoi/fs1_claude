package hunt

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
package hunt

import (
	"fmt"
	"fs1/cms"
	"fs1/common/timeop"
	"fs1/common/zapper"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/wmon"
	"fs1/lobbyd/world/wpvp"
	"fs1/lobbyd/world/wtrack"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

func handleLose(c *gin.Context) {
	packet := &c2l.FHuntLose{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := validateHuntInProgress(c, packet.StageNo)
	if s == nil {
		return
	}

	myHunt := s.Store().HuntContent.Hunt
	myAdv := s.Store().Adv

	if myHunt.HuntState != cms.HuntStatePlaying {
		err := fmt.Errorf("Hunt is not in progress.")
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	remainTimeInSec, errCode := checkExpired(myHunt, s)
	// 사냥 시간이 종료되어도 진행하고 있던 사냥까지는 승리/실패를 허용한다.
	if errCode != serr.CodeNoError && errCode != serr.CodeHuntTimeout {
		rtutil.JsonSerr(c, errCode)
		return
	}

	// Get first stage
	areaNos := []cms.FAdvAreaNo{myHunt.Area1No, myHunt.Area2No, myHunt.Area3No}
	next, err := getFristHuntStage(areaNos)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidState, err)
		return
	}

	if ok := checkAvailableAreas(myAdv.HighestStageNo, myAdv.HighestStageDiff, areaNos); !ok {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	var huntState cms.EHuntState
	if packet.Finish == true || remainTimeInSec == 0 {
		if isResetCounterEqual(myHunt.ResetCounter) {
			huntState = cms.HuntStateFinished
		} else {
			huntState = cms.HuntStateReady
		}
	} else {
		huntState = cms.HuntStatePlaying
	}

	trackDiff := genv.NewTrackDiff(s, cms.QuestDomainGlobal)
	if huntState == cms.HuntStateFinished {
		wtrack.AccumulateToDiff(s, cms.TrackingTypeHuntComplete, 1, 0, 0, trackDiff)
	}

	dbHunt := &wdb.FHuntToMove{
		UserId:           s.UserId(),
		CurrentStageNo:   next.No,
		CurrentStageSeed: myHunt.CurrentStageRng.State(),
		RemainTimeInSec:  remainTimeInSec,
		HuntState:        huntState,
		TrackDiff:        trackDiff,
	}

	if err := wdb.MoveToHuntStage(dbHunt); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	myHunt.CurrentStageRow = next
	myHunt.CurrentStageTime = timeop.UnixSecNow()
	myHunt.RemainTimeInSec = remainTimeInSec
	myHunt.HuntState = dbHunt.HuntState

	sYard := wmon.SpawnForStageByHunt(myHunt, s.Store().User, s.Store().Inven)
	if sYard.Err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, sYard.Err)
		return
	}
	myHunt.CurrentStageSpawns = sYard.SpawnWaves
	wtrack.ApplyTrackDiff(s, trackDiff)

	wpvp.SaveClientCombatPower(s, packet.GirlCombatPower, packet.LordCombatPower)

	out := &l2c.FHuntLose{
		StageNo:       myHunt.CurrentStageRow.No,
		StageUs:       cms.FI64Id(myHunt.CurrentStageTime.Unix()),
		SpawnWaves:    sYard.SpawnWaves,
		RemainTimeSec: remainTimeInSec,
		HuntState:     myHunt.HuntState,
		TrackDiff:     genv.ToProtoTrackDiff(trackDiff),
	}

	rtutil.Log(c,
		zapper.Int("CurrentStageNo", int(myHunt.CurrentStageRow.No)),
		zapper.Int("RemainTimeSec", int(myHunt.RemainTimeInSec)),
		zapper.String("HuntState", myHunt.HuntState.String()),
		s.Store().User.ClientCombatPowerLogField(),
	)

	c.JSON(http.StatusOK, out)
}
*/
