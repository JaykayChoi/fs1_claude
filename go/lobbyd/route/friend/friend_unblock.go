package friend

import (
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

// handleUnblock removes a block self→target. Idempotent — unblocking a user who was not blocked is
// a harmless no-op (SaveFriendUnblock uses a don't-care DELETE), so there is no not-blocked reject.
// Response is empty; the client re-reads via list.
func handleUnblock(c *gin.Context) {
	packet := &c2l.FFriendUnblock{}
	if !bindFriend(c, packet) {
		return
	}

	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	if err := wdb.SaveFriendUnblock(s.UserId(), packet.UserId); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}

	c.JSON(http.StatusOK, &l2c.FFriendUnblock{})
}
