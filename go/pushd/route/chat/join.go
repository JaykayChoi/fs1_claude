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

func handleJoin(c *gin.Context) {
	packet := &c2p.FJoin{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := hub.Default(c)

	channel, _, err := hub.AddUserIntoChannel(packet.ChanId, s)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodePushdError, err)
		return
	}

	out := &p2c.FJoin{
		Channel: channel.FChatChannel,
	}
	c.JSON(http.StatusOK, out)
}
