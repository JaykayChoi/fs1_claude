package wdb

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"database/sql"
	"encoding/json"
	"fs1/cms"
)

type FGuild struct {
	GuildId               cms.FGuildId
	ServerId              cms.FServerId
	MasterUserId          cms.FUserId
	Name                  string
	Exp                   int
	JoinPolicy            cms.EGuildJoinPolicy
	ViceUserIds           []cms.FUserId
	BulkNo                cms.FGuildBulkNo
	BulkPrice             int
	BulkDailyResetCounter int
	EmblemNo              cms.FGuildEmblemNo
}

func GetGuilds() ([]*FGuild, error) {
	const query = `
	SELECT guild_id, server_id, master_user_id, name, exp, join_policy, vice_user_ids,
	bulk_no, bulk_price, bulk_daily_reset_counter, emblem_no FROM guilds
	`
	rows, err := gDbe.Query(query)
	if err != nil {
		return nil, err
	}
	defer rows.Close()

	guilds := make([]*FGuild, 0)
	for rows.Next() {
		guild := &FGuild{}
		var vice sql.NullString
		err = rows.Scan(&guild.GuildId, &guild.ServerId, &guild.MasterUserId, &guild.Name, &guild.Exp,
			&guild.JoinPolicy, &vice, &guild.BulkNo, &guild.BulkPrice, &guild.BulkDailyResetCounter,
			&guild.EmblemNo)
		if err != nil {
			return nil, err
		}

		if vice.Valid {
			if err := json.Unmarshal([]byte(vice.String), &guild.ViceUserIds); err != nil {
				return nil, err
			}
		} else {
			// vice_user_ids 가 NULL이면 빈 배열로 초기화
			guild.ViceUserIds = []cms.FUserId{}
		}

		guilds = append(guilds, guild)
	}

	return guilds, rows.Err()
}

func GetGuildMembers(guildId cms.FGuildId) (map[cms.FUserId]struct{}, error) {
	const query = `
	SELECT user_id FROM users WHERE guild_id = ? AND server_id > 0
	`
	rows, err := gDbe.Query(query, guildId)
	if err != nil {
		return nil, err
	}
	defer rows.Close()
	members := make(map[cms.FUserId]struct{})
	for rows.Next() {
		var userId cms.FUserId
		err = rows.Scan(&userId)
		if err != nil {
			return nil, err
		}
		members[userId] = struct{}{}
	}
	return members, rows.Err()
}

func CreateGuild(serverId cms.FServerId, masterUserId cms.FUserId,
	name string, joinPolicy cms.EGuildJoinPolicy,
	bulkNo cms.FGuildBulkNo, bulkPrice int32, bulkRc int,
	emblemNo cms.FGuildEmblemNo) (cms.FGuildId, error) {

	const query = `
	INSERT INTO guilds
	  (server_id, master_user_id, name, join_policy,
	   bulk_no, bulk_price, bulk_daily_reset_counter, emblem_no, created_dt, updated_dt)
	VALUES
	  (?, ?, ?, ?, ?, ?, ?, ?, CURRENT_TIMESTAMP(), CURRENT_TIMESTAMP())
	`

	batch, err := gDbe.NewBatch()
	if err != nil {
		return cms.GuildIdInvalid, err
	}

	batch.ModifySingle(query, serverId, masterUserId, name, joinPolicy, bulkNo, bulkPrice, bulkRc,
		emblemNo)

	if err := batch.End(); err != nil {
		return cms.GuildIdInvalid, err
	}

	guildId, err := batch.LastInsertId(0)
	if err != nil {
		return cms.GuildIdInvalid, err
	}

	return cms.FGuildId(guildId), err
}

func DeleteGuild(guildId cms.FGuildId) error {
	const query = `
	DELETE FROM guilds WHERE guild_id = ?
	`

	return gDbe.ModifySingle(query, guildId)
}

func UpdateGuildName(guildId cms.FGuildId, name string) error {
	const query = `
	UPDATE guilds SET name = ?, updated_dt = CURRENT_TIMESTAMP() WHERE guild_id = ?
	`
	return gDbe.ModifySingle(query, name, guildId)
}

func UpdateGuildEmblem(guildId cms.FGuildId, emblemNo cms.FGuildEmblemNo) error {
	const query = `
	UPDATE guilds SET emblem_no = ?, updated_dt = CURRENT_TIMESTAMP() WHERE guild_id = ?
	`
	return gDbe.ModifySingle(query, emblemNo, guildId)
}

func UpdateGuildJoinPolicy(guildId cms.FGuildId, joinPolicy cms.EGuildJoinPolicy) error {
	const query = `
	UPDATE guilds SET join_policy = ?, updated_dt = CURRENT_TIMESTAMP() WHERE guild_id = ?
	`
	return gDbe.ModifySingle(query, joinPolicy, guildId)
}

func UpdateGuildMaster(guildId cms.FGuildId, masterUserId cms.FUserId) error {
	const query = `
	UPDATE guilds SET master_user_id = ?, updated_dt = CURRENT_TIMESTAMP() WHERE guild_id = ?
	`
	return gDbe.ModifySingle(query, masterUserId, guildId)
}

func UpdateGuildExp(guildId cms.FGuildId, exp int) error {
	const query = `
	UPDATE guilds SET exp = ?, updated_dt = CURRENT_TIMESTAMP() WHERE guild_id = ?
	`
	_, err := gDbe.Modify(query, exp, guildId)
	return err
}

func UpdateGuildViceUsers(guildId cms.FGuildId, viceUserIds []cms.FUserId) error {
	const query = `
	UPDATE guilds SET vice_user_ids = ?, updated_dt = CURRENT_TIMESTAMP() WHERE guild_id = ?
	`

	v, err := json.Marshal(viceUserIds)
	if err != nil {
		return err
	}

	return gDbe.ModifySingle(query, string(v), guildId)
}

func UpdateGuildBulk(guildId cms.FGuildId, guildBulkNo cms.FGuildBulkNo, price int, counter int) error {
	const query = `
	UPDATE guilds SET bulk_no = ?, bulk_price = ?, bulk_daily_reset_counter = ?, updated_dt = CURRENT_TIMESTAMP() WHERE guild_id = ?
	`
	return gDbe.ModifySingle(query, guildBulkNo, price, counter, guildId)
}

func UpdateGuildBulkPrice(guildId cms.FGuildId, negoPrice int) error {
	const query = `
	UPDATE guilds SET bulk_price = ?, updated_dt = CURRENT_TIMESTAMP() WHERE guild_id = ?
	`
	return gDbe.ModifySingle(query, negoPrice, guildId)
}
*/
