package wdb

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"database/sql"
	"errors"
	"fmt"
	"fs1/cms"
	"fs1/common/dbe"
	"time"

	"github.com/google/uuid"
)

func GetEmailAccount(email string) (*FAccount, error) {
	const query string = `
	SELECT
		a.account_id,
		a.apple_id,
		a.google_id,
		a.created_device_id,
		a.last_login_server_id,
		a.created_dt,
		a.created_platform,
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
		email_accounts e
		INNER JOIN accounts a
	ON
		e.account_id = a.account_id AND e.email = a.email
	WHERE
		e.email = ?`

	res := &FAccount{}
	cdid := make([]byte, 16) // later test without making
	accPlayTimeSec := int64(0)
	var appleId, googleId sql.NullString
	var banStartDt, banEndDt, lastLoginDt, lastLogoutDt sql.NullTime
	var comebackDt, loginBeforeComebackDt, deletedDt sql.NullTime

	err := gDbe.QueryRow(query, email).Scan(&res.Id,
		&appleId, &googleId, &cdid,
		&res.LastLoginServerId, &res.CreatedTime, &res.CreatedPlatform,
		&lastLoginDt, &lastLogoutDt, &accPlayTimeSec, &res.AccountType,
		&res.BanStatus, &banStartDt, &banEndDt,
		&res.Hack.Color, &res.Hack.Reason,
		&comebackDt, &loginBeforeComebackDt,
		&deletedDt)
	if err != nil {
		if errors.Is(err, sql.ErrNoRows) {
			return nil, nil
		}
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

	res.Email = email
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

// 다른 사람의 이메일로 code를 저장할 수 있는 취약점이 있으나 소유권 이전을 위한 의도일 수도 있으므로 허용한다
func UpsertEmailCode(email string, code string, fail_count int) error {
	const query = `
		INSERT INTO email_accounts (email, code, fail_count, updated_dt)
		VALUES (?, ?, ?, CURRENT_TIMESTAMP)
		ON DUPLICATE KEY UPDATE
			code = VALUES(code),
			fail_count = VALUES(fail_count),
			updated_dt = CURRENT_TIMESTAMP;
    `

	return gDbe.ModifyN(1, query, email, code, fail_count)
}

func LoadEmailCode(email string) (string, int, time.Time, error) {
	const query = `
		SELECT code, fail_count, updated_dt FROM email_accounts WHERE email = ?;
	`

	var code string
	var fail_count int
	var updatedDt time.Time

	err := gDbe.QueryRow(query, email).Scan(&code, &fail_count, &updatedDt)
	if err != nil {
		if err == sql.ErrNoRows {
			return "", 0, updatedDt, nil
		}
		return "", 0, updatedDt, err
	}

	return code, fail_count, updatedDt, nil
}

func UpdateEmailLink(email string, accountId cms.FAccountId) error {
	const aQuery string = `
		UPDATE accounts SET email = ? WHERE account_id = ?
	`
	const bQuery = `
		UPDATE email_accounts
		SET account_id = ?, updated_dt = CURRENT_TIMESTAMP
		WHERE email = ?
	`

	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	batch.ModifySingle(aQuery, email, accountId)
	batch.ModifySingle(bQuery, accountId, email)
	return batch.End()
}
*/
