package chat

import (
	"fs1/lobbyd/route/rtutil"
	"fs1/proto/c2p"
	"fs1/proto/p2c"
	"fs1/pushd/hub"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

func handleLeave(c *gin.Context) {
	packet := &c2p.FLeave{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := hub.Default(c)

	if err := hub.RemoveUserFromDynamicBidirectionalChannel(packet.ChanId, s); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodePushdError, err)
		return
	}

	out := &p2c.FLeave{
		ChanId: packet.ChanId,
	}
	c.JSON(http.StatusOK, out)
}
