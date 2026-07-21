// Package wguild implements the Guild domain's runtime helpers: globally-unique guild id
// minting (sqflake), the exp→level derivation and per-level cap accessors driven by the
// GuildLevel CMS, guild-name validation (reusing the nickname length rule), and small
// role/permission/cap-check predicates the guild route handlers share. All state-mutating
// DB work lives in wdb/guild.go; this package is pure logic over CMS + in-memory structs.
//
// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/World/LocalGuildWorld.cs#LocalGuildWorld — change both sides.
// NOTE: GenId is NOT parity-mirrored — id generation is runtime-specific (server sqflake vs
// localbackend per-save mint), exactly like auction ids.
package wguild

import (
	"fs1/cms"
	"fs1/common/sqflake"
	"fs1/lobbyd/gconf"
	"fs1/proto/co"
	"unicode/utf8"
)

// gGuildIdGen mints globally-unique guild ids. The `guilds` table is GLOBAL (PK = guild_id,
// unique across every server_id and every lobbyd node), so ids must be unique across all
// users and nodes — sqflake with the node id provides that, mirroring wauction's listing-id
// generator (wauction.GenId).
var gGuildIdGen *sqflake.FGen

// Init sets up the sqflake id generator for guild ids. Must be called from world.Init after
// gconf.SqflakeNodeId is populated. Mirrors wauction.Init.
func Init() {
	gGuildIdGen = sqflake.NewGen(gconf.SqflakeNodeId)
}

// GenId produces a new globally-unique guild id.
//
// WHY PRE-TX: the create handler mints the id by calling GenId() BEFORE opening the create
// transaction, then writes users.guild_id FIRST inside that tx. This is what keeps the whole
// guild lock order ascending (users → items → guilds → guild_members): were guild_id instead
// an AUTO_INCREMENT PK, the guilds row would have to be INSERTed before users could point at
// it, forcing a guilds-before-users acquisition that collides with every other guild
// composite. A minted-but-unused id from a rolled-back tx is harmless — gaps are fine, exactly
// like auction ids. Mirrors wauction.GenId (register.go mints auctions.id pre-tx).
func GenId() cms.FGuildId {
	return cms.FGuildId(gGuildIdGen.Next())
}

// CalcLevel derives a guild's level from its total accumulated exp using the GuildLevel CMS
// RequiredTotalExp thresholds. Level is DERIVED, never stored (see genv.FGuild.Exp).
//
// Semantics:
//   - Level == the CMS row's No. The level-1 row has RequiredTotalExp 0, so exp 0 → level 1.
//   - The level is the row with the greatest RequiredTotalExp that is still <= exp (the
//     "highest threshold reached"). An exact threshold hit counts as that level (<=), so
//     exp == RequiredTotalExp(N) resolves to level N (a boundary belongs to the level it opens).
//   - Exp above the top row's threshold clamps at the top (max defined) level — there is no
//     row beyond it to advance into.
//   - Empty / single-row CMS is safe: with no qualifying row the floor of 1 is returned, so a
//     guild is never below level 1 regardless of CMS shape.
//
// This build has no guild-exp source, so callers pass Exp == 0 and always get level 1; the
// logic ships now so re-adding an exp source needs no cap-check changes.
func CalcLevel(exp int64) int32 {
	return calcLevel(cms.GuildLevelArr, exp)
}

// calcLevel is the pure, CMS-independent core of CalcLevel (unit-tested directly with fixtures
// so the logic is verified without loading the CMS csv files).
func calcLevel(rows cms.FGuildLevelArr, exp int64) int32 {
	// Floor: every guild is at least level 1 even if CMS is empty or has no exp-0 row.
	level := int32(1)
	// bestExp tracks the greatest RequiredTotalExp we have accepted so far. Starting at -1
	// (below any real threshold, incl. 0) lets a RequiredTotalExp-0 level-1 row win at exp 0.
	bestExp := int64(-1)
	for _, row := range rows {
		if row == nil {
			continue
		}
		req := int64(row.RequiredTotalExp)
		if req <= exp && req > bestExp {
			bestExp = req
			level = int32(row.No)
		}
	}
	return level
}

// LevelRow returns the GuildLevel CMS row for a given level (== No), or nil if the level is not
// defined. Caps for a guild come from LevelRow(CalcLevel(guild.Exp)).
func LevelRow(level int32) *cms.FGuildLevelRow {
	return cms.GuildLevel[cms.FGuildLevelNo(level)]
}

// MaxMembers is the member cap for a level (0 if the level is undefined). Nil-safe.
func MaxMembers(level int32) int32 {
	if row := LevelRow(level); row != nil {
		return row.MaxMembers
	}
	return 0
}

// MaxVices is the vice-officer cap for a level (0 if undefined). Nil-safe.
func MaxVices(level int32) int32 {
	if row := LevelRow(level); row != nil {
		return row.MaxVices
	}
	return 0
}

// MaxStorageSlots is the distinct-item-slot cap of the guild storage vault for a level (0 if
// undefined). Nil-safe.
func MaxStorageSlots(level int32) int32 {
	if row := LevelRow(level); row != nil {
		return row.MaxStorageSlots
	}
	return 0
}

// IsValidGuildName validates a guild name, REUSING the nickname length rule: the rune count
// (not byte count — mirrors route/auth/dev.go's utf8.RuneCountInString name check) must be in
// [NicknameMinLength, NicknameMaxLength]. FS1's nickname charset/forbidden-word filter is
// unimplemented server-side (world.IsValidName 미구현, route/user/nickname.go), so there is no
// charset gate to reuse — this matches the exact validation surface nickname registration
// currently applies. When the shared name filter lands, guild names should adopt it here too.
func IsValidGuildName(name string) bool {
	n := int32(utf8.RuneCountInString(name))
	return n >= cms.NicknameMinLength && n <= cms.NicknameMaxLength
}

// GuildNoticeMaxLength is the max rune length of a guild notice (공지). A plain code const (NOT a
// CMS value): a simple validation cap that needs no live tuning, mirrored in the localbackend twin
// LocalGuildWorld. The guilds.notice column is VARCHAR(200) to match this bound.
const GuildNoticeMaxLength int32 = 200

// IsValidGuildNotice validates a guild notice by rune count (not byte count, mirroring the name
// rule). An EMPTY notice is valid — it clears the notice. Only the length is checked here; manager
// permission is enforced by the handler. When a shared forbidden-word filter lands, apply it here.
//
// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/World/LocalGuildWorld.cs#IsValidGuildNotice
func IsValidGuildNotice(notice string) bool {
	return int32(utf8.RuneCountInString(notice)) <= GuildNoticeMaxLength
}

// GuildApplyMessageMaxLength is the max rune length of a guild join-application message (B2). Same
// cap as the notice — a plain code const, matching the VARCHAR(200) guild_applicants.message column.
const GuildApplyMessageMaxLength int32 = 200

// IsValidGuildApplyMessage validates a join-application message by rune count. An EMPTY message is
// valid (auto-join / no message). Only the length is checked; the shipped client sends an empty
// string, so this is an API-robustness guard on the exposed endpoint (no localbackend twin — the
// localbackend join is an SF-3 no-op, so it never persists an applicant message).
func IsValidGuildApplyMessage(message string) bool {
	return int32(utf8.RuneCountInString(message)) <= GuildApplyMessageMaxLength
}

// RoleOf returns the caller's role within a member set and whether they are a member at all.
// found == false means "not in this guild" (role is meaningless and must not be trusted).
//
// Operates on []co.FGuildMember — the type wdb.LoadGuildMembers returns and the route handlers
// hold — so no co→genv mapping is needed at any call site. co.FGuildMember carries the same
// UserId+Role fields the lookup needs; the extra Name/JoinedUnixSec wire fields are ignored.
func RoleOf(members []co.FGuildMember, userId cms.FUserId) (role cms.EGuildRole, found bool) {
	for i := range members {
		if members[i].UserId == userId {
			return members[i].Role, true
		}
	}
	return 0, false
}

// IsManager reports whether a role may perform guild-management actions (approve/reject/kick/
// set-emblem/storage-admin): Master OR Vice.
func IsManager(role cms.EGuildRole) bool {
	return role == cms.GuildRoleMaster || role == cms.GuildRoleVice
}

// IsMaster reports whether a role is the guild Master (transfer-master / appoint-vice /
// disband are master-only).
func IsMaster(role cms.EGuildRole) bool {
	return role == cms.GuildRoleMaster
}

// CanAddMember reports whether one more member fits under the current-level member cap.
// currentCount is the existing member count (including the master).
func CanAddMember(currentCount int, level int32) bool {
	return int32(currentCount) < MaxMembers(level)
}

// CanAddVice reports whether one more vice fits under the current-level vice cap.
// currentViceCount is the count of members already holding the Vice role.
func CanAddVice(currentViceCount int, level int32) bool {
	return int32(currentViceCount) < MaxVices(level)
}

// CanAddApplicant reports whether one more pending application fits under the flat applicant
// cap. Applicant capacity is NOT level-scaled — it stays the GuildMaxApplicants const.
func CanAddApplicant(currentCount int) bool {
	return int32(currentCount) < cms.GuildMaxApplicants
}
