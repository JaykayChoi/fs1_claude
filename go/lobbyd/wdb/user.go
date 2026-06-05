package wdb

import (
	"database/sql"
	"errors"
	"fmt"
	"fs1/cms"
	"fs1/lobbyd/genv"
	"fs1/proto/co"
	"time"
)

// user table
type FUser struct {
	Id                      cms.FUserId
	RegServer               co.FRegServer
	LogoutTime              time.Time
	HomesteadExpansionCount int
	// True once the user has watched the prologue cutscene (users.is_prologue_seen,
	// TINYINT 0/1). New rows rely on the column DEFAULT '0' (CreateUser does not name
	// it), so a fresh user always sees the prologue.
	IsPrologueSeen bool
	// UserGuild           co.FUserGuild
	// LastBroadcastMailId int
}

// type FComebackServer struct {
// 	co.FComebackServer

// 	PlayTracks map[string]int32
// }

// TODO jk: guild_donation_reset_counter rename to guild_donation_daily_reset_counter
// func GetUser(accountId cms.FAccountId, serverId cms.FServerId) (*FUser, error) {
// 	const query string = `
// 	SELECT user_id, server_flag, last_logout_dt,
// 		guild_id, guild_donation_count, guild_donation_reset_counter,
// 		last_broadcast_mail_id
// 	FROM users
// 	WHERE account_id = ? AND server_id = ?
// 	`

// 	res := &FUser{}

// 	var logoutTime sql.NullTime

// 	err := gDbe.QueryRow(query, accountId, serverId).Scan(&res.Id, &res.RegServer.ServerFlag,
// 		&logoutTime,
// 		&res.UserGuild.GuildId,
// 		&res.UserGuild.GuildDonationCount,
// 		&res.UserGuild.GuildDonationResetCounter,
// 		&res.LastBroadcastMailId,
// 	)
// 	if err != nil {
// 		return nil, err
// 	}

// 	if logoutTime.Valid {
// 		res.LogoutTime = logoutTime.Time
// 	}

// 	if err = genv.GGetProtoRegServerFn(serverId, &res.RegServer); err != nil {
// 		return nil, fmt.Errorf("failed to get reg server from last login server: %w", err)
// 	}

// 	return res, nil
// }

func GetUser(accountId cms.FAccountId, serverId cms.FServerId) (*FUser, error) {
	// FS1: DB에 없는 컬럼 제외 (guild_id, guild_donation_count, guild_donation_reset_counter, last_broadcast_mail_id)
	const query string = `
	SELECT user_id, server_flag, last_logout_dt, homestead_expansion_count, is_prologue_seen
	FROM users
	WHERE account_id = ? AND server_id = ?
	`

	res := &FUser{}
	var logoutTime sql.NullTime
	// TINYINT 0/1 → int8 raw scan → bool (the wdb/mail.go set_expiry_on_attachment pattern).
	var prologueSeenRaw int8

	err := gDbe.QueryRow(query, accountId, serverId).Scan(&res.Id, &res.RegServer.ServerFlag,
		&logoutTime, &res.HomesteadExpansionCount, &prologueSeenRaw,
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

// func GetAccountIdByUserId(userId cms.FUserId) cms.FAccountId {
// 	const query string = `
// 	SELECT account_id FROM users where user_id = ?
// 	`

// 	var accountId cms.FAccountId
// 	err := gDbe.QueryRow(query, userId).Scan(&accountId)
// 	if err == nil {
// 		return accountId
// 	}

// 	return cms.AccountIdInvalid
// }

// func GetComebackServers(accountId cms.FAccountId,
// 	serverId cms.FServerId) ([]*FComebackServer, error) {

// 	const query string = `
// 	SELECT u.user_id, u.server_id, u.ban_status, n.nickname, h.lv, u.last_login_dt, p.data
// 	FROM users u, nicknames n, heroes h, play_tracks p
// 	WHERE u.account_id = ? AND u.server_id != ? AND
// 	  u.user_id = n.user_id AND
// 		u.user_id = h.user_id AND
// 		u.user_id = p.user_id
// 	`

// 	rows, err := gDbe.Query(query, accountId, serverId)
// 	if err != nil {
// 		if errors.Is(err, sql.ErrNoRows) {
// 			return []*FComebackServer{}, nil
// 		}
// 		return nil, err
// 	}
// 	defer rows.Close()

// 	var servers []*FComebackServer
// 	for rows.Next() {
// 		server := &FComebackServer{PlayTracks: make(map[string]int32)}

// 		var lastLoginTime time.Time
// 		var dj string

// 		err = rows.Scan(&server.UserId, &server.ServerId, &server.BanStatus,
// 			&server.Nickname, &server.Level, &lastLoginTime, &dj)
// 		if err != nil {
// 			return nil, err
// 		}

// 		if err := json.Unmarshal([]byte(dj), &server.PlayTracks); err != nil {
// 			return nil, fmt.Errorf("failed to unmarshal play tracks: %w", err)
// 		}

// 		server.LastLoginUs = cms.FI64Id(lastLoginTime.Unix())

// 		servers = append(servers, server)
// 	}

// 	return servers, rows.Err()
// }

// func ConfirmComebackServer(server *FComebackServer, itemDiff *genv.FItemDiff) error {
// 	const query string = `
// 	UPDATE users SET ban_status = ?, updated_dt = CURRENT_TIMESTAMP()
// 	WHERE user_id = ?
// 	`

// 	batch, err := gDbe.NewBatch()
// 	if err != nil {
// 		return err
// 	}

// 	batch.ModifySingle(query, cms.UserBanStatusComeback, server.UserId)
// 	saveInventoryBatch(server.UserId, itemDiff, batch)

// 	return batch.End()
// }

// func UpdateUserGuildBulkReset(userId cms.FUserId, cashback int) error {
// 	const query string = `
// 	UPDATE users
// 		SET
// 			guild_bulk_nego_price = 0,
// 			guild_bulk_bought_price = 0,
// 			guild_bulk_cashback = guild_bulk_cashback + ?,
// 			updated_dt = CURRENT_TIMESTAMP()
// 		WHERE user_id = ?
// 	`
// 	_, err := gDbe.Modify(query, cashback, userId)
// 	return err
// }

// func GetUserGuildBulk(guildId cms.FGuildId, rc int) (map[cms.FUserId]int, map[cms.FUserId]int, error) {
// 	const query = `
// 	SELECT user_id, guild_bulk_nego_price, guild_bulk_bought_price FROM users WHERE guild_id = ? AND guild_bulk_nego_daily_reset_counter = ?
// 	`

// 	rows, err := gDbe.Query(query, guildId, rc)
// 	if err != nil {
// 		return nil, nil, err
// 	}
// 	defer rows.Close()
// 	negoPrices := make(map[cms.FUserId]int)
// 	buyPrices := make(map[cms.FUserId]int)
// 	for rows.Next() {
// 		var userId cms.FUserId
// 		var negoPrice, buyPrice int
// 		err = rows.Scan(&userId, &negoPrice, &buyPrice)
// 		if err != nil {
// 			return nil, nil, err
// 		}
// 		negoPrices[userId] = negoPrice
// 		buyPrices[userId] = buyPrice
// 	}

// 	return negoPrices, buyPrices, rows.Err()
// }

// func GetUserGuildJoinDailyResetCounter(guildId cms.FGuildId) (map[cms.FUserId]int32, error) {
// 	const query = `
// 	SELECT user_id, guild_join_daily_reset_counter FROM users WHERE guild_id = ?
// 	`

// 	rows, err := gDbe.Query(query, guildId)
// 	if err != nil {
// 		return nil, err
// 	}
// 	defer rows.Close()

// 	resetCounters := make(map[cms.FUserId]int32)
// 	for rows.Next() {
// 		var userId cms.FUserId
// 		var resetCounter int32
// 		err = rows.Scan(&userId, &resetCounter)
// 		if err != nil {
// 			return nil, err
// 		}
// 		resetCounters[userId] = resetCounter
// 	}

// 	return resetCounters, rows.Err()
// }

// func UpdateUserGuildBulkNego(userId cms.FUserId, rc int, negoPrice int) error {
// 	const query string = `
// 	UPDATE users SET guild_bulk_nego_daily_reset_counter = ?, guild_bulk_nego_price = ?, updated_dt = CURRENT_TIMESTAMP() WHERE user_id = ?
// 	`
// 	return gDbe.ModifySingle(query, rc, negoPrice, userId)
// }

// func GetUserGuildBulkCashback(userId cms.FUserId) (int, error) {
// 	const query = `
// 	SELECT guild_bulk_cashback FROM users WHERE user_id = ?
// 	`

// 	var cashback int
// 	err := gDbe.QueryRow(query, userId).Scan(&cashback)
// 	if err != nil {
// 		return 0, err
// 	}
// 	return cashback, nil
// }

// func UpdateUserGuildBulkBoughtPrice(userId cms.FUserId, boughtPrice int) error {
// 	const query = `
// 	UPDATE users SET guild_bulk_bought_price = ?, updated_dt = CURRENT_TIMESTAMP() WHERE user_id = ?
// 	`
// 	return gDbe.ModifySingle(query, boughtPrice, userId)
// }

// func SaveGuildCashback(userId cms.FUserId, itemDiff *genv.FItemDiff) error {
// 	const query string = `
// 	UPDATE users SET guild_bulk_cashback = ?,
// 	updated_dt = CURRENT_TIMESTAMP()
// 	WHERE user_id = ?
// 	`

// 	batch, err := gDbe.NewBatch()
// 	if err != nil {
// 		return err
// 	}

// 	batch.ModifySingle(query, 0, userId)
// 	saveInventoryBatch(userId, itemDiff, batch)

// 	return batch.End()
// }

// func GetUserAnyServer(accountId cms.FAccountId) (*FUser, error) {
// 	const query string = `
// 	SELECT user_id, server_id, server_flag
// 	FROM users
// 	WHERE account_id = ?
// 	`

// 	res := &FUser{}
// 	err := gDbe.QueryRow(query, accountId).Scan(&res.Id,
// 		&res.RegServer.ServerId, &res.RegServer.ServerFlag)
// 	if err != nil {
// 		return nil, err
// 	}

// 	if err = genv.GGetProtoRegServerFn(res.RegServer.ServerId, &res.RegServer); err != nil {
// 		return nil, fmt.Errorf("failed to get reg server from users: %w", err)
// 	}

// 	return res, nil
// }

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

func CreateUser(accountId cms.FAccountId, serverId cms.FServerId) error {
	const query string = `
	INSERT INTO users (account_id, server_id, last_login_dt)
	VALUES (?, ?, CURRENT_TIMESTAMP())
	`
	err := gDbe.ModifySingle(query, accountId, serverId)

	return err
}

// func SetUserServerFlag(userId cms.FUserId, serverFlag int8) error {
// 	const query = `
// 	UPDATE users SET server_flag = ?, updated_dt = CURRENT_TIMESTAMP() WHERE user_id = ?
// 	`

// 	return gDbe.ModifySingle(query, serverFlag, userId)
// }

// func SetUserServerAndFlag(userId cms.FUserId, serverId cms.FServerId, serverFlag int8) error {
// 	const query = `
// 	UPDATE users SET server_id = ?, server_flag = ?, updated_dt = CURRENT_TIMESTAMP() WHERE user_id = ?
// 	`

// 	return gDbe.ModifySingle(query, serverId, serverFlag, userId)
// }

// func RegisterRanking(ranking *FRegisterRanking) error {
// 	batch, err := gDbe.NewBatch()
// 	if err != nil {
// 		return err
// 	}

// 	rankingPackNo := cms.RankingPackRowsByType[cms.RankingTypeStage].No

// 	updateServerFlagBatch(ranking.UserId, ranking.ServerFlag, batch)
// 	registerRankCandiBatch(ranking.UserId, ranking.ServerId,
// 		rankingPackNo, ranking.AdvResetCounter, batch)
// 	registerRankingRewardBatch(ranking.UserId, rankingPackNo, batch)

// 	return batch.End()
// }

// func RegisterArena(arena *FRegisterArena) error {
// 	batch, err := gDbe.NewBatch()
// 	if err != nil {
// 		return err
// 	}

// 	gwRankingPackNo := cms.RankingPackRowsByType[cms.RankingTypeArenaGirlWeekly].No
// 	lwRankingPackNo := cms.RankingPackRowsByType[cms.RankingTypeArenaLordWeekly].No
// 	gdRankingPackNo := cms.RankingPackRowsByType[cms.RankingTypeArenaGirlDaily].No
// 	ldRankingPackNo := cms.RankingPackRowsByType[cms.RankingTypeArenaLordDaily].No

// 	updateServerFlagBatch(arena.UserId, arena.ServerFlag, batch)
// 	updateCombatPowerBatch(arena.UserId, arena.GirlCombatPower, arena.LordCombatPower, batch)
// 	registerRankingRewardBatch(arena.UserId, gdRankingPackNo, batch)
// 	registerRankingRewardBatch(arena.UserId, gwRankingPackNo, batch)
// 	registerRankingRewardBatch(arena.UserId, ldRankingPackNo, batch)
// 	registerRankingRewardBatch(arena.UserId, lwRankingPackNo, batch)

// 	return batch.End()
// }

// func UpdateCombatPower(userId cms.FUserId, girlCombatPower, lordCombatPower float64) error {
// 	batch := gDbe.NewImmedate()
// 	updateCombatPowerBatch(userId, girlCombatPower, lordCombatPower, batch)
// 	return batch.End()
// }

// func UpdateUserGuildId(userId cms.FUserId, guildId cms.FGuildId, guildDailyRc int) error {
// 	const query string = `
// 	UPDATE users SET
// 		guild_id = ?,
// 		guild_join_daily_reset_counter = ?,
// 		guild_bulk_nego_price = 0,
// 		guild_bulk_bought_price = 0,
// 		updated_dt = CURRENT_TIMESTAMP()
// 	WHERE user_id = ?
// 	`
// 	return gDbe.ModifySingle(query, guildId, guildDailyRc, userId)
// }

// func GetUserGuildId(userId cms.FUserId) (cms.FGuildId, error) {
// 	const query string = `
// 	SELECT guild_id FROM users WHERE user_id = ?
// 	`

// 	var guildId cms.FGuildId
// 	err := gDbe.QueryRow(query, userId).Scan(&guildId)
// 	if err != nil {
// 		return 0, err
// 	}
// 	return guildId, nil
// }

// func SaveDonation(userId cms.FUserId, itemDiff *genv.FItemDiff,
// 	donationCount, resetCounter int32, trackDiff *genv.FTrackDiff) error {

// 	const queryUser string = `
// 	UPDATE users SET guild_donation_count = ?, guild_donation_reset_counter = ?,
// 	updated_dt = CURRENT_TIMESTAMP()
// 	WHERE user_id = ?
// 	`

// 	batch, err := gDbe.NewBatch()
// 	if err != nil {
// 		return err
// 	}

// 	batch.ModifySingle(queryUser, donationCount, resetCounter, userId)
// 	saveInventoryBatch(userId, itemDiff, batch)
// 	saveTrackDiffBatch(userId, trackDiff, batch)

// 	return batch.End()
// }

// func GetGuildActiveMemberCount(guildId cms.FGuildId) (int32, error) {
// 	const query string = `
// 	SELECT COUNT(*)
// 		FROM users
// 		WHERE guild_id = ?
// 			AND (
// 				last_login_dt > IFNULL(last_logout_dt, '1970-01-01')
// 				OR last_logout_dt >= NOW() - INTERVAL 2 DAY
// 			);
// 	`

// 	var count int32
// 	err := gDbe.QueryRow(query, guildId).Scan(&count)
// 	if err != nil {
// 		return 0, err
// 	}
// 	return count, nil
// }

// func updateLastBroadcastMailIdBatch(userId cms.FUserId, mailId int, batch dbe.IBatch) {
// 	const query string = `
// 	UPDATE users SET last_broadcast_mail_id = ? WHERE user_id = ?
// 	`

// 	batch.ModifySingle(query, mailId, userId)
// }

// func updateServerFlagBatch(userId cms.FUserId, serverFlag int8, batch dbe.IBatch) {
// 	const query string = `
// 	UPDATE users SET server_flag = ?, updated_dt = CURRENT_TIMESTAMP() WHERE user_id = ?
// 	`

// 	batch.ModifySingle(query, serverFlag, userId)
// }

// func updateCombatPowerBatch(userId cms.FUserId, girlCombatPower, lordCombatPower float64,
// 	batch dbe.IBatch) {

// 	const query string = `
// 	UPDATE heroes SET girl_combat_power = ?, lord_combat_power = ? WHERE user_id = ?
// 	`

// 	batch.ModifySingle(query, girlCombatPower, lordCombatPower, userId)
// }

// func registerRankingRewardBatch(userId cms.FUserId, packNo cms.FRankingPackNo, batch dbe.IBatch) {
// 	const query = `
// 	INSERT INTO ranking_rewards(user_id, pack_no) VALUES(?, ?)
// 	`

// 	batch.ModifySingle(query, userId, packNo)
// }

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

// func ChangeNickname(userId cms.FUserId, nickname string, changeCount int, itemDiff *genv.FItemDiff) error {
// 	query := `
// 	UPDATE nicknames SET nickname = ?, nickname_change_count = ?,
// 		updated_dt = CURRENT_TIMESTAMP() WHERE user_id = ?
// 	`

// 	if genv.IsEmptyItemDiff(itemDiff) {
// 		return gDbe.ModifySingle(query, nickname, changeCount, userId)
// 	}

// 	batch, err := gDbe.NewBatch()
// 	if err != nil {
// 		return err
// 	}

// 	batch.ModifySingle(query, nickname, changeCount, userId)

// 	saveInventoryBatch(userId, itemDiff, batch)

// 	return batch.End()
// }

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

// func ChangeChatProfileImage(userId cms.FUserId, chatProfileImageNo cms.FChatProfileImageNo) error {
// 	query := `
// 	UPDATE nicknames SET chat_profile_image_no = ?, updated_dt = CURRENT_TIMESTAMP() WHERE user_id = ?
// 	`

// 	return gDbe.ModifySingle(query, chatProfileImageNo, userId)
// }

func GetProfile(userId cms.FUserId) (*genv.FUserProfile, error) {
	// const query string = `
	// SELECT nickname, nickname_change_count, chat_profile_image_no FROM nicknames where user_id = ?
	// `

	// nickname := ""
	// nicknameChangeCount := 0
	// chatProfileImageNo := cms.DefaultChatProfileImageRow.No

	// err := gDbe.QueryRow(query, userId).Scan(&nickname, &nicknameChangeCount, &chatProfileImageNo)
	// if err == nil || errors.Is(err, sql.ErrNoRows) {
	// 	return &genv.FUserProfile{
	// 		Name:                nickname,
	// 		NameChangeCount:     nicknameChangeCount,
	// 		ChatProfileImageRow: cms.GetChatProfileImageRow(chatProfileImageNo),
	// 	}, nil
	// } else {
	// 	return nil, err
	// }

	const query string = `
	SELECT nickname, nickname_change_count FROM nicknames where user_id = ?
	`

	nickname := ""
	nicknameChangeCount := 0

	err := gDbe.QueryRow(query, userId).Scan(&nickname, &nicknameChangeCount)
	if err == nil || errors.Is(err, sql.ErrNoRows) {
		return &genv.FUserProfile{
			Name:            nickname,
			NameChangeCount: nicknameChangeCount,
		}, nil
	} else {
		return nil, err
	}
}
