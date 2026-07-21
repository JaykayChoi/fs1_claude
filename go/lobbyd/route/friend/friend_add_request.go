package friend

import (
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/subsys/notifier"
	"fs1/lobbyd/wdb"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

// handleAddRequest sends a friend request to TargetUserId, with an implicit-accept fast path.
//
// Validation order (the localbackend twin MUST mirror this exact order + reject code):
//  1. target == self                       → CodeFriendSelf
//  2. target not a user on this server      → CodeFriendTargetNotFound
//  3. already friends                       → CodeFriendAlreadyFriend
//  4. either side blocked the other         → CodeFriendBlocked
//  5. caller friend count >= FriendMaxCount → CodeFriendMaxCount
//  6. caller outgoing pending >= max        → CodeFriendRequestPendingMax
//
// Then the resolution:
//   - a REVERSE pending request (target→self) already exists → treat as an ACCEPT: insert the two
//     symmetric friends rows + delete any request between the pair (SaveFriendAccept). This is the
//     "you both requested each other" convergence.
//   - else a forward request (self→target) already exists     → CodeFriendRequestExists
//   - else INSERT the new pending request (SaveFriendRequestInsert).
//
// The cap re-checks (5,6) are plain COUNTs before the tx — the accepted mild count-race of the
// FOR-UPDATE-less batch model (wdb/friend.go). Response is empty; the client re-reads via list.
func handleAddRequest(c *gin.Context) {
	packet := &c2l.FFriendAddRequest{}
	if !bindFriend(c, packet) {
		return
	}

	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	self := s.UserId()
	target := packet.TargetUserId

	// 1. self-target.
	if target == self {
		rtutil.JsonSerr(c, serr.CodeFriendSelf)
		return
	}

	// 2. target exists on the caller's server (cross-server / nonexistent → not found).
	if exists, err := wdb.FriendTargetExists(target, s.ServerId()); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	} else if !exists {
		rtutil.JsonSerr(c, serr.CodeFriendTargetNotFound)
		return
	}

	// 3. already friends.
	if already, err := wdb.AreFriends(self, target); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	} else if already {
		rtutil.JsonSerr(c, serr.CodeFriendAlreadyFriend)
		return
	}

	// 4. blocked in either direction.
	if blocked, err := wdb.IsBlockedEitherDir(self, target); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	} else if blocked {
		rtutil.JsonSerr(c, serr.CodeFriendBlocked)
		return
	}

	// 5. caller friend cap (re-checked pre-tx — mild count-race accepted).
	if cnt, err := wdb.CountFriends(self); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	} else if int32(cnt) >= cms.FriendMaxCount {
		rtutil.JsonSerr(c, serr.CodeFriendMaxCount)
		return
	}

	// 6. caller outgoing-pending cap.
	if cnt, err := wdb.CountOutgoingRequests(self); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	} else if int32(cnt) >= cms.FriendRequestPendingMax {
		rtutil.JsonSerr(c, serr.CodeFriendRequestPendingMax)
		return
	}

	// Reverse pending (target→self) → implicit accept: create the friendship, clear the requests.
	reverse, err := wdb.HasPendingRequest(target, self)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}
	if reverse {
		if err := wdb.SaveFriendAccept(self, target, s.ServerId()); err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
			return
		}
		c.JSON(http.StatusOK, &l2c.FFriendAddRequest{})
		return
	}

	// Forward request already sent → duplicate.
	forward, err := wdb.HasPendingRequest(self, target)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}
	if forward {
		rtutil.JsonSerr(c, serr.CodeFriendRequestExists)
		return
	}

	// New pending request.
	if err := wdb.SaveFriendRequestInsert(self, target, s.ServerId()); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}

	c.JSON(http.StatusOK, &l2c.FFriendAddRequest{})

	// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalFriendBackend.cs#PublishNewFriendRequestNotification — change both sides
	// pushd (online-only, best-effort, AFTER the response): notify the RECIPIENT (target) of the new
	// pending request so a live target client re-fetches friend/list and lights the friend red-dot —
	// the same mechanism NewMail uses for the mail red-dot. ONLY the new-pending-request branch pushes:
	// the reverse-pending ACCEPT branch above forms a friendship (there is no incoming request to show),
	// mirroring mail's "only a genuinely new item notifies the recipient" semantics. A send error is
	// logged, never returned (pushd is Steam-excluded; a push failure must not undo the saved request).
	if err := notifier.SendNewFriendRequestNotification(target); err != nil {
		zapper.Warn("friend_addRequest: SendNewFriendRequestNotification failed",
			"TargetUserId", int(target), "Error", err)
	}
}
