// Package friend implements the friend-graph route handlers — Phase 1 of the friend (친구) feature:
// recommend / search / list / presence (reads) and addRequest / respond / delete / block / unblock
// (mutations). One file per operation, mirroring route/guild. All handlers require an authenticated
// session (registered under the /secure group), call session.Default(c), and gate on
// rtutil.ValidateStoreComplete before touching the graph.
//
// Server scoping: the friend graph is per-world. Every cross-player query filters the caller's
// server_id (wdb/friend.go), so a user on another server is invisible — a cross-server target
// simply misses (CodeFriendTargetNotFound), leaking no cross-server existence (the same uwo trap
// route/guild guards).
//
// The graph itself carries no in-memory Store state (unlike inventory/facility): friendships live
// only in MySQL, so these handlers do NOT mirror into s.Store() after a mutation — they load →
// respond (reads) or validate → save → respond (mutations). The client re-reads via list/presence.
//
// Unexpected DB read/write errors map to serr.CodeUnavailable (the guild precedent — there is no
// CodeFriendLoadFailed / SaveFailed). Routine, recoverable rejections use the specific CodeFriend*
// toast codes (GO_RULE.md §Error Code Convention).
//
// Registered here: the nine graph endpoints plus the three guestbook (방명록) endpoints
// (guestbook/write, /delete, /list — Phase 5). Guestbook is cross-player and owner-scoped: any
// visitor writes on an owner's book (a most-recent-N ring buffer per owner, trimmed on write);
// the owner deletes any entry and an author deletes their own. Also registered: friend_visit — a
// READ-ONLY homestead snapshot (owner summary + facility placement) of any non-blocked same-server
// user, the container guestbook/help render inside. Also registered: friend_helpFacility — helping a
// friend's producing facility grants the helper a heart + GetItem progress, bumps 1:1 intimacy on
// both edges, and upserts a wall-clock boost window on the friend's facility (settled by the facility
// seams). profile_* remain a later phase and are intentionally NOT wired here.
//
// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalFriendBackend.cs — change both sides
package friend

import (
	"fs1/lobbyd/route/rtutil"
	"fs1/proto/co"
	"fs1/serr"

	"github.com/gin-gonic/gin"
)

// Route registers all Phase-1 friend API endpoints under the secure group. Requires an
// authenticated session — every handler calls session.Default(c).
func Route(secure *gin.RouterGroup) {
	secure.POST("/friend/recommend", handleRecommend)
	secure.POST("/friend/search", handleSearch)
	secure.POST("/friend/list", handleList)
	secure.POST("/friend/presence", handlePresence)
	secure.POST("/friend/addRequest", handleAddRequest)
	secure.POST("/friend/respond", handleRespond)
	secure.POST("/friend/delete", handleDelete)
	secure.POST("/friend/block", handleBlock)
	secure.POST("/friend/unblock", handleUnblock)
	secure.POST("/friend/visit", handleVisit)
	secure.POST("/friend/helpFacility", handleHelpFacility)

	// Guestbook (방명록) — Phase 5. write/delete mutate the owner's book; list reads it.
	secure.POST("/guestbook/write", handleGuestbookWrite)
	secure.POST("/guestbook/delete", handleGuestbookDelete)
	secure.POST("/guestbook/list", handleGuestbookList)
}

// bindFriend decodes the request body into packet and, on failure, emits CodeInvalidParam and
// returns false (the handler must return immediately). Centralizes the identical bind+reject
// boilerplate every friend handler opens with (a bindGuild mirror).
func bindFriend(c *gin.Context, packet any) bool {
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return false
	}
	return true
}

// buildFriendSummaries normalizes a wdb summary slice for the wire: a nil slice (no rows) becomes an
// empty, non-nil slice so the JSON field serializes as `[]` rather than `null` (mirrors how
// handleSearch in route/guild pre-sizes its slice with make). Pure shaping — no mapping is needed
// because wdb/friend.go already returns co.FFriendSummary directly.
func buildFriendSummaries(list []co.FFriendSummary) []co.FFriendSummary {
	if list == nil {
		return []co.FFriendSummary{}
	}
	return list
}

// buildGuestbookEntries normalizes a wdb guestbook slice for the wire: a nil slice (no rows)
// becomes an empty, non-nil slice so the JSON `Entries` field serializes as `[]` rather than
// `null`. Pure shaping — wdb/friend.go already returns co.FGuestbookEntry directly (a buildFriend
// Summaries mirror).
func buildGuestbookEntries(list []co.FGuestbookEntry) []co.FGuestbookEntry {
	if list == nil {
		return []co.FGuestbookEntry{}
	}
	return list
}
