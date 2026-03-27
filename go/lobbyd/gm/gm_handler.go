package gm

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fs1/common/zapper"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/session"
	"fs1/lobbyd/social/ranking"
	"fs1/lobbyd/subsys/notifier"
	"fs1/proto/g2l"
	"fs1/proto/l2g"
	"net/http"

	"github.com/gin-gonic/gin"
)

func handleGetBlockExceptGm(c *gin.Context) {
	packet := &g2l.FGetBlockExceptGm{}
	if err := c.ShouldBindJSON(packet); err != nil {
		return
	}

	out := &l2g.FGetBlockExceptGm{
		Enable: gconf.BlockExceptGm.Load(),
	}
	c.JSON(http.StatusOK, out)
}

func handleClearBlockExceptGm(c *gin.Context) {
	packet := &g2l.FClearBlockExceptGm{}
	if err := c.ShouldBindJSON(packet); err != nil {
		return
	}

	gconf.BlockExceptGm.Store(false)

	out := &l2g.FClearBlockExceptGm{}
	c.JSON(http.StatusOK, out)
}

// aws lambda와 gmtool에서 보내온다.
func handleKickoutAccount(c *gin.Context) {
	packet := &g2l.FKickoutAccount{}
	if err := c.ShouldBindJSON(packet); err != nil {
		// 서버 로그에 오류 기록
		zapper.Error("Kickout Bind Failed",
			"Error", err.Error(),
			"RemoteAddr", c.Request.RemoteAddr)

		// 클라이언트(Lambda)에게 400 Bad Request와 실패 원인을 반환
		c.JSON(http.StatusBadRequest, gin.H{"error": "Invalid request format", "details": err.Error()})
		return
	}

	kickedOut := true
	if err := session.Kickout(packet.AccountId, session.LogoutReasonGm); err != nil {
		kickedOut = false
	}

	session.RemoveCache(packet.AccountId)

	out := &l2g.FKickoutAccount{
		AccountId: packet.AccountId,
		KickedOut: kickedOut,
	}
	c.JSON(http.StatusOK, out)
}

func handlePunishRanking(c *gin.Context) {
	packet := &g2l.FPunishRanking{}
	if err := c.ShouldBindJSON(packet); err != nil {
		return
	}

	results := ranking.GmPunishAll(packet.UserId, packet.ServerId)

	out := &l2g.FPunishRanking{
		UserId:   packet.UserId,
		ServerId: packet.ServerId,
		Results:  results,
	}

	c.JSON(http.StatusOK, out)
}

func handleSystemGmMsg(c *gin.Context) {
	packet := &g2l.FSystemGmMsg{}
	if err := c.ShouldBindJSON(packet); err != nil {
		return
	}

	if err := notifier.SendGmBroadcasting(packet.L10NMsg); err != nil {
		return
	}

	out := &l2g.FSystemGmMsg{}
	c.JSON(http.StatusOK, out)
}
*/
