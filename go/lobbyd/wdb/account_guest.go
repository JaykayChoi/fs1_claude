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

func GetGuestAccount(deviceId uuid.UUID) (*FAccount, error) {
	const query string = `
	SELECT
		a.account_id,
		a.apple_id,
		a.google_id,
		a.created_dt,
		a.created_platform,
		a.last_login_server_id,
		a.last_login_dt,
		a.last_logout_dt,
		a.acc_play_time_sec,
		a.account_type,
		a.ban_status,
		a.ban_start_dt,
		a.ban_end_dt,
		a.hack_color,
		a.hack_reason,
		a.comeback_dt,
		a.login_before_comeback_dt,
		a.deleted_dt
	FROM
	  accounts a,
		guests g
	WHERE
	  g.device_id = ? AND g.account_id = a.account_id
	`

	res := &FAccount{}
	cdid, err := deviceId.MarshalBinary()
	if err != nil {
		return nil, fmt.Errorf("to device_id: %w", err)
	}
	accPlayTimeSec := int64(0)
	var appleId, googleId sql.NullString
	var banStartDt, banEndDt, lastLoginDt, lastLogoutDt sql.NullTime
	var comebackDt, loginBeforeComebackDt, deletedDt sql.NullTime

	err = gDbe.QueryRow(query, cdid).Scan(&res.Id,
		&appleId, &googleId,
		&res.CreatedTime, &res.CreatedPlatform,
		&res.LastLoginServerId, &lastLoginDt, &lastLogoutDt, &accPlayTimeSec, &res.AccountType,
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

	res.CreatedDeviceId = deviceId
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

func CreateGuestAccount(account *FAccountToCreate) error {
	const aQuery string = `
	INSERT INTO accounts(account_id, created_device_id, created_platform, account_type) VALUES (?, ?, ?, ?)
	`

	const bQuery string = `
	INSERT INTO guests(device_id, account_id) VALUES (?, ?)
	`

	cdid, err := account.DeviceId.MarshalBinary()
	if err != nil {
		return fmt.Errorf("to created_device_id: %w", err)
	}

	zapper.Debug("Will query", "Type", "Creating guest account")

	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	batch.ModifySingle(aQuery, account.Id, cdid, account.Platform, account.AccountType)
	batch.ModifySingle(bQuery, cdid, account.Id)
	return batch.End()
}
*/
