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

// handleGuestbookDelete removes one guestbook entry. The caller must be EITHER the book's owner
// (moderates their own book) OR the entry's author (retracts their own message).
//
// Validation order (the localbackend twin mirrors this order + reject code):
//  1. entry does not exist                          → CodeGuestbookNotAuthorized
//  2. caller is neither the owner nor the author     → CodeGuestbookNotAuthorized
//
// A missing entry maps to the SAME code as a permission failure so a probe cannot distinguish
// "gone" from "not yours", leaking no existence. The reload uses the entry's own owner (authoritative
// over packet.OwnerUserId). Response is the reloaded newest-first entries for that owner.
func handleGuestbookDelete(c *gin.Context) {
	packet := &c2l.FGuestbookDelete{}
	if !bindFriend(c, packet) {
		return
	}

	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	self := s.UserId()

	owner, author, found, err := wdb.LoadGuestbookEntryParties(packet.EntryId)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}
	// 1 + 2: missing entry OR caller is neither owner nor author → same not-authorized toast.
	if !found || (owner != self && author != self) {
		rtutil.JsonSerr(c, serr.CodeGuestbookNotAuthorized)
		return
	}

	if err := wdb.SaveGuestbookDelete(packet.EntryId); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}

	entries, err := wdb.LoadGuestbook(owner, s.ServerId())
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}

	c.JSON(http.StatusOK, &l2c.FGuestbookDelete{
		Entries: buildGuestbookEntries(entries),
	})
}
