package wdb

import (
	"fs1/cms"
	"fs1/lobbyd/genv"
	"time"

	"github.com/google/uuid"
)

// accounts table
type FAccount struct {
	Id                cms.FAccountId
	AccountType       cms.EAccountType
	DevAccount        string
	DevPassword       string
	AppleId           string
	GoogleId          string
	Email             string
	CreatedDeviceId   uuid.UUID
	LastLoginServerId cms.FServerId
	CreatedTime       time.Time
	CreatedPlatform   string
	AccPlayTime       time.Duration
	LastLoginTime     time.Time
	LastLogoutTime    time.Time
	BanStatus         cms.EGmBanStatus
	BanStartTime      time.Time
	BanEndTime        time.Time
	Hack              genv.FDetectedHack
	Comeback          genv.FComebackAccount
	DeletedTime       time.Time
}

type FAccountToCreate struct {
	Id          cms.FAccountId
	DevAccount  string
	DevPassword string
	AppleId     string
	GoogleId    string
	DeviceId    uuid.UUID
	Platform    string
	AccountType cms.EAccountType
}

type FDetectedHack struct {
	AccountId cms.FAccountId
	UserId    cms.FUserId
	ServerId  cms.FServerId
	Color     cms.EHackColor
	Reason    cms.EHackReason
	Comment   string
}

func LoadAccountId(idSet map[cms.FAccountId]bool) error {
	rows, err := gDbe.Query("SELECT account_id FROM accounts")
	if err != nil {
		return err
	}
	defer rows.Close()

	for rows.Next() {
		var id int
		err = rows.Scan(&id)
		if err != nil {
			return err
		}
		idSet[cms.FAccountId(id)] = true
	}

	return rows.Err()
}

func Login(session genv.ISession) error {
	const query string = `
	UPDATE accounts SET
		last_login_dt = CURRENT_TIMESTAMP(), last_login_device_id = ?, last_login_platform = ?
	WHERE account_id = ?
	`

	// FS1: DB에 comeback_dt, login_before_comeback_dt 컬럼 미존재로 comeback 쿼리 주석 처리
	// const queryComeback string = `
	// UPDATE accounts SET
	//   last_login_dt = CURRENT_TIMESTAMP(), last_login_device_id = ?, last_login_platform = ?,
	// 	comeback_dt = ?, login_before_comeback_dt = ?
	// WHERE account_id = ?
	// `

	client := session.Client()
	did, err := client.DeviceId.MarshalBinary()
	if err != nil {
		panic(err)
	}

	// if session.AccountIsComeback() {
	// 	comeback := session.Comeback()
	// 	return gDbe.ModifySingle(queryComeback, did, client.Platform.String(),
	// 		comeback.ComebackTime, comeback.LoginBeforeComebackTime, session.AccountId())
	// }

	return gDbe.ModifySingle(query, did, client.Platform.String(), session.AccountId())
}

func Logout(session genv.ISession) error {
	const queryAccount string = `
	UPDATE accounts set last_logout_dt = CURRENT_TIMESTAMP(), acc_play_time_sec = ?
	  WHERE account_id = ?
	`

	const queryUser string = `
	UPDATE users SET last_logout_dt = CURRENT_TIMESTAMP()
	  WHERE user_id = ?
	`

	// no transaction here
	err := gDbe.ModifySingle(queryAccount, session.AccPlayTimeSec(), session.AccountId())
	if err != nil {
		return err
	}

	return gDbe.ModifySingle(queryUser, session.UserId())
}

func UpdateAccountLastLoginServerId(accountId cms.FAccountId, serverId cms.FServerId) error {
	const query string = `
	UPDATE accounts SET last_login_server_id = ?
	WHERE account_id = ?
	`

	_, err := gDbe.Modify(query, serverId, accountId)
	return err
}

func UpdateUserLastLoginDt(userId cms.FUserId) error {
	const query = `
	UPDATE users SET last_login_dt = CURRENT_TIMESTAMP()
	WHERE user_id = ?
	`

	return gDbe.ModifySingle(query, userId)
}

/*
func GetUsers(accountId cms.FAccountId) ([]co.FUser, error) {
	const query = `
	SELECT
		u.user_id,
		u.server_id,
		s.cluster_id,
		h.lv,
		u.last_login_dt,
		u.ban_status
	FROM users u
	LEFT JOIN heroes h ON u.user_id = h.user_id
	LEFT JOIN servers s ON u.server_id = s.server_id
	WHERE u.account_id = ? AND u.server_id > 0
	`

	rows, err := gDbe.Query(query, accountId)
	if err != nil {
		return nil, err
	}
	defer rows.Close()

	var users []co.FUser
	var dt sql.NullTime
	for rows.Next() {
		var user co.FUser
		if err := rows.Scan(&user.UserId, &user.ServerId, &user.ClusterId, &user.Level, &dt,
			&user.BanStatus); err != nil {
			return nil, err
		}
		user.LastLoginUs = cms.FI64Id(dbe.ToTime(&dt).Unix())
		users = append(users, user)
	}
	return users, nil
}

func DetectHack(hack *FDetectedHack) error {
	const aQuery string = `
	UPDATE accounts SET hack_color = ?, hack_reason = ? WHERE account_id = ?
	`

	if err := gDbe.ModifySingle(aQuery, hack.Color, hack.Reason, hack.AccountId); err != nil {
		return err
	}

	const hQuery string = `
	INSERT INTO
	  detected_hacks (account_id, user_id, server_id, color, reason, comment, updated_dt)
	VALUES
		(?, ?, ?, ?, ?, ?, CURRENT_TIMESTAMP())
	ON DUPLICATE KEY UPDATE
		user_id = VALUES(user_id),
		server_id = VALUES(server_id),
		color = VALUES(color),
		reason = VALUES(reason),
		comment = VALUES(comment),
		updated_dt = CURRENT_TIMESTAMP()
	`

	if err := gDbe.ModifyN(1, hQuery,
		hack.AccountId, hack.UserId, hack.ServerId, hack.Color, hack.Reason, hack.Comment); err != nil {
		return err
	}

	return nil
}
*/
