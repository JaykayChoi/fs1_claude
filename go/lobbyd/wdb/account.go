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

	client := session.Client()
	did, err := client.DeviceId.MarshalBinary()
	if err != nil {
		panic(err)
	}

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
