package hunt

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
package hunt

import (
	"fmt"
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/wdb"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

func handlePause(c *gin.Context) {
	packet := &c2l.FHuntPause{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := validateHuntInProgress(c, packet.StageNo)
	if s == nil {
		return
	}

	myHunt := s.Store().HuntContent.Hunt

	if myHunt.HuntState != cms.HuntStatePlaying {
		err := fmt.Errorf("Hunt is not in progress.")
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	if !isResetCounterEqual(myHunt.ResetCounter) {
		rtutil.JsonSerr(c, serr.CodeHuntResetTime)
		return
	}

	remainTimeInSec, errCode := checkExpired(myHunt, s)
	if errCode != serr.CodeNoError {
		rtutil.JsonSerr(c, errCode)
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

	if err := wdb.PauseHunt(s.UserId(), remainTimeInSec, cms.HuntStateStopped); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	myHunt.RemainTimeInSec = remainTimeInSec
	myHunt.HuntState = cms.HuntStateStopped

	out := &l2c.FHuntPause{
		RemainTimeSec: remainTimeInSec,
		HuntState:     myHunt.HuntState,
	}

	rtutil.Log(c,
		zapper.Int("RemainTimeSec", int(myHunt.RemainTimeInSec)),
		zapper.String("HuntState", myHunt.HuntState.String()),
	)

	c.JSON(http.StatusOK, out)
}
*/
