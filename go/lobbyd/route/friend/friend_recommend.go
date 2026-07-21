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
// newest-login first. The caller's level ±FriendRecommendLevelRange is a PREFERENCE, not a hard
// filter: wdb.RecommendFriends takes in-band candidates first and, if that pass does not fill
// FriendRecommendCount, backfills the shortfall with out-of-band candidates at ANY level — so a
// caller whose level is far from everyone else's still gets a full list. Existing friends,
// either-direction pending requests, either-direction blocks, and users with no nickname are all
// excluded by the wdb query. Plain read — no mutation, no store mirror.
//
// The level band compares against the caller's users.level shadow (LoadUserLevel), the same column
// the in-band pass filters on, so that pass is index-friendly (idx_users_recommend).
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
