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

// handleList returns the caller's full friend view: confirmed Friends (with per-edge Intimacy,
// Level/Online/Intro/ProfileImageNo), IncomingRequests (users who sent the caller a request), and
// OutgoingRequests (requests the caller sent). Three plain reads, all server-scoped.
func handleList(c *gin.Context) {
	packet := &c2l.FFriendList{}
	if !bindFriend(c, packet) {
		return
	}

	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	friends, err := wdb.LoadFriends(s.UserId(), s.ServerId())
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}
	incoming, err := wdb.LoadIncomingRequests(s.UserId(), s.ServerId())
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}
	outgoing, err := wdb.LoadOutgoingRequests(s.UserId(), s.ServerId())
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}

	c.JSON(http.StatusOK, &l2c.FFriendList{
		Friends:          buildFriendSummaries(friends),
		IncomingRequests: buildFriendSummaries(incoming),
		OutgoingRequests: buildFriendSummaries(outgoing),
	})
}
