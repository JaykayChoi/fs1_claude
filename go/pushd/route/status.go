package route

import (
	"fs1/lobbyd/route/rtutil"
	"fs1/proto/c2p"
	"fs1/proto/p2c"
	"fs1/pushd/gconf"
	"fs1/pushd/hub"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

// handleStatus — pushd session initialization. Marks the session as
// connected and returns the fetch poll interval + channel list. Called
// once after register before the client enters the fetch loop.
func handleStatus(c *gin.Context) {
	packet := &c2p.FStatus{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := hub.Default(c)

	s.OnConnected()

	out := &p2c.FStatus{
		FetchIntervalInSec: int32(gconf.ChatSvcConfig.FetchIntervalInSec),
		Channels:           s.Store.Channels.ToProto(),
	}

	c.JSON(http.StatusOK, out)
}
