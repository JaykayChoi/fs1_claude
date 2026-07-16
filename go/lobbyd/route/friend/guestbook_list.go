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

// handleGuestbookList reads an owner's guestbook, newest-first (capped at cms.GuestbookRingSize by
// the wdb query). Reading your OWN book is allowed (owner == self is never blocked against itself).
//
// Validation order (the localbackend twin mirrors this — though the localbackend has no block state,
// so its list is an unconditional read):
//  1. blocked in either direction → CodeFriendBlocked
//
// A plain read otherwise — no mutation. Response is the newest-first entries.
func handleGuestbookList(c *gin.Context) {
	packet := &c2l.FGuestbookList{}
	if !bindFriend(c, packet) {
		return
	}

	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	self := s.UserId()
	owner := packet.OwnerUserId

	if blocked, err := wdb.IsBlockedEitherDir(self, owner); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	} else if blocked {
		rtutil.JsonSerr(c, serr.CodeFriendBlocked)
		return
	}

	entries, err := wdb.LoadGuestbook(owner, s.ServerId())
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}

	c.JSON(http.StatusOK, &l2c.FGuestbookList{
		Entries: buildGuestbookEntries(entries),
	})
}
