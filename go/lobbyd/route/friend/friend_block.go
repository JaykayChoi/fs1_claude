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

// handleBlock blocks a user and severs any existing relationship in one atomic tx.
//
// Validation order (the localbackend twin MUST mirror this exact order + reject code):
//  1. target == self → CodeFriendSelf
//
// Then SaveFriendBlock: INSERT IGNORE the block (idempotent on re-block) AND remove any friendship
// (both rows) AND any pending request in both directions — one tx, ascending friends(26) →
// friend_requests(27) → friend_blocks(28). Response is empty; the client re-reads via list.
func handleBlock(c *gin.Context) {
	packet := &c2l.FFriendBlock{}
	if !bindFriend(c, packet) {
		return
	}

	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	self := s.UserId()
	target := packet.UserId

	if target == self {
		rtutil.JsonSerr(c, serr.CodeFriendSelf)
		return
	}

	if err := wdb.SaveFriendBlock(self, target, s.ServerId()); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}

	c.JSON(http.StatusOK, &l2c.FFriendBlock{})
}
