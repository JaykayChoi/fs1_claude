package dg_event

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
	packet := &c2l.FDgLoseEvent{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	// 패킷의 인자 유효성 검사
	evtTemplPackNo := packet.EvtTemplPackNo
	evtCatNo := packet.EvtCatNo
	s, evt, _ := validateDgEventProgress(c, evtTemplPackNo, evtCatNo)
	if s == nil {
		return
	}

	rtutil.Log(c, zapper.Int("EvtCatNo", int(packet.EvtCatNo)), zapper.Int("StageNo", int(packet.StageNo)), zapper.Int("WaveNo", int(packet.WaveNo)))

	// 패킷 인자 유효성 검증
	if evt.CurrentStageRow == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}
	if evt.CurrentStageRow.No != packet.StageNo {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	// 시작시간과 완료 시간을 클리어 한다.
	evt.ClearStage()
	evt.StartTime = time.Time{}

	out := &l2c.FDgLoseEvent{
		EvtTemplPackNo: evt.EvtTemplPackRow.No,
		EvtCatNo:       evt.EvtCategoryRow.No,
		StageNo:        cms.DgStageNoInvalid,
		StageUs:        cms.FI64Id(evt.StartTime.Unix()),
	}

	c.JSON(http.StatusOK, out)
}
*/
