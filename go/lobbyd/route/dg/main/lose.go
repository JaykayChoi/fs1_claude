package dg_main

/*
import (
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/route/rtutil"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"
	"time"

	"github.com/gin-gonic/gin"
)

func handleLose(c *gin.Context) {
	packet := &c2l.FDgLoseMain{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	// 패킷의 인자 유효성 검사
	mainCatNo := packet.MainCatNo
	s, dgMain := validateDgMainProgress(c, mainCatNo)
	if s == nil {
		return
	}

	rtutil.Log(c, zapper.Int("MainCatNo", int(packet.MainCatNo)), zapper.Int("StageNo", int(packet.StageNo)), zapper.Int("WaveNo", int(packet.WaveNo)))

	// 패킷 인자 유효성 검증
	if dgMain.CurrentStageRow == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidParamIgnored)
		return
	}
	if dgMain.CurrentStageRow.No != packet.StageNo {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	// 처음부터 시작
	dgMain.ClearStage()
	dgMain.StartTime = time.Time{}

	out := &l2c.FDgLoseMain{
		MainCatNo: dgMain.MainCategoryRow.No,
		StageNo:   cms.DgStageNoInvalid,
		StageUs:   cms.FI64Id(dgMain.StartTime.Unix()),
	}

	c.JSON(http.StatusOK, out)
}
*/
