package friend

import (
	"fs1/cms"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

// handleSearch returns same-server users whose nickname contains the search text (case-insensitive
// substring), excluding self and anyone blocked in either direction. Bounded by FriendRecommendCount
// (the same small cap the recommend list uses — a leading-wildcard LIKE cannot use an index, so the
// cap keeps the scan cheap). Plain read; result summaries carry Intimacy 0.
func handleSearch(c *gin.Context) {
	packet := &c2l.FFriendSearch{}
	if !bindFriend(c, packet) {
		return
	}

	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	found, err := wdb.SearchFriends(s.UserId(), s.ServerId(), packet.Text, int(cms.FriendRecommendCount))
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}

	c.JSON(http.StatusOK, &l2c.FFriendSearch{Friends: buildFriendSummaries(found)})
}
