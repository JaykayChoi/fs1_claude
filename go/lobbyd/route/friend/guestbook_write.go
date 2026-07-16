package friend

import (
	"errors"
	"fs1/cms"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/subsys/notifier"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/wfriend"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"
	"unicode/utf8"

	"github.com/gin-gonic/gin"
)

// handleGuestbookWrite writes a new entry on OwnerUserId's guestbook (방명록). Writing on your OWN
// book is allowed (owner == self falls through every gate: not blocked against yourself, and you
// exist on your own server). The entry is appended and the owner's book is ring-trimmed to the
// newest cms.GuestbookRingSize inside one tx.
//
// Validation order (the localbackend twin mirrors this order + reject code, EXCEPT it drops the
// forbidden-name gate — pushd is a Steam-excluded feature; see LocalFriendBackend):
//  1. blocked in either direction              → CodeFriendBlocked
//  2. empty text                               → CodeInvalidParam
//  3. rune length > GuestbookTextMaxLength      → CodeGuestbookTextTooLong
//  4. forbidden word (only when pushd enabled)  → CodeGuestbookTextForbidden
//  5. owner not a user on this server           → CodeFriendTargetNotFound
//
// Length is validated by RUNE count (utf8.RuneCountInString), not bytes, so a multibyte
// (Korean/emoji) message is capped at cms.GuestbookTextMaxLength CHARACTERS the way the player
// sees it. The entry_id is minted PRE-tx via wfriend.GenGuestbookId (globally-unique sqflake).
// Response is the reloaded newest-first entries.
func handleGuestbookWrite(c *gin.Context) {
	packet := &c2l.FGuestbookWrite{}
	if !bindFriend(c, packet) {
		return
	}

	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	self := s.UserId()
	owner := packet.OwnerUserId
	text := packet.Text

	// 1. blocked in either direction (a block hides the pair both ways). Self-write is never
	// blocked (no block against yourself), so writing on your own book passes here.
	if blocked, err := wdb.IsBlockedEitherDir(self, owner); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	} else if blocked {
		rtutil.JsonSerr(c, serr.CodeFriendBlocked)
		return
	}

	// 2. empty text — a malformed request (nothing to write).
	if len(text) == 0 {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	// 3. rune (not byte) length cap — a routine, player-correctable rejection (specific toast).
	if utf8.RuneCountInString(text) > int(cms.GuestbookTextMaxLength) {
		rtutil.JsonSerr(c, serr.CodeGuestbookTextTooLong)
		return
	}

	// 4. forbidden-word gate mirrors registerNickname / profile setIntro: only when pushd is
	// enabled. A forbidden message is a routine rejection with its own toast code.
	if gconf.IsPushdEnabled {
		err := notifier.CheckForbiddenName(text)
		if errors.Is(err, notifier.GErrForbiddenName) {
			rtutil.JsonSerr(c, serr.CodeGuestbookTextForbidden)
			return
		}
	}

	// 5. owner exists on the caller's server (cross-server / nonexistent → not found, leaking no
	// cross-server existence — reuses the friend add-request existence gate).
	if exists, err := wdb.FriendTargetExists(owner, s.ServerId()); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	} else if !exists {
		rtutil.JsonSerr(c, serr.CodeFriendTargetNotFound)
		return
	}

	// Mint the id PRE-tx (a rolled-back tx just wastes an id — gaps are harmless, like guild ids).
	entryId := wfriend.GenGuestbookId()
	if err := wdb.SaveGuestbookWrite(
		entryId, owner, self, s.ServerId(), text, int(cms.GuestbookRingSize)); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}

	entries, err := wdb.LoadGuestbook(owner, s.ServerId())
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}

	c.JSON(http.StatusOK, &l2c.FGuestbookWrite{
		Entries: buildGuestbookEntries(entries),
	})
}
