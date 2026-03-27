package wdb

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"database/sql"
	"encoding/json"
	"fmt"
	"fs1/cms"
	"fs1/common/dbe"
	"fs1/common/zapper"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
	"fs1/proto/co"
	"strings"
	"time"
)

type FMailToSave struct {
	MailId     cms.FMailId
	Origin     cms.EMailOrigin
	OriginNo   int
	OriginData int
	SentTime   time.Time

	// Origin specific fields
	MailRow          *cms.FMailRow
	ShopRow          *cms.FShopRow
	RankingRewardRow *cms.FRankingRewardRow
	GmMail           *genv.FGmMail
}

type FGmMailToSend struct {
	UserId         cms.FUserId
	HeaderTexts    []co.FLocalText
	BodyTexts      []co.FLocalText
	HeaderTextNo   cms.FTextNo
	BodyTextNo     cms.FTextNo
	Items          []co.FStackDropItem
	SendStartTime  time.Time
	SendExpireTime time.Time
}

func SendSystemMails(userId cms.FUserId, dbMails []*FMailToSave) (int64, error) {
	if len(dbMails) == 0 {
		return 0, nil
	}

	const baseQuery string = `
		INSERT INTO mails (user_id, mail_id, origin_no, state, sent_dt)
		VALUES %s
	`

	placeholders := []string{}
	args := make([]interface{}, 0, len(dbMails)*5)

	for _, mail := range dbMails {
		placeholders = append(placeholders, "(?, ?, ?, ?, ?)")
		args = append(args, userId,
			mail.MailId, mail.MailRow.No, cms.MailStateCreated, mail.SentTime)
	}

	query := fmt.Sprintf(baseQuery, strings.Join(placeholders, ", "))

	return gDbe.Modify(query, args...)
}

// MoveDeletedMails는 삭제된 시스템 메일을 일정 기간이 지난 후 처리합니다.
// 발송 만료 시간이 기준 날짜(MailRemovalThresholdDays)보다 이전인 메일들을 mail_histories로 이동합니다.
func MoveDeletedMails() error {
	// 기준 날짜를 구합니다. (예: 현재 날짜에서 MailRemovalThresholdDays만큼 뺀 날짜)
	removeRefDate := time.Now().AddDate(0, 0, -gconf.MailConfig.MailRemovalThresholdDays)

	if err := MoveDeletedNotSystemMails(removeRefDate); err != nil {
		return err
	}

	// 삭제에서 제외할 메일의 cms 번호를 가져옵니다.
	skipNos := GetAvailableSystemMailNos(removeRefDate)

	// 삭제된 메일들 중 skipNos에 해당하지 않는 메일들을 mails에서 mail_histories로 이동합니다.
	return MoveDeletedSystemMailsWithSkipNos(skipNos)
}

func MoveDeletedNotSystemMails(refDate time.Time) error {
	queryInsert := `
		INSERT INTO mail_histories
			(user_id, mail_id, mail_origin, origin_no, origin_data, sent_dt, rewarded_dt, deleted_dt)
		SELECT
			m.user_id, m.mail_id, m.mail_origin, m.origin_no, m.origin_data,
			m.sent_dt, m.rewarded_dt, m.deleted_dt
		FROM mails m
		WHERE m.state = ? AND m.mail_origin != ? AND m.deleted_dt < ?
	`
	queryDelete := `
		DELETE FROM mails
		WHERE state = ? AND mail_origin != ? AND deleted_dt < ?
	`

	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	batch.Modify(queryInsert, cms.MailStateDeleted, cms.MailOriginSystem, refDate)
	batch.Modify(queryDelete, cms.MailStateDeleted, cms.MailOriginSystem, refDate)

	return batch.End()
}

// MoveDeletedSystemMailsWithSkipNos 주어진 mail no 배열을 제외하고,
// 삭제된 상태의 메일을 mail_histories 테이블로 이동시키고, mails 테이블에서 삭제합니다.
func MoveDeletedSystemMailsWithSkipNos(skipNos []cms.FMailNo) error {
	queryInsert := `
		INSERT INTO mail_histories
			(user_id, mail_id, mail_origin, origin_no, origin_data, sent_dt, rewarded_dt, deleted_dt)
		SELECT
			m.user_id, m.mail_id, m.mail_origin, m.origin_no, m.origin_data,
			m.sent_dt, m.rewarded_dt, m.deleted_dt
		FROM mails m
		WHERE m.state = ? AND m.mail_origin = ?
	`
	queryDelete := `
		DELETE FROM mails
		WHERE state = ? AND mail_origin = ?
	`

	args := []interface{}{cms.MailStateDeleted, cms.MailOriginSystem}

	if len(skipNos) > 0 {
		// skipNos 배열이 비어 있지 않으면, IN 절을 추가
		placeholders := make([]string, len(skipNos))
		for i := range skipNos {
			placeholders[i] = "?"
			args = append(args, skipNos[i])
		}
		placeholderStr := strings.Join(placeholders, ", ")

		// 쿼리 포맷팅
		queryInsert += fmt.Sprintf(" AND m.origin_no NOT IN (%s);", placeholderStr)
		queryDelete += fmt.Sprintf(" AND origin_no NOT IN (%s);", placeholderStr)
	} else {
		// skipNos가 비어 있으면 NOT IN 절을 사용하지 않음
		queryInsert += ";"
		queryDelete += ";"
	}

	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	batch.Modify(queryInsert, args...)
	batch.Modify(queryDelete, args...)

	return batch.End()
}

func GetAvailableSystemMailNos(refTime time.Time) []cms.FMailNo {
	ret := make([]cms.FMailNo, 0)

	for _, row := range cms.Mail {
		if row.MailSendExpireDate.Before(refTime) {
			continue
		}
		ret = append(ret, row.No)
	}
	return ret
}

func GetMails(userId cms.FUserId, mailbox *genv.FMailbox) error {
	const query string = `
	SELECT mail_id, mail_origin, origin_no, origin_data, state, sent_dt, rewarded_dt, deleted_dt
	FROM mails
	WHERE user_id = ? ORDER BY sent_dt ASC
	`
	rows, err := gDbe.Query(query, userId)
	if err != nil {
		return err
	}
	defer rows.Close()

	for rows.Next() {
		mail := &genv.FMailEx{}
		var ori, on, od int
		var sentTime, rewardedTime, deletedTime sql.NullTime

		// Execute the query
		err := rows.Scan(&mail.MailId, &ori, &on, &od,
			&mail.State, &sentTime, &rewardedTime, &deletedTime)
		if err != nil {
			return err
		}

		if err := interpretMailOrigin(ori, on, od, mail); err != nil {
			return err
		}

		if !sentTime.Valid {
			return fmt.Errorf("mails table has invalid sent time")
		}
		mail.SentTime = sentTime.Time

		if rewardedTime.Valid {
			mail.RewardedTime = rewardedTime.Time
		}

		if deletedTime.Valid {
			mail.DeletedTime = deletedTime.Time
		}

		mailbox.Mails.Set(mail.MailId, mail)
	}

	return rows.Err()
}

func ReceiveMailItems(userId cms.FUserId, mailId cms.FMailId, diff *genv.FItemDiff, curTime time.Time) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	saveInventoryBatch(userId, diff, batch)
	setMailItemsAsRewardedBatch(userId, mailId, curTime, batch)

	return batch.End()
}

func ReceiveMailAllItems(userId cms.FUserId, mailIds []cms.FMailId, diff *genv.FItemDiff, curTime time.Time) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	saveInventoryBatch(userId, diff, batch)
	setMailAllItemsAsRewardedBatch(userId, mailIds, curTime, batch)

	return batch.End()
}

func DeleteMails(userId cms.FUserId, deletedTime time.Time) (int64, error) {
	const query string = `
	UPDATE mails
	SET state = ?, deleted_dt = ?
	WHERE user_id = ? AND state = ?
	`

	return gDbe.Modify(query, cms.MailStateDeleted, deletedTime, userId, cms.MailStateRewarded)
}

func DeleteMail(userId cms.FUserId, mailId cms.FMailId, deletedTime time.Time) error {
	const query string = `
	UPDATE mails SET state = ?, deleted_dt = ? WHERE user_id = ? AND mail_id = ?
	`
	return gDbe.ModifySingle(query, cms.MailStateDeleted, deletedTime, userId, mailId)
}

func SendGmMail(gmMail *FGmMailToSend) error {
	const query string = `
	INSERT INTO gm_mails
		(user_id, headers, bodies, header_text_no, body_text_no, items, send_start_dt, send_expire_dt)
	VALUES (?, ?, ?, ?, ?, ?, ?, ?)
	`

	htj, err := json.Marshal(gmMail.HeaderTexts)
	if err != nil {
		return fmt.Errorf("failed to marshal header texts: %w", err)
	}
	btj, err := json.Marshal(gmMail.BodyTexts)
	if err != nil {
		return fmt.Errorf("failed to marshal body texts: %w", err)
	}
	aij, err := json.Marshal(gmMail.Items)
	if err != nil {
		return fmt.Errorf("failed to marshal items: %w", err)
	}

	return gDbe.ModifySingle(query,
		gmMail.UserId,
		htj,
		btj,
		gmMail.HeaderTextNo,
		gmMail.BodyTextNo,
		aij,
		gmMail.SendStartTime,
		gmMail.SendExpireTime,
	)
}

func GetGmMails(userId cms.FUserId, lastBroadcastMailId int) ([]*genv.FGmMail, error) {
	const query string = `
	SELECT user_id, mail_id, headers, bodies, header_text_no, body_text_no, items, sent_dt
	FROM gm_mails
	WHERE
	  (user_id = ? OR (user_id = 0 AND mail_id > ?)) AND
		is_mailed = 0 AND
		(send_start_dt <= CURRENT_TIMESTAMP() AND send_expire_dt >= CURRENT_TIMESTAMP())
	ORDER BY mail_id ASC
	`

	rows, err := gDbe.Query(query, userId, lastBroadcastMailId)
	if err != nil {
		return nil, err
	}
	defer rows.Close()

	var gmMails []*genv.FGmMail

	for rows.Next() {
		var htj, btj, aij string
		var uid, htn, btn int

		gmMail := &genv.FGmMail{}

		err := rows.Scan(&uid, &gmMail.Id, &htj, &btj, &htn, &btn, &aij, &gmMail.SentTime)
		if err != nil {
			return nil, err
		}

		if err := loadGmMail(gmMail, uid, htn, btn, htj, btj, aij); err != nil {
			zapper.Error("Failed to load GM mail", "UserId", int(userId),
				"MailId", gmMail.Id, "Error", err)
			gmMail.LoadErr = err
		}

		gmMails = append(gmMails, gmMail)
	}

	return gmMails, rows.Err()
}

func MailGmMail(userId cms.FUserId, mail *FMailToSave) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	if mail.GmMail.IsBroadcast {
		updateLastBroadcastMailIdBatch(userId, mail.GmMail.Id, batch)
		sendMailBatch(userId, mail, batch)
	} else {
		sendMailBatch(userId, mail, batch)
		changeGmMailMailedBatch(userId, mail.GmMail.Id, cms.GmMailedYes, batch)
	}

	return batch.End()
}

func ChangeGmMailMailed(userId cms.FUserId, mailId int, mailed cms.EGmMailed) error {
	batch := gDbe.NewImmedate()

	changeGmMailMailedBatch(userId, mailId, mailed, batch)

	return batch.End()
}

func ChangeGmBroadcastMailMailed(userId cms.FUserId, mailId int, mailed cms.EGmMailed) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	updateLastBroadcastMailIdBatch(userId, mailId, batch)
	changeGmBroadcastMailMailedBatch(mailId, mailed, batch)

	return batch.End()
}

func setMailItemsAsRewardedBatch(userId cms.FUserId, mailId cms.FMailId,
	receivedTime time.Time, batch dbe.IBatch) {

	const query = `
	UPDATE mails
	SET state = ?, rewarded_dt = ?
	WHERE user_id = ? AND mail_id = ?;
	`

	batch.Modify(query, cms.MailStateRewarded, receivedTime, userId, mailId)
}

func setMailAllItemsAsRewardedBatch(userId cms.FUserId, mailIds []cms.FMailId,
	receivedTime time.Time, batch dbe.IBatch) {

	reqCnt := len(mailIds)

	if reqCnt == 0 {
		return
	}

	baseQuery := `
	UPDATE mails
	SET state = ?, rewarded_dt = ?
	WHERE user_id = ? AND mail_id IN (%s)
	`

	// IN 절에 들어갈 ?를 위한 placeholders
	placeholders := make([]string, len(mailIds))
	args := make([]interface{}, len(mailIds)+3)

	args[0] = cms.MailStateRewarded
	args[1] = receivedTime
	args[2] = userId

	// mail_id 배열을 placeholders에 채우고, args에 mailId 값을 추가
	for i, mailId := range mailIds {
		placeholders[i] = "?" // IN 절의 ? 자리 채우기
		args[i+3] = mailId    // args 배열에 mailId 추가
	}

	query := fmt.Sprintf(baseQuery, strings.Join(placeholders, ", "))

	batch.ModifyN(reqCnt, query, args...)
}

func sendMailBatch(userId cms.FUserId, dbMail *FMailToSave, batch dbe.IBatch) {
	const query string = `
		INSERT INTO mails (user_id, mail_id, mail_origin, origin_no, origin_data, state, sent_dt)
		VALUES (?, ?, ?, ?, ?, ?, ?)
	`

	batch.ModifySingle(query, userId, dbMail.MailId, dbMail.Origin,
		dbMail.OriginNo, dbMail.OriginData, cms.MailStateCreated, dbMail.SentTime)
}

func changeGmMailMailedBatch(userId cms.FUserId, mailId int, mailed cms.EGmMailed,
	batch dbe.IBatch) {

	const query string = `
	UPDATE gm_mails
	SET is_mailed = ?, updated_dt = CURRENT_TIMESTAMP()
	WHERE user_id = ? AND mail_id = ?
	`

	if userId.IsInvalid() {
		zapper.Error("Invalid update for gm_mails", "UserId", int(userId),
			"MailId", mailId, "Mailed", mailed)
		batch.Raise(fmt.Errorf("Invalid userId %d for gm_mails", userId))
		return
	}

	batch.ModifySingle(query, mailed, userId, mailId)
}

func changeGmBroadcastMailMailedBatch(mailId int, mailed cms.EGmMailed, batch dbe.IBatch) {
	const query string = `
	UPDATE gm_mails
	SET is_mailed = ?, updated_dt = CURRENT_TIMESTAMP()
	WHERE user_id = 0 AND mail_id = ?
	`

	batch.Modify(query, mailed, mailId)
}

func getGmMailById(id int) (*genv.FGmMail, error) {
	const query string = `
	SELECT user_id, headers, bodies, header_text_no, body_text_no, items, sent_dt
	FROM gm_mails
	WHERE mail_id = ?
	`

	gmMail := &genv.FGmMail{Id: id}
	var uid, htn, btn int
	var htj, btj, aij string

	err := gDbe.QueryRow(query, id).Scan(&uid, &htj, &btj, &htn, &btn, &aij, &gmMail.SentTime)
	if err != nil {
		return nil, err
	}

	if err := loadGmMail(gmMail, uid, htn, btn, htj, btj, aij); err != nil {
		return nil, fmt.Errorf("failed to load GM mail id %d: %w", id, err)
	}

	return gmMail, nil
}

func loadGmMail(gmMail *genv.FGmMail, uid, htn, btn int, htj, btj, aij string) error {
	if uid == 0 {
		gmMail.IsBroadcast = true
	} else {
		gmMail.IsBroadcast = false
	}

	if err := unmarshalGmMail(gmMail, htj, btj, aij); err != nil {
		return err
	}

	if err := setTextRowOfGmMail(gmMail, htn, btn); err != nil {
		return err
	}

	if err := evalGmMailUseTextNo(gmMail); err != nil {
		return err
	}

	return nil
}

func unmarshalGmMail(mail *genv.FGmMail, headers, bodies, items string) error {
	if err := json.Unmarshal([]byte(headers), &mail.HeaderTexts); err != nil {
		return fmt.Errorf("failed to unmarshal header texts: %w", err)
	}
	if err := json.Unmarshal([]byte(bodies), &mail.BodyTexts); err != nil {
		return fmt.Errorf("failed to unmarshal body texts: %w", err)
	}
	if err := json.Unmarshal([]byte(items), &mail.DbItems); err != nil {
		return fmt.Errorf("failed to unmarshal items: %w", err)
	}
	return nil
}

func setTextRowOfGmMail(mail *genv.FGmMail, headerTextNo, bodyTextNo int) error {
	if headerTextNo != 0 {
		mail.HeaderTextRow = cms.Text[cms.FTextNo(headerTextNo)]
		if mail.HeaderTextRow == nil {
			return fmt.Errorf("invalid header text no %d in gm_mails", headerTextNo)
		}
	}

	if bodyTextNo != 0 {
		mail.BodyTextRow = cms.Text[cms.FTextNo(bodyTextNo)]
		if mail.BodyTextRow == nil {
			return fmt.Errorf("invalid body text no %d in gm_mails", bodyTextNo)
		}
	}

	return nil
}

func evalGmMailUseTextNo(mail *genv.FGmMail) error {
	if mail.HeaderTextRow != nil && mail.BodyTextRow != nil {
		mail.UseTextNo = true
		return nil
	}

	if len(mail.HeaderTexts) > 0 && len(mail.BodyTexts) > 0 {
		mail.UseTextNo = false
		return nil
	}

	return fmt.Errorf("failed to evaluate gm mail header/body")
}

func interpretMailOrigin(originType, originNo, originData int, mail *genv.FMailEx) error {
	mail.Origin = cms.EMailOrigin(originType)
	switch mail.Origin {
	case cms.MailOriginSystem:
		mailNo := cms.FMailNo(originNo)
		if mailNo.IsInvalid() {
			return fmt.Errorf("mails table has invalid mail no: %d", mailNo)
		}
		mail.MailRow = cms.Mail[mailNo]
		if mail.MailRow == nil {
			return fmt.Errorf("mails table has invalid mail no: %d", mailNo)
		}
	case cms.MailOriginShop:
		shopNo := cms.FShopNo(originNo)
		if shopNo.IsInvalid() {
			return fmt.Errorf("mails table has invalid shop no: %d", shopNo)
		}
		mail.ShopRow = cms.Shop[shopNo]
		if mail.ShopRow == nil {
			return fmt.Errorf("mails table has invalid shop no: %d", shopNo)
		}
		mail.OriginData = originData
	case cms.MailOriginRanking:
		rewardNo := cms.FRankingRewardNo(originNo)
		if rewardNo.IsInvalid() {
			return fmt.Errorf("mails table has invalid ranking reward no: %d", rewardNo)
		}
		mail.RankingRewardRow = cms.RankingReward[rewardNo]
		if mail.RankingRewardRow == nil {
			return fmt.Errorf("mails table has invalid ranking reward no: %d", rewardNo)
		}
	case cms.MailOriginGm:
		gmMail, err := getGmMailById(originNo)
		if err != nil {
			return fmt.Errorf("failed to get GM mail by mail_id %d: %w", originNo, err)
		}
		mail.GmMail = gmMail
	default:
		return fmt.Errorf("mails table has invalid origin: %d", originType)
	}

	return nil
}
*/
