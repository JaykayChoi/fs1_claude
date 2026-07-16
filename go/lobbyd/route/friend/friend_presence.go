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

// handlePresence is the lightweight refresh of friend_list's Friends slice only — the client polls
// it to update online status / last-login without re-pulling the request lists. Same query as
// LoadFriends (the Online flag is the v1 last_login-vs-last_logout heuristic; see scanFriendSummary).
func handlePresence(c *gin.Context) {
	packet := &c2l.FFriendPresence{}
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

	c.JSON(http.StatusOK, &l2c.FFriendPresence{Friends: buildFriendSummaries(friends)})
}
