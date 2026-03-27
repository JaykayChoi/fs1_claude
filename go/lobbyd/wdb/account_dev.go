package wdb

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"database/sql"
	"fmt"
	"fs1/common/dbe"
	"fs1/common/zapper"
	"time"

	"github.com/google/uuid"
)

func GetDevAccount(account string) (*FAccount, error) {
	const query string = `
	SELECT
		account_id, dev_account, dev_password,
		apple_id, google_id, created_device_id,
		last_login_server_id, created_dt, created_platform,
		last_login_dt, last_logout_dt, acc_play_time_sec, account_type,
		ban_status, ban_start_dt, ban_end_dt,
		hack_color, hack_reason,
		comeback_dt, login_before_comeback_dt,
		deleted_dt
	  FROM accounts WHERE dev_account = ?
	`

	res := &FAccount{}
	cdid := make([]byte, 16) // later test without making
	accPlayTimeSec := int64(0)
	var appleId, googleId sql.NullString
	var banStartDt, banEndDt, lastLoginDt, lastLogoutDt sql.NullTime
	var comebackDt, loginBeforeComebackDt, deletedDt sql.NullTime

	err := gDbe.QueryRow(query, account).Scan(&res.Id,
		&res.DevAccount, &res.DevPassword,
		&appleId, &googleId, &cdid,
		&res.LastLoginServerId, &res.CreatedTime, &res.CreatedPlatform,
		&lastLoginDt, &lastLogoutDt, &accPlayTimeSec, &res.AccountType,
		&res.BanStatus, &banStartDt, &banEndDt,
		&res.Hack.Color, &res.Hack.Reason,
		&comebackDt, &loginBeforeComebackDt,
		&deletedDt)
	if err != nil {
		return nil, err
	}

	if appleId.Valid {
		res.AppleId = appleId.String
	}
	if googleId.Valid {
		res.GoogleId = googleId.String
	}

	res.CreatedDeviceId, err = uuid.FromBytes(cdid)
	if err != nil {
		return nil, fmt.Errorf("from created_device_id : %w", err)
	}

	res.LastLoginTime = dbe.ToTime(&lastLoginDt)
	res.LastLogoutTime = dbe.ToTime(&lastLogoutDt)
	res.AccPlayTime = time.Second * time.Duration(accPlayTimeSec)
	res.BanStartTime = dbe.ToTime(&banStartDt)
	res.BanEndTime = dbe.ToTime(&banEndDt)
	res.DeletedTime = dbe.ToTime(&deletedDt)
	res.Comeback.ComebackTime = dbe.ToTime(&comebackDt)
	res.Comeback.LoginBeforeComebackTime = dbe.ToTime(&loginBeforeComebackDt)

	return res, nil
}

func CreateDevAccount(account *FAccountToCreate) error {
	const query string = `
	INSERT INTO accounts(account_id, dev_account, dev_password, created_device_id, created_platform, account_type)
	  VALUES (?, ?, ?, ?, ?, ?)
	`

	cdid, err := account.DeviceId.MarshalBinary()
	if err != nil {
		return fmt.Errorf("to created_device_id: %w", err)
	}

	zapper.Debug("Will query", "Type", "Creating dev account")

	err = gDbe.ModifySingle(query, account.Id, account.DevAccount, account.DevPassword, cdid,
		account.Platform, account.AccountType)
	return err
}
*/
