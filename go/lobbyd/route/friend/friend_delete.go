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

// handleDelete removes a friendship (both symmetric rows).
//
// Validation order (the localbackend twin MUST mirror this exact order + reject code):
//  1. not friends → CodeFriendNotFound
//
// Then SaveFriendDelete drops both edges. Response is empty; the client re-reads via list.
func handleDelete(c *gin.Context) {
	packet := &c2l.FFriendDelete{}
	if !bindFriend(c, packet) {
		return
	}

	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	self := s.UserId()
	other := packet.UserId

	if friends, err := wdb.AreFriends(self, other); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	} else if !friends {
		rtutil.JsonSerr(c, serr.CodeFriendNotFound)
		return
	}

	if err := wdb.SaveFriendDelete(self, other); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}

	c.JSON(http.StatusOK, &l2c.FFriendDelete{})
}
