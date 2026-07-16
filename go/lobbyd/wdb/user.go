package wdb

import (
	"database/sql"
	"errors"
	"fmt"
	"fs1/cms"
	"fs1/common/dbe"
	"fs1/lobbyd/genv"
	"fs1/proto/co"
	"time"
)

// appendUserLevelUpdate appends the users.level write to a batch (Part D — the
// write-only shadow of the Exp-derived user level; gameplay still derives level from the
// Exp item, this column is never read back). users is rank 5, so this MUST be appended
// FIRST in any grant batch (before items(8) and every later table), keeping the
// acquisition strictly ascending.
//
// userLevel is a nil-safe *int32 from witem.UserLevelDeltaFromDiff: nil (no level change
// / non-Exp grant) is a no-op, so non-grant Save callers stay byte-identical. A single-row
// UPDATE keyed on user_id.
func appendUserLevelUpdate(batch dbe.IBatch, userId cms.FUserId, userLevel *int32) {
	if userLevel == nil {
		return
	}
	batch.ModifySingle(
		`UPDATE users SET level = ?, updated_dt = CURRENT_TIMESTAMP()
		 WHERE user_id = ?`,
		*userLevel, userId,
	)
}

// appendUserGuildIdUpdate appends a GUARDED users.guild_id compare-and-set to a batch.
// It is the users-first (rank 5) leg of every guild membership composite (wdb/guild.go),
// so it MUST be appended BEFORE any guild table write, keeping the tx strictly ascending
// (users(5) → guilds(20) → guild_members(21) → …).
//
//   - newGuildId  — the value to WRITE: a minted guild id when creating/joining/approving,
//     0 when leaving/kicking/disbanding.
//   - expectGuildId — the value guild_id MUST currently hold for the write to land: 0 for
//     create/join/approve (the user must NOT already be in a guild) or the current guild id
//     for leave/kick/disband (the user must currently belong to THAT guild).
//
// The `WHERE guild_id = expectGuildId` clause is the concurrency guard (FS1 batches cannot
// take a SELECT … FOR UPDATE — see the header of wdb/guild.go): during a dup-login window
// two live sessions could each try to write the pointer, but only the one whose precondition
// still holds matches a row; the loser matches 0 rows, ModifySingle fails the batch, and the
// WHOLE guild mutation rolls back. Mirrors SaveExpandTile's compare-and-set on
// homestead_expansion_count.
func appendUserGuildIdUpdate(batch dbe.IBatch, userId cms.FUserId, newGuildId, expectGuildId cms.FGuildId) {
	batch.ModifySingle(
		`UPDATE users SET guild_id = ?, updated_dt = CURRENT_TIMESTAMP()
		 WHERE user_id = ? AND guild_id = ?`,
		newGuildId, userId, expectGuildId,
	)
}

// user table
type FUser struct {
	Id                      cms.FUserId
	RegServer               co.FRegServer
	LogoutTime              time.Time
	HomesteadExpansionCount int
	// Denormalized guild-membership pointer (users.guild_id, BIGINT; 0 == not in a guild).
	// Rides the login users load so a member's guild id is available without a guild_members
	// lookup. cms.FGuildId is a 64-bit sqflake id (id.yml guild: uint64), matching the BIGINT column.
	GuildId cms.FGuildId
	// True once the user has watched the prologue cutscene (users.is_prologue_seen,
	// TINYINT 0/1). New rows rely on the column DEFAULT '0' (CreateUser does not name
	// it), so a fresh user always sees the prologue.
	IsPrologueSeen bool
}

func GetUser(accountId cms.FAccountId, serverId cms.FServerId) (*FUser, error) {
	// FS1: DB에 없는 컬럼 제외 (guild_donation_count, guild_donation_reset_counter, last_broadcast_mail_id)
	const query string = `
	SELECT user_id, server_flag, last_logout_dt, homestead_expansion_count, is_prologue_seen, guild_id
	FROM users
	WHERE account_id = ? AND server_id = ?
	`

	res := &FUser{}
	var logoutTime sql.NullTime
	// TINYINT 0/1 → int8 raw scan → bool (the wdb/mail.go set_expiry_on_attachment pattern).
	var prologueSeenRaw int8

	err := gDbe.QueryRow(query, accountId, serverId).Scan(&res.Id, &res.RegServer.ServerFlag,
		&logoutTime, &res.HomesteadExpansionCount, &prologueSeenRaw, &res.GuildId,
	)
	if err != nil {
		return nil, err
	}
	res.IsPrologueSeen = prologueSeenRaw != 0

	if logoutTime.Valid {
		res.LogoutTime = logoutTime.Time
	}

	if err = genv.GGetProtoRegServerFn(serverId, &res.RegServer); err != nil {
		return nil, fmt.Errorf("failed to get reg server from last login server: %w", err)
	}

	return res, nil
}

// UpdateUserIsPrologueSeen persists the prologue-watched flag (users.is_prologue_seen,
// TINYINT 0/1). Called by the idempotent /user/prologueCompleted handler; the handler
// updates the in-memory store itself after this commits (API flow step 5).
func UpdateUserIsPrologueSeen(userId cms.FUserId, seen bool) error {
	const query string = `
	UPDATE users SET is_prologue_seen = ?, updated_dt = CURRENT_TIMESTAMP()
	WHERE user_id = ?
	`

	var seenRaw int8
	if seen {
		seenRaw = 1
	}
	return gDbe.ModifySingle(query, seenRaw, userId)
}

// SaveExpandTile atomically bumps users.homestead_expansion_count from curCount to
// newCount AND consumes the expansion cost items, in ONE transaction. Called by the
// /user/expandTile handler; the handler mirrors both mutations into the in-memory
// store itself after this commits (API flow step 5).
//
// DB lock order: users(5) FIRST, then items(8) via saveInventoryBatch — matches the
// defined order accounts → … → users(5) → … → items(8). Doing the users UPDATE
// before saveInventoryBatch keeps the acquisition ascending (never items-before-users),
// so no opposite-order lock acquisition is possible.
//
// The users write is a compare-and-set, guarded on the count the handler derived `next`
// from (curCount). The handler reads that count from its per-session in-memory store;
// during a dup-login window (kick failure) TWO live sessions each derive next = N+1 from
// their own N — unguarded, the count advances once but BOTH sessions' item-cost deltas
// commit, charging the player twice for one expansion. With the guard the loser matches
// 0 rows, ModifySingle fails the batch, and its whole tx — count bump AND cost spend —
// rolls back. itemDiff may be empty (a free expansion row, ItemNo/ItemAmount == 0):
// saveInventoryBatch then writes no item rows, but the users UPDATE keeps the batch
// non-empty so End() never warns on an empty batch.
func SaveExpandTile(userId cms.FUserId, curCount, newCount int, itemDiff *genv.FItemDiff) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	// users(5) first (lock order — users precedes items(8)).
	batch.ModifySingle(
		`UPDATE users SET homestead_expansion_count = ?, updated_dt = CURRENT_TIMESTAMP()
		 WHERE user_id = ? AND homestead_expansion_count = ?`,
		newCount, userId, curCount,
	)

	// items(8) next — the expansion cost spend rows.
	saveInventoryBatch(userId, itemDiff, batch)

	return batch.End()
}

func CreateUser(accountId cms.FAccountId, serverId cms.FServerId) error {
	const query string = `
	INSERT INTO users (account_id, server_id, last_login_dt)
	VALUES (?, ?, CURRENT_TIMESTAMP())
	`
	err := gDbe.ModifySingle(query, accountId, serverId)

	return err
}

func RegisterNickname(userId cms.FUserId, nickname string /*, chatProfileImageNo cms.FChatProfileImageNo*/) error {
	query := `
	INSERT INTO nicknames (user_id, nickname)
		VALUES (?, ?)
	`

	return gDbe.ModifySingle(query, userId, nickname)
}

// RegisterNicknameAuto — 신규 계정 생성 직후 호출되는 자동 닉네임 INSERT 경로.
// 본 함수는 RegisterNickname 의 thin alias 로 유지된다 (호출부 의도 표현용). 현재 두 경로
// 모두 동일한 INSERT 라 본 함수 자체에는 분기가 없지만, 향후 자동 생성 경로에 한해 다른
// 컬럼(예: chat_profile_image_no 기본값, registered_by 플래그 등)을 채워야 할 때 본 함수만
// 손대면 되도록 분리되어 있다.
func RegisterNicknameAuto(userId cms.FUserId, nickname string) error {
	return RegisterNickname(userId, nickname)
}

func GetUserIdByNickname(nickname string) cms.FUserId {
	const query string = `
	SELECT user_id FROM nicknames where nickname = ?
	`

	var userId cms.FUserId
	err := gDbe.QueryRow(query, nickname).Scan(&userId)
	if err == nil {
		return userId
	}

	return cms.UserIdInvalid
}

func GetProfile(userId cms.FUserId) (*genv.FUserProfile, error) {
	// chat_profile_image_no + intro ride the nickname load so the store mirror
	// (FStore.User.ProfileImageNo / .Intro) is populated at login for the profile-edit
	// handlers, exactly as Name/NameChangeCount are.
	const query string = `
	SELECT nickname, nickname_change_count, chat_profile_image_no, intro FROM nicknames where user_id = ?
	`

	nickname := ""
	nicknameChangeCount := 0
	var profileImageNo int32
	intro := ""

	err := gDbe.QueryRow(query, userId).Scan(&nickname, &nicknameChangeCount, &profileImageNo, &intro)
	if err == nil || errors.Is(err, sql.ErrNoRows) {
		return &genv.FUserProfile{
			Name:            nickname,
			NameChangeCount: nicknameChangeCount,
			ProfileImageNo:  profileImageNo,
			Intro:           intro,
		}, nil
	} else {
		return nil, err
	}
}

// OwnsCrew reports whether the user owns the given crew_no (a row in the crews table).
// The profile/setImage handler uses it to validate that a profile image (an owned-crew
// icon) is actually owned before persisting it. sql.ErrNoRows → not owned (false, nil);
// any other error propagates.
func OwnsCrew(userId cms.FUserId, crewNo cms.FCrewNo) (bool, error) {
	const query string = `SELECT 1 FROM crews WHERE user_id = ? AND crew_no = ? LIMIT 1`

	var one int
	err := gDbe.QueryRow(query, userId, crewNo).Scan(&one)
	if err == nil {
		return true, nil
	}
	if errors.Is(err, sql.ErrNoRows) {
		return false, nil
	}
	return false, err
}

// SaveProfileImage persists the profile image (owned-crew icon crew_no) to
// nicknames.chat_profile_image_no. Called by /user/profile/setImage after it validates
// ownership; the handler mirrors the value into the in-memory store after this commits
// (API flow step 5). Single-table (nicknames) write, no multi-table tx.
func SaveProfileImage(userId cms.FUserId, crewNo cms.FCrewNo) error {
	const query string = `
	UPDATE nicknames SET chat_profile_image_no = ?, updated_dt = CURRENT_TIMESTAMP()
	WHERE user_id = ?
	`
	return gDbe.ModifySingle(query, crewNo, userId)
}

// SaveProfileIntro persists the one-line intro to nicknames.intro. Called by
// /user/profile/setIntro after it validates the rune length (+ forbidden-name); the
// handler mirrors the value into the in-memory store after this commits (API flow
// step 5). Single-table (nicknames) write, no multi-table tx.
func SaveProfileIntro(userId cms.FUserId, intro string) error {
	const query string = `
	UPDATE nicknames SET intro = ?, updated_dt = CURRENT_TIMESTAMP()
	WHERE user_id = ?
	`
	return gDbe.ModifySingle(query, intro, userId)
}
