package social

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/social/battlefield"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

func handleBattlefieldZoneStatus(c *gin.Context) {
	packet := &c2l.FSocialBattlefieldZoneStatus{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	if err := battlefield.CheckDailyReset(); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	// 해당 구역 자리 만료 확인
	cId := s.Store().User.RegServer.ClusterId
	if err := battlefield.CheckExpiredZoneSpots(cId, packet.BattlefieldZoneNo); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	spots, err := battlefield.GetSpots(cId, packet.BattlefieldZoneNo)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	// resp
	out := &l2c.FSocialBattlefieldZoneStatus{
		Spots: spots,
	}

	c.JSON(http.StatusOK, out)
}
*/
