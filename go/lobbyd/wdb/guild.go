package wdb

// Guild persistence over four server_id-scoped tables (ONE shared MySQL across worlds; the
// world scope is a `server_id` COLUMN, not a per-world DB, so every scoped query filters
// `WHERE server_id = ?`):
//
//	guilds            — one row per guild. `guild_id` is APP-MINTED before the tx (64-bit
//	                    sqflake via wguild.GenId(), mirroring auctions.id), so `users.guild_id`
//	                    can be written FIRST and every composite is users-first ascending.
//	                    `name` is GLOBALLY unique (cross-server) — the INSERT itself is the
//	                    uniqueness guard (dup → MySQL 1062 → handler maps via dbe.IsUniqueViolationMySQL).
//	guild_members     — PK(user_id): one guild per user, 1:1 with the denormalized users.guild_id.
//	guild_applicants  — PK(guild_id, user_id): pending approval-policy join requests.
//	guild_items       — PK(guild_id, item_no): the shared, STACKABLE-ONLY vault.
//
// Concurrency contract (GO_RULE.md §RDB Locking Order — guilds = 20, guild_members = 21,
// guild_applicants = 22, guild_items = 23; canonical order
// users(5) → items(8) → main_quests(16) → guilds(20) → guild_members(21) → guild_applicants(22)
// → guild_items(23)): FS1's batch/tx model (common/dbe) queues Modify statements only — it
// CANNOT run a `SELECT … FOR UPDATE` inside a batch and read its result, and GO_RULE forbids
// FOR UPDATE for the analogous auction domain. So — exactly like wdb/mail.go and wdb/auction.go
// — the concurrency guard is a CONDITIONAL WRITE, never a row lock: each mutation's users /
// guild-row precondition is expressed as a `WHERE …` on a ModifySingle, and a lost race matches
// 0 rows, fails the batch, and rolls the whole tx back. Per-guild caps (member/vice/applicant/
// storage-slot) that need a fresh count are re-checked by the HANDLER via the plain-SELECT
// Count*/Load* reads below before it opens the tx; the accepted residual is the same mild
// count-race the FOR-UPDATE-less model implies elsewhere.
//
// Every mutation returns its RAW error; the route handlers classify it (dbe.IsUniqueViolationMySQL
// for a duplicate guild name, etc.) and map to the appropriate serr.CodeGuild* code.

import (
	"database/sql"
	"errors"
	"fs1/cms"
	"fs1/common/dbe"
	"fs1/lobbyd/genv"
	"fs1/proto/co"
	"strings"
	"time"
)

// gGuildColumns is the guilds SELECT list consumed by scanGuild. `member_count` is NOT a
// column — it is derived on demand (CountMembers), so scanGuild leaves co.FGuild.MemberCount 0.
const gGuildColumns = `guild_id, server_id, master_user_id, name, join_policy, exp, emblem_no, created_dt, notice`

// ---------------------------------------------------------------------------------------------
// Reads — plain SELECT, no lock (S-1). Freshness, not row locks, is what read APIs need.
// ---------------------------------------------------------------------------------------------

// LoadGuild reads one guild by id. Returns (nil, nil) when the row does not exist (disbanded
// or never created) — callers map that to CodeGuildNotFound.
//
// NOT server_id-filtered: guild_id is globally unique, so a raw id lookup is safe; the caller
// applies the cross-server visibility rule where it matters (a join targeting another server's
// guild is rejected by comparing g.ServerId against the session's server, mirroring how
// LoadAuction leaves the server-scope compare to its caller).
func LoadGuild(guildId cms.FGuildId) (*co.FGuild, error) {
	row := gDbe.QueryRow(`SELECT `+gGuildColumns+` FROM guilds WHERE guild_id = ?`, guildId)
	g, err := scanGuild(row)
	if err != nil {
		if errors.Is(err, sql.ErrNoRows) {
			return nil, nil
		}
		return nil, err
	}
	return g, nil
}

// LoadGuildByUser reads the guild a user currently belongs to, joining through guild_members
// (the source of truth for membership). Returns (nil, nil) when the user is in no guild.
func LoadGuildByUser(userId cms.FUserId) (*co.FGuild, error) {
	const query = `
	SELECT ` + gGuildColumnsPrefixed + `
	FROM guilds g JOIN guild_members m ON g.guild_id = m.guild_id
	WHERE m.user_id = ?
	`
	row := gDbe.QueryRow(query, userId)
	g, err := scanGuild(row)
	if err != nil {
		if errors.Is(err, sql.ErrNoRows) {
			return nil, nil
		}
		return nil, err
	}
	return g, nil
}

// gGuildColumnsPrefixed is gGuildColumns qualified with the `g.` table alias, for the JOIN reads.
const gGuildColumnsPrefixed = `g.guild_id, g.server_id, g.master_user_id, g.name, g.join_policy, g.exp, g.emblem_no, g.created_dt, g.notice`

// LoadGuildMembers returns a guild's members ordered by role then join time, with each member's
// current nickname LEFT-JOINed from `nicknames` (co.FGuildMember carries a Name; guild_members
// itself stores no name, so unlike auctions.seller_name this is NOT denormalized — a nickname
// change is reflected immediately). A member whose nickname row is missing yields an empty Name.
func LoadGuildMembers(guildId cms.FGuildId) ([]co.FGuildMember, error) {
	const query = `
	SELECT m.user_id, COALESCE(n.nickname, ''), m.role, COALESCE(u.level, 1), m.contribution, m.joined_dt
	FROM guild_members m
	LEFT JOIN nicknames n ON m.user_id = n.user_id
	LEFT JOIN users u ON m.user_id = u.user_id
	WHERE m.guild_id = ?
	ORDER BY m.role, m.joined_dt
	`
	return loadGuildMemberRows(query, guildId)
}

// LoadGuildApplicants returns a guild's pending applicants (B2), ordered by application time, as
// co.FGuildApplicant rows: user_id + current nickname + the applicant's user level + the one-line
// application message + applied time. Level is the users.level WRITE-ONLY SHADOW (GO_RULE Part D —
// a last-folded value, not a live derive), COALESCEd to 1 when the users row is absent; the
// friend domain reads the same shadow (wdb/friend.go). Message is the text attached at
// guild_join (Approval policy); empty for legacy rows.
func LoadGuildApplicants(guildId cms.FGuildId) ([]co.FGuildApplicant, error) {
	const query = `
	SELECT a.user_id, COALESCE(n.nickname, ''), COALESCE(u.level, 1), a.message, a.applied_dt
	FROM guild_applicants a
	LEFT JOIN nicknames n ON a.user_id = n.user_id
	LEFT JOIN users u ON a.user_id = u.user_id
	WHERE a.guild_id = ?
	ORDER BY a.applied_dt
	`
	rows, err := gDbe.Query(query, guildId)
	if err != nil {
		if errors.Is(err, sql.ErrNoRows) {
			return nil, nil
		}
		return nil, err
	}
	defer rows.Close()

	var out []co.FGuildApplicant
	for rows.Next() {
		var a co.FGuildApplicant
		var appliedDt time.Time
		if err := rows.Scan(&a.UserId, &a.Name, &a.Level, &a.Message, &appliedDt); err != nil {
			return nil, err
		}
		a.AppliedUnixSec = appliedDt.Unix()
		out = append(out, a)
	}
	return out, rows.Err()
}

// loadGuildMemberRows scans a member query whose columns are (user_id, name, role, level,
// contribution, joined_dt). level is the users.level shadow (B4); contribution is the member's
// guild contribution (B5, display/sort only — always 0 until an accrual source lands).
func loadGuildMemberRows(query string, guildId cms.FGuildId) ([]co.FGuildMember, error) {
	rows, err := gDbe.Query(query, guildId)
	if err != nil {
		if errors.Is(err, sql.ErrNoRows) {
			return nil, nil
		}
		return nil, err
	}
	defer rows.Close()

	var out []co.FGuildMember
	for rows.Next() {
		var m co.FGuildMember
		var joinedDt time.Time
		if err := rows.Scan(&m.UserId, &m.Name, &m.Role, &m.Level, &m.Contribution, &joinedDt); err != nil {
			return nil, err
		}
		m.JoinedUnixSec = joinedDt.Unix()
		out = append(out, m)
	}
	return out, rows.Err()
}

// LoadGuildItems returns the guild's shared vault contents (distinct stackable goods only).
func LoadGuildItems(guildId cms.FGuildId) ([]co.FGuildItem, error) {
	const query = `SELECT item_no, amount FROM guild_items WHERE guild_id = ?`
	rows, err := gDbe.Query(query, guildId)
	if err != nil {
		if errors.Is(err, sql.ErrNoRows) {
			return nil, nil
		}
		return nil, err
	}
	defer rows.Close()

	var out []co.FGuildItem
	for rows.Next() {
		var it co.FGuildItem
		if err := rows.Scan(&it.ItemNo, &it.Amount); err != nil {
			return nil, err
		}
		out = append(out, it)
	}
	return out, rows.Err()
}

// SearchGuilds returns up to `limit` guilds on `serverId` whose name contains `text`
// (case-insensitive substring). Each result carries its LIVE MemberCount — the browse UI shows
// "member/cap" per row — filled by the trailing correlated COUNT subquery in the SAME statement.
// That keeps it ONE round-trip, bounded by the small GuildMaxRecommend LIMIT, so it is NOT the N+1
// a per-row CountMembers loop would be. Case-insensitivity relies on the column's ci collation
// (utf8mb4_unicode_ci); the LIKE metacharacters in the user text are escaped so they match
// literally. A leading-wildcard LIKE cannot use idx_guilds_server, but the server_id filter +
// small cap (GuildMaxRecommend) keep the scan bounded.
func SearchGuilds(serverId cms.FServerId, text string, limit int) ([]*co.FGuild, error) {
	const query = `SELECT ` + gGuildColumns + `,
		(SELECT COUNT(*) FROM guild_members m WHERE m.guild_id = g.guild_id)
	FROM guilds g WHERE g.server_id = ? AND g.name LIKE ? LIMIT ?`

	pattern := "%" + escapeLikePattern(text) + "%"
	rows, err := gDbe.Query(query, serverId, pattern, limit)
	if err != nil {
		if errors.Is(err, sql.ErrNoRows) {
			return nil, nil
		}
		return nil, err
	}
	defer rows.Close()

	var out []*co.FGuild
	for rows.Next() {
		g, err := scanGuildWithMemberCount(rows)
		if err != nil {
			return nil, err
		}
		out = append(out, g)
	}
	return out, rows.Err()
}

// CountMembers returns the guild's current member count (for the level-derived member cap).
func CountMembers(guildId cms.FGuildId) (int, error) {
	return countGuildScalar(`SELECT COUNT(*) FROM guild_members WHERE guild_id = ?`, guildId)
}

// CountVices returns the guild's current vice-role member count (for the level-derived vice cap).
func CountVices(guildId cms.FGuildId) (int, error) {
	row := gDbe.QueryRow(
		`SELECT COUNT(*) FROM guild_members WHERE guild_id = ? AND role = ?`,
		guildId, cms.GuildRoleVice)
	var n int
	if err := row.Scan(&n); err != nil {
		return 0, err
	}
	return n, nil
}

// CountApplicants returns the guild's pending applicant count (for the flat GuildMaxApplicants cap).
func CountApplicants(guildId cms.FGuildId) (int, error) {
	return countGuildScalar(`SELECT COUNT(*) FROM guild_applicants WHERE guild_id = ?`, guildId)
}

func countGuildScalar(query string, guildId cms.FGuildId) (int, error) {
	var n int
	if err := gDbe.QueryRow(query, guildId).Scan(&n); err != nil {
		return 0, err
	}
	return n, nil
}

// ---------------------------------------------------------------------------------------------
// Tx composites — each acquires an ASCENDING subsequence of the 3-CANON order (see file header).
// All datetimes rely on the column DEFAULT CURRENT_TIMESTAMP; UPDATEs stamp updated_dt.
// ---------------------------------------------------------------------------------------------

// SaveGuildCreate atomically creates a guild. `guildId` is minted pre-tx by the handler
// (wguild.GenId), so the users pointer is written FIRST. Lock order:
// users(5, guarded guild_id=0) → items(8, the creation-cost spend) → guilds(20, INSERT) →
// guild_members(21, INSERT role=master).
//
// The guilds INSERT is a PLAIN insert (NOT the ON-DUPLICATE-KEY builder) so a globally-duplicate
// `name` surfaces the raw MySQL 1062 error; the handler detects it with dbe.IsUniqueViolationMySQL
// and maps CodeGuildNameAlreadyExists. A minted-but-unused guild_id from a rolled-back tx is
// harmless (id gaps are fine, like auctions). itemDiff may be empty (a free creation cost):
// saveInventoryBatch then writes nothing, but the users UPDATE keeps the batch non-empty.
func SaveGuildCreate(userId cms.FUserId, serverId cms.FServerId, guildId cms.FGuildId,
	guild *co.FGuild, itemDiff *genv.FItemDiff) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	// users(5) — set the pointer, guarded on "not already in a guild".
	appendUserGuildIdUpdate(batch, userId, guildId, 0)
	// items(8) — the creation-cost spend (empty diff writes nothing).
	saveInventoryBatch(userId, itemDiff, batch)
	// guilds(20) — INSERT; UNIQUE(name) is the uniqueness guard.
	batch.ModifySingle(
		`INSERT INTO guilds (guild_id, server_id, master_user_id, name, join_policy, exp, emblem_no)
		 VALUES (?, ?, ?, ?, ?, ?, ?)`,
		guildId, serverId, userId, guild.Name, guild.JoinPolicy, guild.Exp, guild.EmblemNo,
	)
	// guild_members(21) — the creator becomes master.
	appendGuildMemberInsert(batch, guildId, userId, serverId, cms.GuildRoleMaster)

	return batch.End()
}

// SaveGuildJoinAuto atomically joins an Auto-policy guild. Lock order:
// users(5, guarded guild_id=0) → guild_members(21, INSERT role=member). The guilds row is not
// modified by a join, so it is not touched (the member cap is re-checked by the handler via
// CountMembers before the tx).
func SaveGuildJoinAuto(userId cms.FUserId, serverId cms.FServerId, guildId cms.FGuildId) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	appendUserGuildIdUpdate(batch, userId, guildId, 0)
	appendGuildMemberInsert(batch, guildId, userId, serverId, cms.GuildRoleMember)

	return batch.End()
}

// SaveGuildApply atomically records a pending join request for an Approval-policy guild. Single
// table: guild_applicants(22, INSERT). No users write — applying does not join. PK(guild_id,
// user_id) rejects a duplicate application for the same guild.
func SaveGuildApply(userId cms.FUserId, serverId cms.FServerId, guildId cms.FGuildId, message string) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	batch.ModifySingle(
		`INSERT INTO guild_applicants (guild_id, user_id, server_id, message) VALUES (?, ?, ?, ?)`,
		guildId, userId, serverId, message,
	)

	return batch.End()
}

// SaveGuildApprove atomically promotes an applicant to a member. `applicantId` is the user being
// approved. Lock order: users(5, applicant pointer, guarded guild_id=0) → guild_members(21,
// INSERT role=member) → guild_applicants(22, DELETE the applicant's ENTIRE pending set across all
// guilds — approving one application clears the rest). The member cap is re-checked by the handler
// via CountMembers before the tx.
func SaveGuildApprove(applicantId cms.FUserId, serverId cms.FServerId, guildId cms.FGuildId) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	appendUserGuildIdUpdate(batch, applicantId, guildId, 0)
	appendGuildMemberInsert(batch, guildId, applicantId, serverId, cms.GuildRoleMember)
	// Clear self AND the applicant's other pending applications (idx_guild_applicants_user).
	// Modify (not ModifySingle): the count is >=1 and not worth guarding on.
	batch.Modify(`DELETE FROM guild_applicants WHERE user_id = ?`, applicantId)

	return batch.End()
}

// SaveGuildReject atomically removes one pending application. Single table: guild_applicants(22,
// DELETE). ModifySingle so a stale reject (applicant already gone) fails rather than silently
// no-ops; the handler pre-validates the applicant exists via a plain SELECT.
func SaveGuildReject(applicantId cms.FUserId, guildId cms.FGuildId) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	batch.ModifySingle(
		`DELETE FROM guild_applicants WHERE guild_id = ? AND user_id = ?`,
		guildId, applicantId,
	)

	return batch.End()
}

// SaveGuildLeave atomically removes a (non-master) member. Lock order: users(5, clear pointer,
// guarded guild_id=guildId) → guild_members(21, DELETE). The master-cannot-leave rule is a
// handler check; the users guard also ensures the caller actually belonged to this guild.
func SaveGuildLeave(userId cms.FUserId, guildId cms.FGuildId) error {
	return saveGuildMemberRemoval(userId, guildId)
}

// SaveGuildKick atomically ejects `targetUserId`. Identical shape to leave, on the target. Lock
// order: users(5, clear target pointer, guarded guild_id=guildId) → guild_members(21, DELETE).
// The manager-permission and non-master-target rules are handler checks.
func SaveGuildKick(targetUserId cms.FUserId, guildId cms.FGuildId) error {
	return saveGuildMemberRemoval(targetUserId, guildId)
}

// saveGuildMemberRemoval is the shared leave/kick body: clear the user's pointer (guarded on
// current membership) then delete the guild_members row.
func saveGuildMemberRemoval(userId cms.FUserId, guildId cms.FGuildId) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	appendUserGuildIdUpdate(batch, userId, 0, guildId)
	batch.ModifySingle(
		`DELETE FROM guild_members WHERE user_id = ? AND guild_id = ?`,
		userId, guildId,
	)

	return batch.End()
}

// SaveGuildTransferMaster atomically moves mastership. Lock order: guilds(20, UPDATE
// master_user_id, guarded on the current master) → guild_members(21, two role UPDATEs: old master
// → member, new master → master). No users write (both stay in the same guild). The guilds guard
// (`AND master_user_id = oldMasterId`) is the concurrency backstop: a second concurrent transfer
// matches 0 rows and rolls back.
func SaveGuildTransferMaster(guildId cms.FGuildId, oldMasterId, newMasterId cms.FUserId) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	batch.ModifySingle(
		`UPDATE guilds SET master_user_id = ?, updated_dt = CURRENT_TIMESTAMP()
		 WHERE guild_id = ? AND master_user_id = ?`,
		newMasterId, guildId, oldMasterId,
	)
	appendGuildMemberRoleUpdate(batch, guildId, oldMasterId, cms.GuildRoleMember)
	appendGuildMemberRoleUpdate(batch, guildId, newMasterId, cms.GuildRoleMaster)

	return batch.End()
}

// SaveGuildSetVice atomically sets a member's role — GuildRoleVice to appoint, GuildRoleMember to
// remove (one composite covers both). Single table: guild_members(21, role UPDATE). The vice cap
// is re-checked by the handler via CountVices before the tx.
func SaveGuildSetVice(guildId cms.FGuildId, userId cms.FUserId, role cms.EGuildRole) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	appendGuildMemberRoleUpdate(batch, guildId, userId, role)

	return batch.End()
}

// SaveGuildDisband atomically deletes a solo guild (the solo-only rule is a handler check). Lock
// order: users(5, clear EVERY member's pointer) → guilds(20, DELETE) → guild_members(21, DELETE) →
// guild_applicants(22, DELETE) → guild_items(23, DELETE). The trailing deletes clear any stragglers
// (pending applicants, orphan vault rows) so no guild_* row outlives the guild; each is Modify
// (0-or-more rows, count irrelevant).
//
// The users leg clears guild_id = 0 for EVERY user pointing at this guild, not just the master:
// defensive against the solo-check/disband race — an auto-join committing between the handler's
// solo-check and this tx would otherwise leave that joiner with a stale users.guild_id pointing at
// the now-deleted guild (which login-time register_chat would then read to subscribe a dead channel).
func SaveGuildDisband(masterUserId cms.FUserId, guildId cms.FGuildId) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	// users(5) — clear all pointers to this guild (Modify: master + any racing joiner, count irrelevant).
	batch.Modify(`UPDATE users SET guild_id = 0, updated_dt = CURRENT_TIMESTAMP() WHERE guild_id = ?`, guildId)
	batch.ModifySingle(`DELETE FROM guilds WHERE guild_id = ?`, guildId)
	batch.Modify(`DELETE FROM guild_members WHERE guild_id = ?`, guildId)
	batch.Modify(`DELETE FROM guild_applicants WHERE guild_id = ?`, guildId)
	batch.Modify(`DELETE FROM guild_items WHERE guild_id = ?`, guildId)

	return batch.End()
}

// SaveGuildSetEmblem atomically sets the guild emblem. Single table: guilds(20, UPDATE emblem_no).
// The emblem-exists and manager-permission rules are handler checks.
func SaveGuildSetEmblem(guildId cms.FGuildId, emblemNo int32) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	batch.ModifySingle(
		`UPDATE guilds SET emblem_no = ?, updated_dt = CURRENT_TIMESTAMP()
		 WHERE guild_id = ?`,
		emblemNo, guildId,
	)

	return batch.End()
}

// SaveGuildSetNotice atomically sets the guild notice (공지). Single table: guilds(20, UPDATE
// notice). The length-validity and manager-permission rules are handler checks. (No SERVER-PARITY
// anchor: the wdb/DB tier is intentionally un-anchored — the route↔backend pair carries the link.)
func SaveGuildSetNotice(guildId cms.FGuildId, notice string) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	batch.ModifySingle(
		`UPDATE guilds SET notice = ?, updated_dt = CURRENT_TIMESTAMP()
		 WHERE guild_id = ?`,
		notice, guildId,
	)

	return batch.End()
}

// LoadGuildNotices returns a guild's notice feed (B6), newest first, up to `limit` rows. Each row
// carries the actor's current nickname (LEFT JOIN nicknames) and the read flag → co.FGuildNotice.
func LoadGuildNotices(guildId cms.FGuildId, limit int) ([]co.FGuildNotice, error) {
	const query = `
	SELECT gn.notice_id, gn.kind, gn.actor_user_id, COALESCE(n.nickname, ''), gn.created_dt, gn.is_read
	FROM guild_notices gn LEFT JOIN nicknames n ON gn.actor_user_id = n.user_id
	WHERE gn.guild_id = ?
	ORDER BY gn.created_dt DESC, gn.notice_id DESC
	LIMIT ?
	`
	rows, err := gDbe.Query(query, guildId, limit)
	if err != nil {
		if errors.Is(err, sql.ErrNoRows) {
			return nil, nil
		}
		return nil, err
	}
	defer rows.Close()

	var out []co.FGuildNotice
	for rows.Next() {
		var gn co.FGuildNotice
		var createdDt time.Time
		var isRead int
		if err := rows.Scan(&gn.NoticeId, &gn.Kind, &gn.ActorUserId, &gn.ActorName, &createdDt, &isRead); err != nil {
			return nil, err
		}
		gn.CreatedUnixSec = createdDt.Unix()
		gn.Unread = isRead == 0
		out = append(out, gn)
	}
	return out, rows.Err()
}

// WriteGuildNotice appends one guild notice (B6). A single-table INSERT called BEST-EFFORT after a
// social op commits — NOT inside the op's tx (a lost notice on a crash is acceptable, mirroring the
// best-effort pushd notifications). notice_id is AUTO_INCREMENT.
func WriteGuildNotice(guildId cms.FGuildId, serverId cms.FServerId, kind cms.EGuildNoticeKind, actorUserId cms.FUserId) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	batch.Modify(
		`INSERT INTO guild_notices (guild_id, server_id, kind, actor_user_id) VALUES (?, ?, ?, ?)`,
		guildId, serverId, int(kind), actorUserId,
	)

	return batch.End()
}

// MarkGuildNoticesRead marks all of a guild's unread notices read (B6). Single-table UPDATE.
func MarkGuildNoticesRead(guildId cms.FGuildId) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	batch.Modify(`UPDATE guild_notices SET is_read = 1 WHERE guild_id = ? AND is_read = 0`, guildId)

	return batch.End()
}

// SaveGuildStorageDeposit atomically moves `amount` of `itemNo` from the user's inventory into the
// guild vault. Lock order: items(8, consume via itemDiff) → guild_items(23, UPSERT). A deposit is
// a SPEND (not an acquisition), so there is NO trackDiff / users.level fold. The slot cap and the
// stackable-only guard are handler checks. The UPSERT adds to the existing stack (or inserts a new
// slot); ModifyN accepts the 1-inserted / 2-updated ON-DUPLICATE-KEY row count.
func SaveGuildStorageDeposit(userId cms.FUserId, serverId cms.FServerId, guildId cms.FGuildId,
	itemNo cms.FItemNo, amount int64, itemDiff *genv.FItemDiff) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	saveInventoryBatch(userId, itemDiff, batch)
	batch.ModifyN(1,
		`INSERT INTO guild_items (guild_id, item_no, server_id, amount) VALUES (?, ?, ?, ?)
		 ON DUPLICATE KEY UPDATE amount = amount + VALUES(amount)`,
		guildId, itemNo, serverId, amount,
	)

	return batch.End()
}

// SaveGuildStorageWithdraw atomically moves `amount` of `itemNo` from the guild vault into the
// user's inventory. Lock order: users(5, Exp-shadow via userLevel) → items(8, grant via itemDiff)
// → main_quests(16, GetItem accumulation via trackDiff) → guild_items(23, guarded decrement +
// zero-row cleanup). A withdraw IS an acquisition, so it threads the two grant-site standing rules
// (GO_RULE.md): the nil-safe users.level Exp shadow (userLevel from witem.UserLevelDeltaFromDiff)
// FIRST, and the GetItem trackDiff (saveTrackDiffBatch) — placed BEFORE guild_items so the order
// stays ascending (main_quests 16 < guild_items 23). The `AND amount >= ?` clause on the decrement
// is the insufficient-stock guard: withdrawing more than the vault holds matches 0 rows,
// ModifySingle fails, and the whole grant rolls back. The follow-up DELETE frees a slot whose
// stack reached 0.
func SaveGuildStorageWithdraw(userId cms.FUserId, guildId cms.FGuildId, itemNo cms.FItemNo,
	amount int64, itemDiff *genv.FItemDiff, trackDiff *genv.FTrackDiff, userLevel *int32) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	// users(5) — nil-safe Exp-derived level shadow (no-op unless the withdrawn set folds Exp).
	appendUserLevelUpdate(batch, userId, userLevel)
	// items(8) — grant to the user's inventory.
	saveInventoryBatch(userId, itemDiff, batch)
	// main_quests(16) — GetItem quest progress for the grant (nil-safe).
	saveTrackDiffBatch(userId, trackDiff, batch)
	// guild_items(23) — guarded decrement, then free an emptied slot.
	batch.ModifySingle(
		`UPDATE guild_items SET amount = amount - ? WHERE guild_id = ? AND item_no = ? AND amount >= ?`,
		amount, guildId, itemNo, amount,
	)
	batch.Modify(`DELETE FROM guild_items WHERE guild_id = ? AND item_no = ? AND amount = 0`,
		guildId, itemNo)

	return batch.End()
}

// ---------------------------------------------------------------------------------------------
// Local row<->co mapping + small batch helpers.
// ---------------------------------------------------------------------------------------------

// appendGuildMemberInsert appends a guild_members INSERT (one new member). ModifySingle: a PK
// (user_id) collision — the user is somehow already a member — fails the batch as a backstop.
func appendGuildMemberInsert(batch dbe.IBatch, guildId cms.FGuildId, userId cms.FUserId,
	serverId cms.FServerId, role cms.EGuildRole) {
	batch.ModifySingle(
		`INSERT INTO guild_members (guild_id, user_id, server_id, role) VALUES (?, ?, ?, ?)`,
		guildId, userId, serverId, role,
	)
}

// appendGuildMemberRoleUpdate appends a single member's role UPDATE, scoped by guild.
func appendGuildMemberRoleUpdate(batch dbe.IBatch, guildId cms.FGuildId, userId cms.FUserId,
	role cms.EGuildRole) {
	batch.ModifySingle(
		`UPDATE guild_members SET role = ? WHERE guild_id = ? AND user_id = ?`,
		role, guildId, userId,
	)
}

// scanGuild scans one gGuildColumns row into a co.FGuild. created_dt (DATETIME) maps to the
// proto-facing CreatedUnixSec (epoch seconds). MemberCount is left 0 — it is not a guilds column
// (derived via CountMembers).
func scanGuild(scanner interface{ Scan(dest ...any) error }) (*co.FGuild, error) {
	g := &co.FGuild{}
	var createdDt time.Time
	if err := scanner.Scan(
		&g.GuildId, &g.ServerId, &g.MasterUserId, &g.Name,
		&g.JoinPolicy, &g.Exp, &g.EmblemNo, &createdDt, &g.Notice,
	); err != nil {
		return nil, err
	}
	g.CreatedUnixSec = createdDt.Unix()
	return g, nil
}

// scanGuildWithMemberCount scans a gGuildColumns row PLUS the trailing member-count column
// (SearchGuilds' correlated COUNT) into a co.FGuild. It is the ONE guild read that carries the live
// MemberCount; every other read leaves it 0 (derived on demand via CountMembers). The base-column
// mapping (created_dt → CreatedUnixSec) matches scanGuild.
func scanGuildWithMemberCount(scanner interface{ Scan(dest ...any) error }) (*co.FGuild, error) {
	g := &co.FGuild{}
	var createdDt time.Time
	if err := scanner.Scan(
		&g.GuildId, &g.ServerId, &g.MasterUserId, &g.Name,
		&g.JoinPolicy, &g.Exp, &g.EmblemNo, &createdDt, &g.Notice,
		&g.MemberCount,
	); err != nil {
		return nil, err
	}
	g.CreatedUnixSec = createdDt.Unix()
	return g, nil
}

// escapeLikePattern escapes the MySQL LIKE metacharacters (\ % _) in user-supplied search text
// so they match literally inside the `%…%` substring pattern (default backslash escape char).
func escapeLikePattern(s string) string {
	return strings.NewReplacer(`\`, `\\`, `%`, `\%`, `_`, `\_`).Replace(s)
}
