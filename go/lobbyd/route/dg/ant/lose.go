package dg_ant

import (
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/route/rtutil"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

func handleLose(c *gin.Context) {
	packet := &c2l.FDgLoseAnt{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	antPackNo := packet.AntPackNo
	s, ant := validateAntProgress(c, antPackNo)
	if s == nil {
		return
	}

	rtutil.Log(c, zapper.Int("AntPackNo", int(packet.AntPackNo)), zapper.Int("StageNo", int(packet.StageNo)), zapper.Int("WaveNo", int(packet.WaveNo)))

	// 패킷 인자 유효성 검증
	if ant.CurrentStageRow == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}
	if ant.CurrentStageRow.No != packet.StageNo {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	// 보상퀘스트와 시작시간과 완료 시간을 클리어 한다.
	ant.Reset()

	out := &l2c.FDgLoseAnt{
		AntPackNo: antPackNo,
		StageNo:   ant.CurrentStageRow.No,
		StageUs:   cms.FI64Id(ant.StartTime.Unix()),
	}

	c.JSON(http.StatusOK, out)
}
