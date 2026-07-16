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

// handleRespond accepts or declines an incoming friend request. `UserId` in the packet is the
// REQUESTER (the one who sent self a request).
//
// Validation order (the localbackend twin MUST mirror this exact order + reject code):
//  1. no pending request requester→self               → CodeFriendRequestNotFound
//  2. (Accept only) either user's friend count >= max → CodeFriendMaxCount
//
// Accept → insert the two symmetric friends rows + delete the request (and any reverse)
// (SaveFriendAccept). Decline → delete the request only (SaveFriendDecline). Both caps are
// re-checked pre-tx (mild count-race accepted). Response is empty; the client re-reads via list.
func handleRespond(c *gin.Context) {
	packet := &c2l.FFriendRespond{}
	if !bindFriend(c, packet) {
		return
	}

	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	self := s.UserId()
	requester := packet.UserId

	// 1. the request must exist (requester → self).
	pending, err := wdb.HasPendingRequest(requester, self)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}
	if !pending {
		rtutil.JsonSerr(c, serr.CodeFriendRequestNotFound)
		return
	}

	if !packet.Accept {
		// Decline: drop the request, no friendship formed.
		if err := wdb.SaveFriendDecline(requester, self); err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
			return
		}
		c.JSON(http.StatusOK, &l2c.FFriendRespond{})
		return
	}

	// 2. Accept: BOTH users must be under the friend cap (each gains one edge).
	if cnt, err := wdb.CountFriends(self); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	} else if int32(cnt) >= cms.FriendMaxCount {
		rtutil.JsonSerr(c, serr.CodeFriendMaxCount)
		return
	}
	if cnt, err := wdb.CountFriends(requester); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	} else if int32(cnt) >= cms.FriendMaxCount {
		rtutil.JsonSerr(c, serr.CodeFriendMaxCount)
		return
	}

	if err := wdb.SaveFriendAccept(self, requester, s.ServerId()); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}

	c.JSON(http.StatusOK, &l2c.FFriendRespond{})
}
