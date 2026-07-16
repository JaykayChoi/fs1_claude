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

// handleRecommend returns up to FriendRecommendCount suggested friends on the caller's server,
// within ±FriendRecommendLevelRange of the caller's level, newest-login first. Existing friends,
// either-direction pending requests, either-direction blocks, and users with no nickname are all
// excluded by the wdb query. Plain read — no mutation, no store mirror.
//
// The level band compares against the caller's users.level shadow (LoadUserLevel), the same column
// the candidates are filtered on, so the band is symmetric and index-friendly (idx_users_recommend).
func handleRecommend(c *gin.Context) {
	packet := &c2l.FFriendRecommend{}
	if !bindFriend(c, packet) {
		return
	}

	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	level, err := wdb.LoadUserLevel(s.UserId())
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}

	found, err := wdb.RecommendFriends(s.UserId(), s.ServerId(), level)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}

	c.JSON(http.StatusOK, &l2c.FFriendRecommend{Friends: buildFriendSummaries(found)})
}
