package wdb

// Friend-graph persistence over three server_id-scoped tables (ONE shared MySQL across worlds;
// the world scope is a `server_id` COLUMN, not a per-world DB, so every cross-player query filters
// `WHERE … server_id = ?` / joins users on the same server):
//
//	friends          — the friendship edge, stored as TWO symmetric rows per pair (A→B and B→A),
//	                   PK(user_id, friend_user_id). `intimacy` is per-edge but bumped on both rows
//	                   together (later help phase), so the two rows stay equal. A delete removes
//	                   BOTH rows; a friend read only needs one direction (user_id = self).
//	friend_requests  — pending requests, PK(user_id, target_user_id): user_id = requester,
//	                   target_user_id = recipient. A resolved request is DELETEd (accept → friends,
//	                   decline → gone); `status` (0 = pending) is retained only for forward-compat.
//	                   idx_friend_requests_target serves the incoming-list / reverse-pending lookup.
//	friend_blocks    — full mutual block, PK(user_id, blocked_user_id): user_id = blocker. Every
//	                   exclusion query tests BOTH directions (a block hides the pair either way);
//	                   idx_friend_blocks_blocked serves the reverse-direction test.
//
// Concurrency contract — identical to wdb/guild.go / wdb/auction.go: FS1's batch/tx model
// (common/dbe) queues Modify statements only and CANNOT run a `SELECT … FOR UPDATE` inside a batch,
// and GO_RULE.md forbids FOR UPDATE here. So the caps (friend count, pending-request count) are
// re-checked by the HANDLER via the plain-COUNT reads below BEFORE it opens the tx — the accepted
// mild count-race that the FOR-UPDATE-less model implies everywhere — and each mutation's
// precondition is a conditional `WHERE` on the statement, so a lost race matches 0 rows and rolls
// the batch back. Reads are plain SELECTs (freshness, not row locks, is what the read APIs need)
// and map sql.ErrNoRows → (nil, nil) / (false, nil).
//
// RDB lock order (GO_RULE.md §RDB Locking Order — friends = 26, friend_requests = 27,
// friend_blocks = 28, appended after auction_sales = 25): every composite here acquires an
// ASCENDING subsequence of friends(26) → friend_requests(27) → friend_blocks(28). No composite
// touches users(5) — a friendship never writes the users row — so there is no users leg to order.

import (
	"database/sql"
	"errors"
	"fs1/cms"
	"fs1/common/dbe"
	"fs1/lobbyd/genv"
	"fs1/proto/co"
	"time"
)

// gFriendSummaryColumns is the shared SELECT list for every co.FFriendSummary read: the display
// fields come from users `u` (level + the two presence timestamps) and nicknames `n` (name +
// profile image + intro). scanFriendSummary consumes it in this exact order, followed by ONE more
// column — the intimacy expression, which each query supplies itself (a literal 0 for
// recommend/search/request lists, `f.intimacy` for the friends list). The nicknames JOIN is always
// INNER, which is also what excludes a candidate with no nickname row (recommend's "no nickname"
// exclusion is free — an unregistered user simply misses the join).
const gFriendSummaryColumns = `u.user_id, n.nickname, u.level, n.chat_profile_image_no, n.intro, u.last_login_dt, u.last_logout_dt`

// ---------------------------------------------------------------------------------------------
// Reads — plain SELECT, no lock.
// ---------------------------------------------------------------------------------------------

// LoadUserLevel reads a user's users.level shadow (the Exp-derived level mirror, GO_RULE Part D).
// The recommend band compares candidate users.level against the CALLER's users.level, so both
// sides come from the same column (index-friendly against idx_users_recommend). Returns
// sql.ErrNoRows as-is only if the user vanished (callers are always a live session, so it won't).
func LoadUserLevel(userId cms.FUserId) (int32, error) {
	var level int32
	if err := gDbe.QueryRow(`SELECT level FROM users WHERE user_id = ?`, userId).Scan(&level); err != nil {
		return 0, err
	}
	return level, nil
}

// buildRecommendQuery composes the recommend SELECT with a caller-supplied level clause. The in-band
// ("u.level BETWEEN ? AND ?") and out-of-band ("u.level NOT BETWEEN ? AND ?") variants take the SAME
// (low, high) args in the same position, so queryFriendSummaries gets an identical arg list for
// either pass. Shared by both: the exclusions (self via `<> self`, existing friends, an
// either-direction pending request, an either-direction block, and — via the INNER nicknames JOIN —
// users with no nickname row) and the newest-login order.
func buildRecommendQuery(levelClause string) string {
	return `
	SELECT ` + gFriendSummaryColumns + `, 0
	FROM users u JOIN nicknames n ON n.user_id = u.user_id
	WHERE u.server_id = ?
	  AND u.user_id <> ?
	  AND ` + levelClause + `
	  AND NOT EXISTS (SELECT 1 FROM friends f WHERE f.user_id = ? AND f.friend_user_id = u.user_id)
	  AND NOT EXISTS (SELECT 1 FROM friend_requests r
	                  WHERE (r.user_id = ? AND r.target_user_id = u.user_id)
	                     OR (r.user_id = u.user_id AND r.target_user_id = ?))
	  AND NOT EXISTS (SELECT 1 FROM friend_blocks b
	                  WHERE (b.user_id = ? AND b.blocked_user_id = u.user_id)
	                     OR (b.user_id = u.user_id AND b.blocked_user_id = ?))
	ORDER BY u.last_login_dt DESC
	LIMIT ?
	`
}

var (
	// Pass-1 query: candidates within ±FriendRecommendLevelRange of the caller's level (index-friendly
	// via idx_users_recommend(server_id, level, last_login_dt)).
	recommendInBandQuery = buildRecommendQuery("u.level BETWEEN ? AND ?")
	// Pass-2 (backfill) query: candidates at ANY level OUTSIDE the band — same exclusions. Disjoint
	// from the in-band set by the level predicate, so a row can never appear in both.
	recommendOutBandQuery = buildRecommendQuery("u.level NOT BETWEEN ? AND ?")
)

// RecommendFriends returns up to FriendRecommendCount same-server friend suggestions, newest-login
// first, with the level band as a PREFERENCE rather than a hard filter: it first takes candidates
// within ±FriendRecommendLevelRange of the caller's level, and if that pass does not fill the list,
// it backfills the shortfall with out-of-band candidates at ANY level (same exclusions). This keeps
// the recommendation LEVEL-RELEVANT when the population allows, but never returns a short/empty list
// merely because the caller's level is far from everyone else's (e.g. a high-level user among mostly
// new users). Excluded in BOTH passes via NOT EXISTS: existing friends, a pending request in EITHER
// direction, a block in EITHER direction; excluded via the INNER nicknames JOIN: users with no
// nickname row; excluded via `<> self`: the caller. Result summaries carry Intimacy 0.
func RecommendFriends(self cms.FUserId, serverId cms.FServerId, level int32) ([]co.FFriendSummary, error) {
	limit := int(cms.FriendRecommendCount)
	low := level - cms.FriendRecommendLevelRange
	high := level + cms.FriendRecommendLevelRange

	// Pass 1 — prefer the level band.
	inBand, err := queryFriendSummaries(recommendInBandQuery,
		serverId, self, low, high, self, self, self, self, self, limit)
	if err != nil {
		return nil, err
	}
	if len(inBand) >= limit {
		return inBand, nil
	}

	// Pass 2 — the band did not fill the list; top up the remainder regardless of level. The
	// out-of-band predicate makes the two result sets disjoint, so appending needs no dedup.
	outBand, err := queryFriendSummaries(recommendOutBandQuery,
		serverId, self, low, high, self, self, self, self, self, limit-len(inBand))
	if err != nil {
		return nil, err
	}
	return append(inBand, outBand...), nil
}

// SearchFriends returns up to `limit` same-server users whose nickname CONTAINS `text`
// (case-insensitive substring — the column's ci collation; the user text's LIKE metacharacters are
// escaped so they match literally). Excludes self and any user blocked in EITHER direction. A
// leading-wildcard LIKE cannot use an index, but the server_id filter + small cap keep the scan
// bounded (mirrors SearchGuilds). Result summaries carry Intimacy 0.
func SearchFriends(self cms.FUserId, serverId cms.FServerId, text string, limit int) ([]co.FFriendSummary, error) {
	const query = `
	SELECT ` + gFriendSummaryColumns + `, 0
	FROM users u JOIN nicknames n ON n.user_id = u.user_id
	WHERE u.server_id = ?
	  AND u.user_id <> ?
	  AND n.nickname LIKE ?
	  AND NOT EXISTS (SELECT 1 FROM friend_blocks b
	                  WHERE (b.user_id = ? AND b.blocked_user_id = u.user_id)
	                     OR (b.user_id = u.user_id AND b.blocked_user_id = ?))
	LIMIT ?
	`
	pattern := "%" + escapeLikePattern(text) + "%"
	return queryFriendSummaries(query, serverId, self, pattern, self, self, limit)
}

// LoadFriends returns the caller's confirmed friends (one row per friendship — the self→friend
// direction), ordered by nickname, with the per-edge Intimacy carried from the friends row. This
// is both friend_list's Friends slice and the whole of friend_presence.
func LoadFriends(self cms.FUserId, serverId cms.FServerId) ([]co.FFriendSummary, error) {
	const query = `
	SELECT ` + gFriendSummaryColumns + `, f.intimacy
	FROM friends f
	JOIN users u ON u.user_id = f.friend_user_id
	JOIN nicknames n ON n.user_id = f.friend_user_id
	WHERE f.user_id = ? AND f.server_id = ?
	ORDER BY n.nickname
	`
	return queryFriendSummaries(query, self, serverId)
}

// LoadIncomingRequests returns the users who have a pending request TARGETING the caller
// (friend_requests.target_user_id = self) — the "wants to be your friend" inbox — newest first.
// Intimacy 0 (not yet friends).
func LoadIncomingRequests(self cms.FUserId, serverId cms.FServerId) ([]co.FFriendSummary, error) {
	const query = `
	SELECT ` + gFriendSummaryColumns + `, 0
	FROM friend_requests r
	JOIN users u ON u.user_id = r.user_id
	JOIN nicknames n ON n.user_id = r.user_id
	WHERE r.target_user_id = ? AND r.server_id = ?
	ORDER BY r.created_dt DESC
	`
	return queryFriendSummaries(query, self, serverId)
}

// LoadOutgoingRequests returns the users the caller has a pending request TO
// (friend_requests.user_id = self) — the "requests you sent" list — newest first. Intimacy 0.
func LoadOutgoingRequests(self cms.FUserId, serverId cms.FServerId) ([]co.FFriendSummary, error) {
	const query = `
	SELECT ` + gFriendSummaryColumns + `, 0
	FROM friend_requests r
	JOIN users u ON u.user_id = r.target_user_id
	JOIN nicknames n ON n.user_id = r.target_user_id
	WHERE r.user_id = ? AND r.server_id = ?
	ORDER BY r.created_dt DESC
	`
	return queryFriendSummaries(query, self, serverId)
}

// LoadUserSummary reads ONE user's co.FFriendSummary — the friend/visit owner header. Unlike the
// INNER-join list reads it LEFT JOINs nicknames and COALESCEs the three nickname columns (name → '',
// profile image → 0, intro → ''), so a target that exists but has no nickname row still returns
// instead of being dropped. Intimacy is the self→target per-edge value via a LEFT JOIN friends (0
// when the edge does not exist — visiting a non-friend is allowed, so the join is optional). Reuses
// scanFriendSummary, so Online/LastLoginUnixSec follow the same presence heuristic as every other
// summary read; the SELECT column order matches gFriendSummaryColumns(+intimacy) exactly. Caller
// pre-validates existence via FriendTargetExists, so sql.ErrNoRows here is an unexpected race → the
// error propagates (handler maps it to CodeUnavailable).
//
// Returns the owner's homestead_expansion_count as a SECOND value (visit-only): the visitor scene
// renders the friend's map at their real owned-area size, so the handler threads this onto
// l2c.FFriendVisit. It is NOT hung on the shared co.FFriendSummary (that type serves
// list/recommend/search/presence, where expansion count is irrelevant). Callers that only need the
// summary discard it (`_`).
func LoadUserSummary(self, targetId cms.FUserId, serverId cms.FServerId) (co.FFriendSummary, int32, error) {
	const query = `
	SELECT u.user_id, COALESCE(n.nickname, ''), u.level, COALESCE(n.chat_profile_image_no, 0),
	       COALESCE(n.intro, ''), u.last_login_dt, u.last_logout_dt, COALESCE(f.intimacy, 0),
	       u.homestead_expansion_count
	FROM users u
	LEFT JOIN nicknames n ON n.user_id = u.user_id
	LEFT JOIN friends f ON f.user_id = ? AND f.friend_user_id = u.user_id
	WHERE u.user_id = ? AND u.server_id = ?
	`
	// Custom 9-column scan (NOT scanFriendSummary, the shared 8-column reader used by every other
	// summary read): the visit path additionally needs homestead_expansion_count. The presence
	// heuristic below mirrors scanFriendSummary exactly — keep the two in sync if that heuristic
	// changes (Online == last_login later than last_logout; NULL logout → online).
	var s co.FFriendSummary
	var lastLogin time.Time
	var lastLogout sql.NullTime
	var expansionCount int32
	if err := gDbe.QueryRow(query, self, targetId, serverId).Scan(
		&s.UserId, &s.Name, &s.Level, &s.ProfileImageNo, &s.Intro,
		&lastLogin, &lastLogout, &s.Intimacy, &expansionCount,
	); err != nil {
		return co.FFriendSummary{}, 0, err
	}
	s.LastLoginUnixSec = lastLogin.Unix()
	s.Online = lastLogin.After(dbe.ToTime(&lastLogout))
	return s, expansionCount, nil
}

// FriendTargetExists reports whether `targetId` is a real user on `serverId` (the add-request
// existence + same-server visibility gate; a cross-server or nonexistent target reads as false,
// leaking no cross-server existence — the caller maps false to CodeFriendTargetNotFound).
func FriendTargetExists(targetId cms.FUserId, serverId cms.FServerId) (bool, error) {
	return existsScalar(`SELECT 1 FROM users WHERE user_id = ? AND server_id = ? LIMIT 1`,
		targetId, serverId)
}

// AreFriends reports whether the self→other friendship edge exists (one direction suffices — the
// two rows are written/deleted together).
func AreFriends(self, other cms.FUserId) (bool, error) {
	return existsScalar(
		`SELECT 1 FROM friends WHERE user_id = ? AND friend_user_id = ? LIMIT 1`, self, other)
}

// IsBlockedEitherDir reports whether EITHER user has blocked the other (a block hides the pair in
// both directions).
func IsBlockedEitherDir(self, other cms.FUserId) (bool, error) {
	return existsScalar(
		`SELECT 1 FROM friend_blocks
		 WHERE (user_id = ? AND blocked_user_id = ?) OR (user_id = ? AND blocked_user_id = ?)
		 LIMIT 1`,
		self, other, other, self)
}

// HasPendingRequest reports whether a pending request from→to exists (direction-specific: the
// add-request flow tests both the reverse (target→self, an implicit accept) and the forward
// (self→target, a duplicate) separately).
func HasPendingRequest(from, to cms.FUserId) (bool, error) {
	return existsScalar(
		`SELECT 1 FROM friend_requests WHERE user_id = ? AND target_user_id = ? LIMIT 1`, from, to)
}

// CountFriends returns a user's current friend count (for the FriendMaxCount cap re-check).
func CountFriends(userId cms.FUserId) (int, error) {
	return countFriendScalar(`SELECT COUNT(*) FROM friends WHERE user_id = ?`, userId)
}

// CountOutgoingRequests returns a user's pending sent-request count (for the FriendRequestPendingMax
// cap re-check).
func CountOutgoingRequests(userId cms.FUserId) (int, error) {
	return countFriendScalar(`SELECT COUNT(*) FROM friend_requests WHERE user_id = ?`, userId)
}

// ---------------------------------------------------------------------------------------------
// Tx composites — each acquires an ASCENDING subsequence of friends(26) → friend_requests(27) →
// friend_blocks(28). created_dt / intimacy / status all rely on their column DEFAULTs.
// ---------------------------------------------------------------------------------------------

// SaveFriendRequestInsert records a new pending request self→target. Single table:
// friend_requests(27, INSERT). ModifySingle so a PK(user_id, target_user_id) collision — a
// duplicate the handler's pre-check missed in a race — fails the batch as a backstop.
func SaveFriendRequestInsert(self, target cms.FUserId, serverId cms.FServerId) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	batch.ModifySingle(
		`INSERT INTO friend_requests (user_id, target_user_id, server_id) VALUES (?, ?, ?)`,
		self, target, serverId,
	)

	return batch.End()
}

// SaveFriendAccept turns a pending request into a friendship. Lock order:
// friends(26, INSERT both symmetric rows) → friend_requests(27, DELETE any request between the two
// in EITHER direction). Used by BOTH the add-request implicit-accept path (a reverse request
// already existed) and friend_respond's accept. The two friends rows are one ModifyN(2) INSERT; the
// request DELETE is Modify (0-or-more — the reverse direction may or may not exist).
func SaveFriendAccept(self, other cms.FUserId, serverId cms.FServerId) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	// friends(26) — the two symmetric edges (A→B, B→A). intimacy/created_dt from column DEFAULTs.
	batch.ModifyN(2,
		`INSERT INTO friends (user_id, friend_user_id, server_id) VALUES (?, ?, ?), (?, ?, ?)`,
		self, other, serverId, other, self, serverId,
	)
	// friend_requests(27) — clear the request both ways (the accepted one + any mirror request).
	batch.Modify(
		`DELETE FROM friend_requests
		 WHERE (user_id = ? AND target_user_id = ?) OR (user_id = ? AND target_user_id = ?)`,
		self, other, other, self,
	)

	return batch.End()
}

// SaveFriendDecline removes one pending request requester→self without creating a friendship.
// Single table: friend_requests(27, DELETE). ModifySingle so a stale decline (request already gone)
// fails rather than silently no-ops; the handler pre-validates the request exists.
func SaveFriendDecline(requester, self cms.FUserId) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	batch.ModifySingle(
		`DELETE FROM friend_requests WHERE user_id = ? AND target_user_id = ?`, requester, self)

	return batch.End()
}

// SaveFriendDelete removes a friendship, both symmetric rows. Single table: friends(26, DELETE).
// Modify (0-or-more): the handler pre-checks the friendship exists, but a concurrent delete may
// have already removed one/both rows, so the count is not guarded.
func SaveFriendDelete(self, other cms.FUserId) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	batch.Modify(
		`DELETE FROM friends
		 WHERE (user_id = ? AND friend_user_id = ?) OR (user_id = ? AND friend_user_id = ?)`,
		self, other, other, self,
	)

	return batch.End()
}

// SaveFriendBlock blocks `target` for `self` and severs any prior relationship in ONE tx. Lock
// order (ascending): friends(26, DELETE both edges) → friend_requests(27, DELETE both directions) →
// friend_blocks(28, INSERT IGNORE). The block INSERT is `INSERT IGNORE` + Modify so a re-block
// (row already present) is an idempotent no-op instead of a PK error. The two DELETEs are Modify
// (there may be no friendship / no pending request to clear).
func SaveFriendBlock(self, target cms.FUserId, serverId cms.FServerId) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	// friends(26) — drop both edges if they were friends.
	batch.Modify(
		`DELETE FROM friends
		 WHERE (user_id = ? AND friend_user_id = ?) OR (user_id = ? AND friend_user_id = ?)`,
		self, target, target, self,
	)
	// friend_requests(27) — drop any pending request either way.
	batch.Modify(
		`DELETE FROM friend_requests
		 WHERE (user_id = ? AND target_user_id = ?) OR (user_id = ? AND target_user_id = ?)`,
		self, target, target, self,
	)
	// friend_blocks(28) — record the block (idempotent on re-block).
	batch.Modify(
		`INSERT IGNORE INTO friend_blocks (user_id, blocked_user_id, server_id) VALUES (?, ?, ?)`,
		self, target, serverId,
	)

	return batch.End()
}

// SaveFriendUnblock removes one block self→target. Single table: friend_blocks(28, DELETE). Modify
// (idempotent): unblocking a user who was not blocked is a harmless no-op.
func SaveFriendUnblock(self, target cms.FUserId) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	batch.Modify(
		`DELETE FROM friend_blocks WHERE user_id = ? AND blocked_user_id = ?`, self, target)

	return batch.End()
}

// ---------------------------------------------------------------------------------------------
// Guestbook (방명록) — cross-player, owner-scoped ring buffer living under the friend domain. The
// `guestbooks` table (rank 29) is GLOBAL (PK = entry_id, minted by wfriend.GenGuestbookId), so
// every read/tx here filters `server_id` for world scoping and the entry-id is app-minted, never
// AUTO_INCREMENT. A single-table tx (guestbooks only) is trivially ascending — no lock-order
// concern. text length / forbidden-word / block gates live in the route handlers, not here.
// ---------------------------------------------------------------------------------------------

// LoadGuestbook returns an owner's guestbook entries newest-first (backed by
// idx_guestbooks_owner(owner_user_id, created_dt)), capped at cms.GuestbookRingSize. The author's
// display name comes from a LEFT JOIN on nicknames (COALESCE to '' so an author with no nickname
// row — or a since-deleted author — still yields a readable entry rather than dropping it, unlike
// the friend summaries' INNER join). Intimacy/presence are irrelevant to a guestbook entry.
func LoadGuestbook(ownerUserId cms.FUserId, serverId cms.FServerId) ([]co.FGuestbookEntry, error) {
	const query = `
	SELECT g.entry_id, g.author_user_id, COALESCE(n.nickname, ''), g.text, g.created_dt
	FROM guestbooks g
	LEFT JOIN nicknames n ON n.user_id = g.author_user_id
	WHERE g.owner_user_id = ? AND g.server_id = ?
	ORDER BY g.created_dt DESC
	LIMIT ?
	`
	rows, err := gDbe.Query(query, ownerUserId, serverId, int(cms.GuestbookRingSize))
	if err != nil {
		if errors.Is(err, sql.ErrNoRows) {
			return nil, nil
		}
		return nil, err
	}
	defer rows.Close()

	var out []co.FGuestbookEntry
	for rows.Next() {
		var e co.FGuestbookEntry
		var createdDt time.Time
		if err := rows.Scan(&e.EntryId, &e.AuthorUserId, &e.AuthorName, &e.Text, &createdDt); err != nil {
			return nil, err
		}
		// Wire is `_unix_sec` (epoch seconds), never the DB `_dt` — created_dt is NOT NULL so a
		// plain time.Time scan suffices (no sql.NullTime).
		e.CreatedUnixSec = createdDt.Unix()
		out = append(out, e)
	}
	return out, rows.Err()
}

// LoadGuestbookEntryParties returns an entry's owner + author for the delete-authorization check
// (caller must be the owner OR the author). found == false (sql.ErrNoRows) means the entry is gone
// — the caller maps that to CodeGuestbookNotAuthorized (same as a permission failure, leaking no
// existence). Owner/author are the only columns delete needs.
func LoadGuestbookEntryParties(entryId cms.FGuestbookId) (owner, author cms.FUserId, found bool, err error) {
	err = gDbe.QueryRow(
		`SELECT owner_user_id, author_user_id FROM guestbooks WHERE entry_id = ?`, entryId).
		Scan(&owner, &author)
	if err != nil {
		if errors.Is(err, sql.ErrNoRows) {
			return 0, 0, false, nil
		}
		return 0, 0, false, err
	}
	return owner, author, true, nil
}

// SaveGuestbookWrite INSERTs a new entry then ring-trims the owner's book to the newest `ringSize`.
// One tx, single table: guestbooks(29). created_dt relies on the column DEFAULT (CURRENT_TIMESTAMP),
// which is also the ORDER BY key the trim uses to keep the newest N. The INSERT is ModifySingle
// (the app-minted entry_id is unique — a collision is a backstop-worthy bug); the trim is Modify
// (0-or-more rows evicted). The trim's derived-table wrapper is required because MySQL forbids
// referencing the DELETE target table directly in its own subquery.
func SaveGuestbookWrite(
	entryId cms.FGuestbookId, ownerUserId, authorUserId cms.FUserId, serverId cms.FServerId,
	text string, ringSize int) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	batch.ModifySingle(
		`INSERT INTO guestbooks (entry_id, owner_user_id, author_user_id, server_id, text)
		 VALUES (?, ?, ?, ?, ?)`,
		entryId, ownerUserId, authorUserId, serverId, text,
	)
	batch.Modify(
		`DELETE FROM guestbooks
		 WHERE owner_user_id = ?
		   AND entry_id NOT IN (
		       SELECT entry_id FROM (
		           SELECT entry_id FROM guestbooks
		           WHERE owner_user_id = ? ORDER BY created_dt DESC LIMIT ?
		       ) t
		   )`,
		ownerUserId, ownerUserId, ringSize,
	)

	return batch.End()
}

// SaveGuestbookDelete removes one entry by id. Single table: guestbooks(29, DELETE). Modify
// (0-or-more): the handler pre-checks the entry exists + the caller is authorized, but a concurrent
// delete may have already removed it, so the affected-row count is not guarded.
func SaveGuestbookDelete(entryId cms.FGuestbookId) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	batch.Modify(`DELETE FROM guestbooks WHERE entry_id = ?`, entryId)

	return batch.End()
}

// ---------------------------------------------------------------------------------------------
// facility_help_boosts reads — consumed by the facility settlement seams (route/facility). Plain
// SELECT, no lock: the settlement tx locks facilities(11) and only READS this side table, so a
// concurrent friend_help write never blocks a settle (and vice-versa). A missing row = no boost =
// zero window, which settleBoosted treats as the classic constant-duration clock.
// ---------------------------------------------------------------------------------------------

// FFacilityHelpBoost is one facility's friend-help boost WINDOW [BoostStartTime, ExpireTime). Both
// zero == the facility carries no boost. The settlement seams pass these straight into settleBoosted.
type FFacilityHelpBoost struct {
	BoostStartTime time.Time
	ExpireTime     time.Time
}

// LoadFacilityHelpBoost reads one facility's boost window (the single-facility settle seam,
// add_produced_count). No row → a zero window (no boost), NOT an error.
func LoadFacilityHelpBoost(userId cms.FUserId, facilityId cms.FFacilityId) (FFacilityHelpBoost, error) {
	var b FFacilityHelpBoost
	err := gDbe.QueryRow(
		`SELECT boost_start_dt, expire_dt FROM facility_help_boosts WHERE user_id = ? AND facility_id = ?`,
		userId, facilityId).Scan(&b.BoostStartTime, &b.ExpireTime)
	if err != nil {
		if errors.Is(err, sql.ErrNoRows) {
			return FFacilityHelpBoost{}, nil
		}
		return FFacilityHelpBoost{}, err
	}
	return b, nil
}

// LoadFacilityHelpBoosts bulk-reads all of a user's facility boost windows keyed by facility_id (the
// batch settle seam, facility/status). Facilities absent from the map carry no boost. No rows → an
// empty (nil) map, which the caller looks up harmlessly.
func LoadFacilityHelpBoosts(userId cms.FUserId) (map[cms.FFacilityId]FFacilityHelpBoost, error) {
	rows, err := gDbe.Query(
		`SELECT facility_id, boost_start_dt, expire_dt FROM facility_help_boosts WHERE user_id = ?`,
		userId)
	if err != nil {
		if errors.Is(err, sql.ErrNoRows) {
			return nil, nil
		}
		return nil, err
	}
	defer rows.Close()

	out := make(map[cms.FFacilityId]FFacilityHelpBoost)
	for rows.Next() {
		var id cms.FFacilityId
		var b FFacilityHelpBoost
		if err := rows.Scan(&id, &b.BoostStartTime, &b.ExpireTime); err != nil {
			return nil, err
		}
		out[id] = b
	}
	return out, rows.Err()
}

// ---------------------------------------------------------------------------------------------
// friend_help daily-counter reads + the friend_help transaction. Plain SELECT reads, reset-aware
// at the HANDLER: the handler compares each row's stored reset_dt against the current daily-reset
// boundary (derived from the global reset_cycle_hour); a reset_dt older than the current boundary
// means the counter has lapsed and reads as 0. No row → zero counters + zero time.
// ---------------------------------------------------------------------------------------------

// LoadFriendGiveDaily reads the (self→friend) per-friend give counter and the boundary it was last
// stamped at (for the FriendHelpGivePerFriendDaily cap re-check). No row → (0, zero time, nil).
func LoadFriendGiveDaily(self, friend cms.FUserId) (cnt int32, resetTime time.Time, err error) {
	err = gDbe.QueryRow(
		`SELECT cnt, reset_dt FROM friend_give_daily WHERE user_id = ? AND friend_user_id = ?`,
		self, friend).Scan(&cnt, &resetTime)
	if err != nil {
		if errors.Is(err, sql.ErrNoRows) {
			return 0, time.Time{}, nil
		}
		return 0, time.Time{}, err
	}
	return cnt, resetTime, nil
}

// LoadFriendDaily reads a user's daily give/receive totals and the boundary they were last stamped
// at (for the FriendHelpGiveTotalDaily / FriendHelpReceiveTotalDaily cap re-checks). No row →
// (0, 0, zero time, nil).
func LoadFriendDaily(userId cms.FUserId) (giveTotal, receiveTotal int32, resetTime time.Time, err error) {
	err = gDbe.QueryRow(
		`SELECT give_total, receive_total, reset_dt FROM friend_daily WHERE user_id = ?`,
		userId).Scan(&giveTotal, &receiveTotal, &resetTime)
	if err != nil {
		if errors.Is(err, sql.ErrNoRows) {
			return 0, 0, time.Time{}, nil
		}
		return 0, 0, time.Time{}, err
	}
	return giveTotal, receiveTotal, resetTime, nil
}

// IsFacilityCrewAssigned reports whether `userId` has a crew assigned to `facilityId`
// (crews.assigned_id holds the facility_id for a facility-type crew). The friend_help
// "is it actually producing" gate needs this because LoadFacility does NOT derive the crew view
// (assigned_crew_no is a memory-only derive at crew/status), and unassigning a crew leaves the
// recipe + producing_start_dt intact (the 생산 대기 state) — so production_no alone cannot tell a
// producing facility from a crewless one. sql.ErrNoRows → (false, nil).
func IsFacilityCrewAssigned(userId cms.FUserId, facilityId cms.FFacilityId) (bool, error) {
	return existsScalar(
		`SELECT 1 FROM crews WHERE user_id = ? AND assigned_id = ? LIMIT 1`,
		userId, int64(facilityId))
}

// SaveFriendHelp commits one friend-help in ONE transaction: `self` helps `friend`'s facility.
// self is GRANTED a heart (ItemNoHeart, a money-type item) with its GetItem quest progress, BOTH
// friendship edges' intimacy is bumped, self's daily give counters and friend's daily receive
// counter are incremented (reset-aware), and the facility's boost window is upserted.
//
// Lock order (strictly ascending, GO_RULE.md §RDB Locking Order):
//
//	users(5, Exp shadow) → items(8, heart grant) → main_quests(16, GetItem) → friends(26, both
//	edges' intimacy) → friend_give_daily(30) → friend_daily(31, self give + friend receive) →
//	facility_help_boosts(32, window upsert).
//
// It deliberately does NOT lock facilities(11): the boost lives in the facility_help_boosts SIDE
// table (user_id = the facility OWNER = `friend`), so a cross-user help never blocks the owner's
// concurrent facility settle (which locks facilities and only READS the side table).
//
// Reset-aware daily upserts: `resetBoundary` is the current daily-reset instant. Each counter's
// stored reset_dt is compared to it inside ON DUPLICATE KEY UPDATE — a row stamped BEFORE the
// current boundary has lapsed, so its counter resets to its fresh value (give=1 / receive=1) rather
// than incrementing; reset_dt is always re-stamped to the boundary. A brand-new row inserts the
// fresh value directly. The same boundary the handler used for its cap pre-checks is threaded here.
//
// Boost window: `boostStart` is the streak's original start (UNCHANGED on an active top-up, `now`
// on a fresh streak — the handler computes it) and `newExpire` is the handler-computed clamped
// expiry. BOTH columns are written so the start bound prevents retroactively boosting cycles that
// ran before the help.
//
// The heart is money-type so the itemDiff can never storage-reject; userLevel is nil in practice
// (a heart is not Exp) but threaded nil-safe for parity with the standard grant Save shape.
// The boost window is computed ATOMICALLY in SQL from the live row (see the facility_help_boosts
// upsert) rather than from a pre-tx snapshot, so `now` + the Unit/Max seconds are passed in instead
// of a pre-computed boostStart/newExpire — this prevents two concurrent helps on the SAME facility
// from lost-updating each other's window extension.
func SaveFriendHelp(
	self, friend cms.FUserId, serverId cms.FServerId, facilityId cms.FFacilityId,
	itemDiff *genv.FItemDiff, trackDiff *genv.FTrackDiff, userLevel *int32,
	intimacyDelta int32, resetBoundary, now time.Time, boostUnitSec, boostMaxSec int32,
) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	// users(5) — nil-safe Exp-derived level shadow (no-op for a heart grant; parity thread).
	appendUserLevelUpdate(batch, self, userLevel)
	// items(8) — grant the helper the heart.
	saveInventoryBatch(self, itemDiff, batch)
	// main_quests(16) — GetItem quest progress for the heart grant (nil-safe).
	saveTrackDiffBatch(self, trackDiff, batch)
	// friends(26) — bump intimacy on BOTH symmetric edges in one statement (the two rows stay equal).
	// Modify (unguarded count): a concurrent unfriend that removed the rows mid-flight matches 0 and
	// is a harmless no-op rather than failing the whole grant.
	batch.Modify(
		`UPDATE friends SET intimacy = intimacy + ?
		 WHERE (user_id = ? AND friend_user_id = ?) OR (user_id = ? AND friend_user_id = ?)`,
		intimacyDelta, self, friend, friend, self,
	)
	// friend_give_daily(30) — reset-aware (self→friend) give count +1.
	batch.ModifyN(1,
		`INSERT INTO friend_give_daily (user_id, friend_user_id, server_id, cnt, reset_dt)
		 VALUES (?, ?, ?, 1, ?)
		 ON DUPLICATE KEY UPDATE
		     cnt = IF(reset_dt < VALUES(reset_dt), 1, cnt + 1),
		     reset_dt = VALUES(reset_dt)`,
		self, friend, serverId, resetBoundary,
	)
	// friend_daily(31) — self.give_total +1 AND friend.receive_total +1, both reset-aware. The two
	// rows share PK(user_id), so a RECIPROCAL help (X helps Y while Y helps X) would form an AB-BA
	// row-lock cycle → InnoDB deadlock (one help spuriously fails) if the rows were always locked
	// give-then-receive. Locking them in ASCENDING user_id order (smaller id first, regardless of
	// which is give vs receive) makes every concurrent friend_help acquire the two rows in the same
	// order → no cycle. Only the statement order flips; the columns each touches are unchanged.
	appendSelfGiveDaily := func() {
		batch.ModifyN(1,
			`INSERT INTO friend_daily (user_id, server_id, give_total, receive_total, reset_dt)
			 VALUES (?, ?, 1, 0, ?)
			 ON DUPLICATE KEY UPDATE
			     give_total = IF(reset_dt < VALUES(reset_dt), 1, give_total + 1),
			     receive_total = IF(reset_dt < VALUES(reset_dt), 0, receive_total),
			     reset_dt = VALUES(reset_dt)`,
			self, serverId, resetBoundary,
		)
	}
	appendFriendReceiveDaily := func() {
		batch.ModifyN(1,
			`INSERT INTO friend_daily (user_id, server_id, give_total, receive_total, reset_dt)
			 VALUES (?, ?, 0, 1, ?)
			 ON DUPLICATE KEY UPDATE
			     receive_total = IF(reset_dt < VALUES(reset_dt), 1, receive_total + 1),
			     give_total = IF(reset_dt < VALUES(reset_dt), 0, give_total),
			     reset_dt = VALUES(reset_dt)`,
			friend, serverId, resetBoundary,
		)
	}
	if self < friend {
		appendSelfGiveDaily()
		appendFriendReceiveDaily()
	} else {
		appendFriendReceiveDaily()
		appendSelfGiveDaily()
	}
	// facility_help_boosts(32) — upsert the OWNER's (friend's) facility boost window, computing the
	// new [boost_start_dt, expire_dt) ATOMICALLY from the LIVE row inside the UPDATE (not a pre-tx
	// snapshot) so two concurrent helps on the SAME facility each extend the live expiry instead of
	// lost-updating to the same value. Fresh INSERT (no row) = [now, now+Unit). Top-up:
	//   - expire_dt   = min(now+Max, max(old_expire, now)+Unit)  (active extends / expired restarts, capped at Max)
	//   - boost_start = keep the streak's original start while active (old_expire > now), else now.
	// boost_start_dt is assigned FIRST, so its IF and the expire_dt LEAST both read the OLD expire_dt.
	freshExpire := now.Add(time.Duration(boostUnitSec) * time.Second)
	batch.ModifyN(1,
		`INSERT INTO facility_help_boosts (user_id, facility_id, server_id, boost_start_dt, expire_dt)
		 VALUES (?, ?, ?, ?, ?)
		 ON DUPLICATE KEY UPDATE
		     boost_start_dt = IF(expire_dt > ?, boost_start_dt, ?),
		     expire_dt = LEAST(? + INTERVAL ? SECOND, GREATEST(expire_dt, ?) + INTERVAL ? SECOND)`,
		friend, facilityId, serverId, now, freshExpire,
		now, now, now, boostMaxSec, now, boostUnitSec,
	)

	return batch.End()
}

// ---------------------------------------------------------------------------------------------
// Local scan / scalar helpers.
// ---------------------------------------------------------------------------------------------

// queryFriendSummaries runs a summary SELECT (gFriendSummaryColumns + one intimacy column) and
// scans every row into a co.FFriendSummary. sql.ErrNoRows → (nil, nil).
func queryFriendSummaries(query string, args ...any) ([]co.FFriendSummary, error) {
	rows, err := gDbe.Query(query, args...)
	if err != nil {
		if errors.Is(err, sql.ErrNoRows) {
			return nil, nil
		}
		return nil, err
	}
	defer rows.Close()

	var out []co.FFriendSummary
	for rows.Next() {
		s, err := scanFriendSummary(rows)
		if err != nil {
			return nil, err
		}
		out = append(out, s)
	}
	return out, rows.Err()
}

// scanFriendSummary scans one gFriendSummaryColumns(+intimacy) row into a co.FFriendSummary.
// last_login_dt (NOT NULL) → LastLoginUnixSec (epoch seconds); last_logout_dt (NULLable) drives the
// presence heuristic.
//
// Presence heuristic (v1): Online == last_login is later than last_logout, i.e. the user logged in
// and has not logged out since. A NULL last_logout (never logged out) therefore reads as online.
// This is a coarse proxy — it does NOT observe crashes, live socket state, or pushd presence — and
// is expected to be replaced by a real presence source in a later phase.
func scanFriendSummary(scanner interface{ Scan(dest ...any) error }) (co.FFriendSummary, error) {
	var s co.FFriendSummary
	var lastLogin time.Time
	var lastLogout sql.NullTime
	if err := scanner.Scan(
		&s.UserId, &s.Name, &s.Level, &s.ProfileImageNo, &s.Intro,
		&lastLogin, &lastLogout, &s.Intimacy,
	); err != nil {
		return co.FFriendSummary{}, err
	}
	s.LastLoginUnixSec = lastLogin.Unix()
	s.Online = lastLogin.After(dbe.ToTime(&lastLogout)) // NULL logout → zero time → online.
	return s, nil
}

// existsScalar runs a `SELECT 1 … LIMIT 1` presence probe: a matched row → true, sql.ErrNoRows →
// (false, nil), any other error propagates.
func existsScalar(query string, args ...any) (bool, error) {
	var one int
	if err := gDbe.QueryRow(query, args...).Scan(&one); err != nil {
		if errors.Is(err, sql.ErrNoRows) {
			return false, nil
		}
		return false, err
	}
	return true, nil
}

// countFriendScalar runs a `SELECT COUNT(*)` and returns the scalar.
func countFriendScalar(query string, args ...any) (int, error) {
	var n int
	if err := gDbe.QueryRow(query, args...).Scan(&n); err != nil {
		return 0, err
	}
	return n, nil
}
