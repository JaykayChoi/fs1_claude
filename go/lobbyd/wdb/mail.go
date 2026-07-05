package wdb

import (
	"database/sql"
	"encoding/json"
	"errors"
	"fmt"
	"fs1/cms"
	"fs1/common/dbe"
	"fs1/common/timeop"
	"fs1/common/zapper"
	"fs1/lobbyd/genv"
	"fs1/proto/co"
	"strings"
	"time"
)

// FMailReceiveEntry holds per-mail data for batch receive.
// ExpireTime is non-zero only if the mail has set_expiry_on_attachment.
type FMailReceiveEntry struct {
	MailId     cms.FMailId
	ExpireTime time.Time
}

// LoadMails loads all non-deleted, non-expired mails for a user.
// Filters out expired mails (expire_dt IS NOT NULL AND expire_dt < NOW()) at the
// DB level and parses the attachment JSON column into []co.FStackDropItem.
func LoadMails(userId cms.FUserId) (*genv.FMailbox, error) {
	const query string = `
	SELECT id, cms_id, state, created_dt, read_dt, deleted_dt, expire_dt,
	       set_expiry_on_attachment, title, body, body_format_value, attachment
	FROM mails
	WHERE user_id = ? AND state != ? AND (expire_dt IS NULL OR expire_dt >= NOW())
	`

	mailbox := &genv.FMailbox{Mails: make(map[cms.FMailId]*genv.FMail)}

	rows, err := gDbe.Query(query, userId, cms.MailStateDeleted)
	if err != nil {
		if errors.Is(err, sql.ErrNoRows) {
			return mailbox, nil
		}
		return nil, err
	}
	defer rows.Close()

	for rows.Next() {
		mail := &genv.FMail{}
		var readDt, deletedDt, expireDt sql.NullTime
		var setExpiryRaw int8
		var bodyFmt sql.NullInt32
		var title, body sql.NullString
		var attachmentJson sql.NullString

		if err := rows.Scan(
			&mail.Id, &mail.CmsId, &mail.State, &mail.CreatedTime,
			&readDt, &deletedDt, &expireDt,
			&setExpiryRaw, &title, &body, &bodyFmt,
			&attachmentJson,
		); err != nil {
			return nil, err
		}

		mail.ReadTime = dbe.ToTime(&readDt)
		mail.DeletedTime = dbe.ToTime(&deletedDt)
		mail.ExpireTime = dbe.ToTime(&expireDt)
		mail.SetExpiryOnAttach = setExpiryRaw != 0
		if title.Valid {
			mail.Title = title.String
		}
		if body.Valid {
			mail.Body = body.String
		}
		if bodyFmt.Valid {
			mail.BodyFormatValue = bodyFmt.Int32
		}
		mail.DbAttachment = parseAttachmentJson(attachmentJson)

		mailbox.Mails[mail.Id] = mail
	}

	return mailbox, rows.Err()
}

// SaveMail inserts a new mail row via INSERT ON DUPLICATE KEY UPDATE.
// Marshals DbAttachment to JSON for the attachment column.
func SaveMail(userId cms.FUserId, mail *genv.FMail) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	saveMailBatch(userId, mail, batch)

	return batch.End()
}

// saveMailBatch adds a mail INSERT to an existing batch for compound transactions.
func saveMailBatch(userId cms.FUserId, mail *genv.FMail, batch dbe.IBatch) {
	builder := dbe.NewInsUpdBuilder("mails", []string{
		"user_id", "id", "cms_id", "state", "created_dt", "read_dt", "deleted_dt",
		"expire_dt", "set_expiry_on_attachment", "title",
		"body", "body_format_value", "attachment", "updated_dt",
	})

	// Nullable datetime columns — pass nil for zero time
	var readDt, deletedDt, expireDt any
	if !mail.ReadTime.IsZero() {
		readDt = mail.ReadTime
	}
	if !mail.DeletedTime.IsZero() {
		deletedDt = mail.DeletedTime
	}
	if !mail.ExpireTime.IsZero() {
		expireDt = mail.ExpireTime
	}

	var setExpiry int8
	if mail.SetExpiryOnAttach {
		setExpiry = 1
	}

	// Nullable format value — pass nil for zero (no format override)
	var bodyFmt any
	if mail.BodyFormatValue != 0 {
		bodyFmt = mail.BodyFormatValue
	}

	// Nil-coalesce title and body so CMS-only mails store NULL (not
	// empty string ''). The override-only convention: DB fields are
	// populated only when overriding CMS defaults; NULL means "use CMS".
	var title, body any
	if mail.Title != "" {
		title = mail.Title
	}
	if mail.Body != "" {
		body = mail.Body
	}

	attachmentJson := marshalAttachmentJson(mail.DbAttachment)

	curTime := timeop.UnixSecNow()

	builder.AddValues(
		userId, mail.Id, mail.CmsId, mail.State, mail.CreatedTime,
		readDt, deletedDt, expireDt,
		setExpiry, title, body, bodyFmt,
		attachmentJson, curTime,
	)
	builder.AddUpdate("updated_dt = VALUES(updated_dt)")

	if builder.RowCount() > 0 {
		query, vals := builder.Build()
		batch.ModifyN(builder.RowCount(), query, vals...)
	}
}

// UpdateMailsRead marks multiple mails as READ with read_dt in a single atomic batch.
func UpdateMailsRead(userId cms.FUserId, mailIds []cms.FMailId, readTime time.Time) error {
	if len(mailIds) == 0 {
		return nil
	}

	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	curTime := timeop.UnixSecNow()
	for _, mailId := range mailIds {
		// State-guarded transition (Unread → Read ONLY). The caller filters to Unread mails
		// from its in-memory mailbox, but that snapshot is per-session: during a dup-login
		// window (kick failure) a second session's stale snapshot could otherwise DOWNGRADE a
		// RewardReceived mail back to Read — making its attachment claimable again. The guard
		// makes the DB the backstop: a non-Unread row matches 0 rows, ModifySingle then fails
		// the batch and the whole update rolls back.
		batch.ModifySingle(
			`UPDATE mails SET state = ?, read_dt = ?, updated_dt = ?
			 WHERE user_id = ? AND id = ? AND state = ?`,
			cms.MailStateRead, readTime, curTime, userId, mailId, cms.MailStateUnread,
		)
	}

	return batch.End()
}

// updateMailReceivedBatch adds a mail state update to REWARD_RECEIVED in the given batch.
// If expireTime is non-zero, also sets expire_dt (for set_expiry_on_attachment mails).
//
// State-guarded transition ((Unread|Read) → RewardReceived ONLY). The route validates the
// state from its in-memory mailbox, but that snapshot is per-session: during a dup-login
// window (kick failure) two live sessions each see the mail as claimable and both would
// commit the unconditional UPDATE — granting the attachment (and its GetItem quest
// accumulation) TWICE. The guard makes the DB the backstop: an already-received or deleted
// row matches 0 rows, ModifySingle fails the batch, and the whole tx — item grant, mail
// state, main_quests — rolls back for the loser.
func updateMailReceivedBatch(userId cms.FUserId, mailId cms.FMailId, expireTime time.Time, batch dbe.IBatch) {
	curTime := timeop.UnixSecNow()
	if !expireTime.IsZero() {
		batch.ModifySingle(
			`UPDATE mails SET state = ?, expire_dt = ?, updated_dt = ?
			 WHERE user_id = ? AND id = ? AND state IN (?, ?)`,
			cms.MailStateRewardReceived, expireTime, curTime, userId, mailId,
			cms.MailStateUnread, cms.MailStateRead,
		)
	} else {
		batch.ModifySingle(
			`UPDATE mails SET state = ?, updated_dt = ?
			 WHERE user_id = ? AND id = ? AND state IN (?, ?)`,
			cms.MailStateRewardReceived, curTime, userId, mailId,
			cms.MailStateUnread, cms.MailStateRead,
		)
	}
}

// ReceiveMailItems atomically saves inventory diff and updates mail state to REWARD_RECEIVED.
// If expireTime is non-zero, also sets expire_dt (for set_expiry_on_attachment mails).
// trackDiff is the GetItem accumulation riding this same tx (nil-safe); single-mail
// receive passes the per-call diff, and receiveAll's per-mail loop passes EACH mail's
// FRESH per-mail diff (each carries the running cumulative post-state off the live store,
// so every mail's quest progress commits atomically with its own items — see
// route/mail/mail_receive_all.go).
//
// userLevel is the nil-safe Part-D users.level write (from witem.UserLevelDeltaFromDiff):
// mail attachments are resolved by ItemNo only (wmail.ResolveAttachment applies no
// ItemType filter), so an attachment CAN carry cms.ExpItemNo — this is a live Exp-fold
// site, not a theoretical one. Appended FIRST (users rank 5, before items(8)) so it
// commits in the same tx as this mail's grant; receiveAll's per-mail loop passes EACH
// mail's own detector result, mirroring the per-mail trackDiff.
//
// DB lock order: users(5) → items (via saveInventoryBatch) → mails → main_quests.
func ReceiveMailItems(userId cms.FUserId, mailId cms.FMailId, expireTime time.Time,
	itemDiff *genv.FItemDiff, trackDiff *genv.FTrackDiff, userLevel *int32) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	// users(5) first (lock order) — Part-D level shadow. Nil-safe no-op otherwise.
	appendUserLevelUpdate(batch, userId, userLevel)

	saveInventoryBatch(userId, itemDiff, batch)
	updateMailReceivedBatch(userId, mailId, expireTime, batch)

	// main_quests last (lock order). Nil-safe no-op when no track accumulation rides this mail.
	saveTrackDiffBatch(userId, trackDiff, batch)

	return batch.End()
}

// ReceiveAllMailItems atomically saves inventory diff and updates multiple mails to REWARD_RECEIVED.
// DB lock order: items (via saveInventoryBatch) → mails.
func ReceiveAllMailItems(userId cms.FUserId, entries []FMailReceiveEntry, itemDiff *genv.FItemDiff) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	saveInventoryBatch(userId, itemDiff, batch)

	for _, entry := range entries {
		updateMailReceivedBatch(userId, entry.MailId, entry.ExpireTime, batch)
	}

	return batch.End()
}

// DeleteMails marks mails as DELETED with deleted_dt using a batch update.
func DeleteMails(userId cms.FUserId, mailIds []cms.FMailId, deletedTime time.Time) error {
	if len(mailIds) == 0 {
		return nil
	}

	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	curTime := timeop.UnixSecNow()
	for _, mailId := range mailIds {
		batch.ModifySingle(
			`UPDATE mails SET state = ?, deleted_dt = ?, updated_dt = ? WHERE user_id = ? AND id = ?`,
			cms.MailStateDeleted, deletedTime, curTime, userId, mailId,
		)
	}

	return batch.End()
}

// InsertPending inserts a single pending mail row. Used by cheat/pendingmail
// and future admin/event systems. The pending will be resolved into a real
// mail on the user's next mail/status call (EnsureMailbox → ResolvePendingMails).
func InsertPending(userId cms.FUserId, cmsId cms.FMailNo, title, body string, bodyFmt int32, attachment []co.FStackDropItem, setExpiryOnAttach bool, expireTime time.Time) error {
	var setExpiry int8
	if setExpiryOnAttach {
		setExpiry = 1
	}

	var titleVal, bodyVal any
	if title != "" {
		titleVal = title
	}
	if body != "" {
		bodyVal = body
	}

	var bodyFmtVal any
	if bodyFmt != 0 {
		bodyFmtVal = bodyFmt
	}

	var expireDt any
	if !expireTime.IsZero() {
		expireDt = expireTime
	}

	attachmentJson := marshalAttachmentJson(attachment)

	const query = `INSERT INTO mail_pendings (user_id, cms_id, expire_dt, set_expiry_on_attachment, title, body, body_format_value, attachment) VALUES (?, ?, ?, ?, ?, ?, ?, ?)`
	return gDbe.ModifySingle(query, userId, cmsId, expireDt, setExpiry, titleVal, bodyVal, bodyFmtVal, attachmentJson)
}

// LoadPendings loads all valid pending mails for a user.
// Returns: resolved FMail slice (sqflake IDs NOT yet assigned — caller assigns),
// pending DB IDs for invalidation.
func LoadPendings(userId cms.FUserId) ([]*genv.FMail, []int64, error) {
	const query string = `
	SELECT id, cms_id, created_dt, expire_dt, set_expiry_on_attachment,
	       title, body, body_format_value, attachment
	FROM mail_pendings
	WHERE user_id = ? AND is_valid = 1 AND (expire_dt IS NULL OR expire_dt >= NOW())
	`

	var mails []*genv.FMail
	var pendingIds []int64

	rows, err := gDbe.Query(query, userId)
	if err != nil {
		if errors.Is(err, sql.ErrNoRows) {
			return mails, pendingIds, nil
		}
		return nil, nil, err
	}
	defer rows.Close()

	for rows.Next() {
		mail := &genv.FMail{}
		var pendingId int64
		var expireDt sql.NullTime
		var setExpiryRaw int8
		var bodyFmt sql.NullInt32
		var title, body sql.NullString
		var attachmentJson sql.NullString

		if err := rows.Scan(
			&pendingId, &mail.CmsId, &mail.CreatedTime, &expireDt,
			&setExpiryRaw, &title, &body, &bodyFmt,
			&attachmentJson,
		); err != nil {
			return nil, nil, err
		}

		mail.ExpireTime = dbe.ToTime(&expireDt)
		mail.SetExpiryOnAttach = setExpiryRaw != 0
		mail.State = cms.MailStateUnread
		if title.Valid {
			mail.Title = title.String
		}
		if body.Valid {
			mail.Body = body.String
		}
		if bodyFmt.Valid {
			mail.BodyFormatValue = bodyFmt.Int32
		}
		mail.DbAttachment = parseAttachmentJson(attachmentJson)

		mails = append(mails, mail)
		pendingIds = append(pendingIds, pendingId)
	}

	return mails, pendingIds, rows.Err()
}

// ResolvePendings atomically inserts resolved mails into the mails table and
// invalidates pending rows (is_valid = 0). Each resolved mail must already have
// its sqflake ID assigned by the caller.
// DB lock order: mails → mail_pendings.
func ResolvePendings(userId cms.FUserId, mails []*genv.FMail, pendingIds []int64) error {
	if len(mails) == 0 {
		return nil
	}

	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	// Insert resolved mails
	for _, mail := range mails {
		saveMailBatch(userId, mail, batch)
	}

	// Invalidate pending rows using parameterized IN clause
	if len(pendingIds) > 0 {
		placeholders := strings.Repeat("?,", len(pendingIds))
		placeholders = placeholders[:len(placeholders)-1] // trim trailing comma
		query := fmt.Sprintf("UPDATE mail_pendings SET is_valid = 0 WHERE id IN (%s)", placeholders)
		args := make([]any, len(pendingIds))
		for i, id := range pendingIds {
			args[i] = id
		}
		batch.ModifyN(len(pendingIds), query, args...)
	}

	return batch.End()
}

// parseAttachmentJson defensively parses the attachment JSON column.
// Handles NULL, empty string, "null", and "[]" as empty slice.
func parseAttachmentJson(raw sql.NullString) []co.FStackDropItem {
	if !raw.Valid || raw.String == "" || raw.String == "null" || raw.String == "[]" {
		return nil
	}

	var items []co.FStackDropItem
	if err := json.Unmarshal([]byte(raw.String), &items); err != nil {
		zapper.Warn("parseAttachmentJson failed", "Json", raw.String, "Error", err)
		return nil
	}
	return items
}

// marshalAttachmentJson serializes the attachment slice to JSON for DB storage.
// Returns nil (DB NULL) if the slice is empty.
func marshalAttachmentJson(items []co.FStackDropItem) any {
	if len(items) == 0 {
		return nil
	}
	data, err := json.Marshal(items)
	if err != nil {
		zapper.Warn("marshalAttachmentJson failed", "Error", err)
		return nil
	}
	return string(data)
}
