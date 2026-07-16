package friend

import (
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/wfacility"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

// handleVisit serves friend/visit: a READ-ONLY snapshot of another user's homestead — the owner's
// FriendSummary header plus their facility placement. It is the container/entry point Phase 5's
// guestbook and a later help phase render inside; it needs no live session for the target (it reads
// the persisted DB, so an OFFLINE target is fully visitable).
//
// Visiting is NOT gated on friendship — any non-blocked same-server user's homestead is visitable
// (matching guestbook's "anyone who can visit"); the block is the only relationship gate.
//
// Validation order (the localbackend twin mirrors this order + reject code):
//  1. target not a user on the caller's server → CodeFriendTargetNotFound (cross-server / nonexistent
//     reads as not-found, leaking no cross-server existence — reuses the add-request existence gate)
//  2. blocked in either direction               → CodeFriendBlocked
//
// Then LoadUserSummary builds Owner (LEFT-join summary so a nickname-less target still returns;
// Intimacy is the self→target edge or 0) and LoadFacility → wfacility.ToProtoFacilities builds the
// read-only Facilities placement (ToProtoFacilities returns a non-nil slice, so an empty homestead
// serializes as `[]`, never null). HelpBoostExpireUnixSec stays 0 this phase (a later help phase
// wires the boost read). No settlement, no mutation — a visit only reads.
func handleVisit(c *gin.Context) {
	packet := &c2l.FFriendVisit{}
	if !bindFriend(c, packet) {
		return
	}

	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	self := s.UserId()
	target := packet.UserId
	serverId := s.ServerId()

	// 1. target exists on the caller's server (same-server visibility).
	if exists, err := wdb.FriendTargetExists(target, serverId); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	} else if !exists {
		rtutil.JsonSerr(c, serr.CodeFriendTargetNotFound)
		return
	}

	// 2. blocked in either direction (a block hides the pair both ways). Not gated on friendship.
	if blocked, err := wdb.IsBlockedEitherDir(self, target); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	} else if blocked {
		rtutil.JsonSerr(c, serr.CodeFriendBlocked)
		return
	}

	owner, err := wdb.LoadUserSummary(self, target, serverId)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}

	facilities, err := wdb.LoadFacility(target)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}

	c.JSON(http.StatusOK, &l2c.FFriendVisit{
		Owner:      owner,
		Facilities: wfacility.ToProtoFacilities(facilities),
	})
}
