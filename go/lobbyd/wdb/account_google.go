package wdb

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"database/sql"
	"errors"
	"fmt"
	"fs1/cms"
	"fs1/common/dbe"
	"fs1/common/zapper"
	"fs1/proto/co"
	"time"

	"github.com/google/uuid"
)

func GetGoogleAccount(googleId string) (*FAccount, error) {
	const query string = `
SELECT
	a.account_id,
	a.apple_id,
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
	google_accounts g
	INNER JOIN accounts a ON g.account_id = a.account_id
WHERE
	g.google_id = ?;
`

	res := &FAccount{}
	cdid := make([]byte, 16) // later test without making
	accPlayTimeSec := int64(0)
	var appleId sql.NullString
	var banStartDt, banEndDt, lastLoginDt, lastLogoutDt sql.NullTime
	var comebackDt, loginBeforeComebackDt, deletedDt sql.NullTime

	err := gDbe.QueryRow(query, googleId).Scan(&res.Id,
		&appleId, &cdid,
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

	res.CreatedDeviceId, err = uuid.FromBytes(cdid)
	if err != nil {
		return nil, fmt.Errorf("from created_device_id : %w", err)
	}

	res.GoogleId = googleId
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

func CreateGoogleAccount(account *FAccountToCreate) error {
	const aQuery string = `
	INSERT INTO accounts(account_id, google_id, created_device_id, created_platform, account_type) VALUES (?, ?, ?, ?, ?)
	`

	const bQuery string = `
	INSERT INTO google_accounts(google_id, account_id) VALUES (?, ?)
	`

	cdid, err := account.DeviceId.MarshalBinary()
	if err != nil {
		return fmt.Errorf("to created_device_id: %w", err)
	}

	zapper.Debug("Will query", "Type", "Creating google account")

	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	batch.ModifySingle(aQuery, account.Id, account.GoogleId, cdid, account.Platform, account.AccountType)
	batch.ModifySingle(bQuery, account.GoogleId, account.Id)
	return batch.End()
}

func GetGoogleAccountSummary(googleId string) (*co.FAccountSummary, bool, error) {
	const getAccountIdQuery = `
		SELECT a.account_id, a.deleted_dt
		FROM google_accounts g
		INNER JOIN accounts a ON g.account_id = a.account_id
		WHERE g.google_id = ?
	`

	var accountId int
	var deletedDt sql.NullTime
	isDeleted := false

	err := gDbe.QueryRow(getAccountIdQuery, googleId).Scan(&accountId, &deletedDt)
	if err != nil {
		if errors.Is(err, sql.ErrNoRows) {
			return nil, false, nil
		}
		return nil, false, err
	}

	if deletedDt.Valid {
		isDeleted = true
	}

	// 가장 높은 lv를 가진 user_id 조회
	const getTopUserIdQuery = `
		SELECT u.user_id
		FROM users u
		JOIN heroes h ON u.user_id = h.user_id
		WHERE u.account_id = ? AND h.lv IS NOT NULL
		ORDER BY h.lv DESC
		LIMIT 1
	`

	var userId sql.NullInt32
	err = gDbe.QueryRow(getTopUserIdQuery, accountId).Scan(&userId)
	if err != nil && !errors.Is(err, sql.ErrNoRows) {
		return nil, false, err
	}

	res := &co.FAccountSummary{}
	res.AccountId = cms.FAccountId(accountId)

	if userId.Valid {
		res.UserId = cms.FUserId(userId.Int32)

		// 해당 유저의 닉네임, 레벨, 스테이지 조회
		const getUserInfoQuery = `
			SELECT n.nickname, h.lv, adv.difficulty, adv.highest_stage_no
			FROM users u
			LEFT JOIN nicknames n ON n.user_id = u.user_id
			LEFT JOIN heroes h ON h.user_id = u.user_id
			LEFT JOIN adventures adv ON adv.user_id = u.user_id
			WHERE u.user_id = ?
			LIMIT 1
		`

		var nickname sql.NullString
		var lv, difficulty, stageNo sql.NullInt32

		err = gDbe.QueryRow(getUserInfoQuery, userId.Int32).Scan(&nickname, &lv, &difficulty, &stageNo)
		if err != nil && !errors.Is(err, sql.ErrNoRows) {
			return nil, false, err
		}

		if nickname.Valid {
			res.Nickname = nickname.String
		}
		if lv.Valid {
			res.HeroLv = lv.Int32
		}
		if difficulty.Valid {
			res.StageDifficulty = difficulty.Int32
		}
		if stageNo.Valid {
			res.HighestStageNo = cms.FAdvStageNo(stageNo.Int32)
		}
	}

	return res, isDeleted, nil
}

func UpdateGoogleLink(googleId string, accountId cms.FAccountId) error {
	const aQuery string = `
	UPDATE accounts
	JOIN google_accounts ON accounts.account_id = google_accounts.account_id
	SET accounts.google_id = 0 WHERE google_accounts.google_id = ?
	`

	const bQuery string = `
	UPDATE accounts SET google_id = ? WHERE account_id = ?
	`

	const cQuery string = `
	INSERT INTO google_accounts(google_id, account_id) VALUES(?, ?) ON DUPLICATE KEY UPDATE
	account_id = VALUES(account_id), updated_dt = CURRENT_TIMESTAMP()
	`

	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	batch.Modify(aQuery, googleId)
	batch.ModifySingle(bQuery, googleId, accountId)
	batch.ModifyN(1, cQuery, googleId, accountId)
	return batch.End()
}
*/
