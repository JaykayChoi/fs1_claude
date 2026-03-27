package hunt

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
package hunt

import (
	"fmt"
	"fs1/cms"
	"fs1/common/timeop"
	"fs1/common/zapper"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/wmon"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

func handleResume(c *gin.Context) {
	packet := &c2l.FHuntResume{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := validateHuntInProgress(c, packet.StageNo)
	if s == nil {
		return
	}

	myHunt := s.Store().HuntContent.Hunt

	if myHunt.HuntState != cms.HuntStatePaused && myHunt.HuntState != cms.HuntStateStopped {
		err := fmt.Errorf("Hunt is not in paused or stopped.")
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	if !isResetCounterEqual(myHunt.ResetCounter) {
		rtutil.JsonSerr(c, serr.CodeHuntResetTime)
		return
	}

	if myHunt.RemainTimeInSec == 0 {
		rtutil.JsonSerr(c, serr.CodeHuntTimeout)
		return
	}

	if myHunt.CurrentStageRow == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidState)
		return
	}
	if myHunt.CurrentStageRow.No != packet.StageNo {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	if err := wdb.ResumeHunt(s.UserId()); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	myHunt.CurrentStageTime = timeop.UnixSecNow()
	myHunt.HuntState = cms.HuntStatePlaying

	if len(myHunt.CurrentStageSpawns) == 0 {
		yard := wmon.SpawnForStageByHunt(myHunt, s.Store().Hero, s.Store().Inven)
		if yard.Err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, yard.Err)
			return
		}
		myHunt.CurrentStageSpawns = yard.SpawnWaves
	}

	if len(myHunt.CurrentStageSpawns) == 0 {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral,
			fmt.Errorf("no spawn for hunt stage %d", myHunt.CurrentStageRow.No))
		return
	}

	out := &l2c.FHuntResume{
		StageNo:       myHunt.CurrentStageRow.No,
		StageUs:       cms.FI64Id(myHunt.CurrentStageTime.Unix()),
		SpawnWaves:    myHunt.CurrentStageSpawns,
		RemainTimeSec: myHunt.RemainTimeInSec,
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
