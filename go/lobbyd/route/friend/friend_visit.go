package friend

import (
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/wfacility"
	"fs1/lobbyd/world/wfleet"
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

	// LoadUserSummary also returns the owner's homestead_expansion_count so the visitor scene renders
	// the friend's map at their real owned-area size (threaded onto FFriendVisit, not the shared summary).
	owner, expansionCount, err := wdb.LoadUserSummary(self, target, serverId)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}

	facilities, err := wdb.LoadFacility(target)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}

	// The friend's facilities load with AssignedCrewNo = 0 — that column is DERIVED from the crews
	// map, not stored (wdb.LoadFacility does not scan it). Derive it from the friend's crews (exactly
	// as facility/status does for the owner) so the visitor scene can tell which facilities are
	// PRODUCING: the client's IsProducing predicate requires a non-zero AssignedCrewNo, so without
	// this a producing 밭/제분소 renders idle — no crops, no smoke. A crew-load error degrades to
	// "no derive" (facilities shown idle) rather than failing the whole visit — the friend's
	// homestead is still fully visitable.
	if crews, crewErr := wdb.LoadCrew(target); crewErr == nil {
		wfacility.DeriveAssignedCrew(facilities, crews)
	} else {
		// Degrade (facilities render idle) rather than fail the visit, but log: a transient DB error
		// here silently makes a producing friend's homestead look idle, which is otherwise unobservable.
		zapper.Warn("friend_visit: LoadCrew failed — AssignedCrewNo not derived, facilities shown idle",
			"Target", int(target), "Err", crewErr)
	}

	c.JSON(http.StatusOK, &l2c.FFriendVisit{
		Owner:                   owner,
		Facilities:              wfacility.ToProtoFacilities(facilities),
		HomesteadExpansionCount: expansionCount,
		FleetDockedAtHome:       friendFleetDockedAtHome(target),
	})
}

// friendFleetDockedAtHome reports whether `target`'s FirstFleet is parked at their homestead
// dock — the read-only visitor-scene flag that decides whether the friend's dock renders a
// docked ship (HomesteadShipArrivalBinder's visitor path). It resolves the FirstFleet exactly as
// wfleet.FirstFleet does — the fleet keyed by the FIRST CMS default-fleet No, NOT map index 0 —
// against the freshly loaded persisted collection, then reuses the shared wfleet.IsFleetDockedAtPort
// predicate the buy gate applies (stationary + within the port-enter tile radius).
//
// EVERY failure degrades to false (dock renders empty), NEVER to a visit failure: a fleet-load
// error, an empty DefaultFleetArr, a missing homestead port row, or an unseeded first fleet all
// mean "we can't prove the friend is docked", so the safe read-only default is "no ship". A DB
// error here in particular must not fail the whole visit — the friend's homestead is still fully
// visitable, just shown with an empty dock.
func friendFleetDockedAtHome(target cms.FUserId) bool {
	fleet, err := wdb.LoadFleet(target)
	if err != nil {
		// Degrade to "dock empty" rather than fail the visit, but log — a transient DB error should
		// not silently hide a docked ship with no observability.
		zapper.Warn("friend_visit: LoadFleet failed — friend dock shown empty",
			"Target", int(target), "Err", err)
		return false
	}
	if fleet == nil {
		return false
	}
	if len(cms.DefaultFleetArr) == 0 {
		return false
	}
	// wdb.LoadFleet keys every row into MapByIdx by its fleet Idx (auth/defaults seeds Idx = df.No),
	// so the FirstFleet is MapByIdx[DefaultFleetArr[0].No] — mirroring wfleet.FirstFleet.
	firstFleet := fleet.MapByIdx[cms.DefaultFleetArr[0].No]
	if firstFleet == nil {
		return false
	}
	port, ok := cms.Port[cms.PortNoHomestead]
	if !ok {
		return false
	}
	return wfleet.IsFleetDockedAtPort(firstFleet, port)
}
