package wmail

// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/World/LocalMailWorld.cs#LocalMailWorld — change both sides

import (
	"encoding/json"
	"fs1/cms"
	"fs1/common/sqflake"
	"fs1/common/timeop"
	"fs1/common/zapper"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/subsys/notifier"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/witem"
	"fs1/proto/co"
	"time"
)

var gIdGen *sqflake.FGen

// Init initializes the sqflake ID generator for mail IDs.
// Must be called from world.Init after gconf.SqflakeNodeId is populated.
func Init() {
	gIdGen = sqflake.NewGen(gconf.SqflakeNodeId)
}

// GenId generates a new unique mail ID via sqflake.
func GenId() cms.FMailId {
	return cms.FMailId(gIdGen.Next())
}

// CreateMail creates a new FMail from explicit parameters.
// Generates sqflake ID, sets state UNREAD, calculates expiry from CMS retension_sec.
// If setExpiryOnAttach is true, does NOT set initial expiry (zero ExpireTime);
// expiry starts after attachment is received.
func CreateMail(cmsId cms.FMailNo, title, body string, bodyFmt int32,
	attachment []co.FStackDropItem, setExpiryOnAttach bool) *genv.FMail {

	now := timeop.UnixSecNow()
	mail := &genv.FMail{
		Id:                GenId(),
		CmsId:             cmsId,
		State:             cms.MailStateUnread,
		CreatedTime:       now,
		SetExpiryOnAttach: setExpiryOnAttach,
		Title:             title,
		Body:              body,
		BodyFormatValue:   bodyFmt,
		DbAttachment:      attachment,
	}

	// Calculate expiry from CMS retension_sec, unless expiry is deferred
	// until attachment is received (setExpiryOnAttach).
	if !setExpiryOnAttach {
		if row, ok := cms.Mail[cmsId]; ok && row.RetensionSec > 0 {
			mail.ExpireTime = now.Add(time.Duration(row.RetensionSec) * time.Second)
		}
	}

	return mail
}

// CreateMailFromCms creates a mail with only cms_id set. Title, body,
// attachment are left empty in the DB — the read path (ToProtoMail)
// resolves them from CMS at display time. This follows the UWO
// convention where DB fields are override-only: populated only when
// a specific mail instance needs custom content (e.g. cheat, admin,
// event reward with personalized amounts).
func CreateMailFromCms(mailRow *cms.FMailRow) *genv.FMail {
	return CreateMail(
		mailRow.No,
		"",  // title — empty, CMS fallback at read time
		"",  // body — empty, CMS fallback at read time
		0,   // bodyFmt
		nil, // attachment — empty, CMS fallback at read time
		false,
	)
}

// rawAttachment returns the raw []co.FStackDropItem for a mail.
// Priority: mail.DbAttachment first; if empty, parse cms.Mail[cmsId].Attachment.
// Returns nil if no attachment exists.
func rawAttachment(mail *genv.FMail) []co.FStackDropItem {
	if len(mail.DbAttachment) > 0 {
		return mail.DbAttachment
	}
	row, ok := cms.Mail[mail.CmsId]
	if !ok {
		return nil
	}
	s := row.Attachment
	if s == "" || s == "null" || s == "[]" {
		return nil
	}
	var items []co.FStackDropItem
	if err := json.Unmarshal([]byte(s), &items); err != nil {
		return nil
	}
	return items
}

// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/World/LocalMailWorld.cs#LocalMailWorld — change both sides
// ResolveAttachment resolves a mail's attachment items to genv.FItem with CMS row pointers.
// Priority: mail.DbAttachment > cms.Mail[cmsId].Attachment
// Returns empty slice if no attachment. Caches result in mail.ConfAttachment.
func ResolveAttachment(mail *genv.FMail) []*genv.FItem {
	// Return cached result if already resolved
	if mail.ConfAttachment != nil {
		return mail.ConfAttachment
	}

	raw := rawAttachment(mail)
	if len(raw) == 0 {
		mail.ConfAttachment = make([]*genv.FItem, 0)
		return mail.ConfAttachment
	}

	items := make([]*genv.FItem, 0, len(raw))
	for _, src := range raw {
		row := cms.Item[src.No]
		if row == nil {
			continue
		}
		item := &genv.FItem{
			Row:    row,
			Amount: int(src.Amount),
			Lv:     int(src.Lv),
		}
		// Unique-type attachment (first user: the auction's buy/cancel mail delivery —
		// the escrowed instance rides the attachment as lv + raw opt JSON): amount is
		// always 1 and the opt string is decoded back into the instance state so the
		// grant pipeline (IncItemGroupToDiff) reconstructs the exact item. An empty opt
		// falls back to the row's default opt, mirroring cheat/newUniqueItem.
		if cms.IsUniqueType(row.ItemType) {
			item.Amount = 1
			if src.Opt != "" {
				optObj, err := witem.UnmarshalUniqueItemOpt(src.Opt, row)
				if err != nil {
					zapper.Warn("Mail attachment carries corrupt unique opt — entry skipped",
						"MailId", mail.Id, "ItemNo", src.No, "Error", err)
					continue
				}
				item.Opt = optObj
			} else {
				item.Opt = witem.TryNewSimpleUniqueItemOpt(row)
				if item.Opt == nil {
					continue
				}
			}
		}
		items = append(items, item)
	}

	mail.ConfAttachment = items
	return items
}

// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/World/LocalMailWorld.cs#LocalMailWorld — change both sides
// HasAttachment returns true if the mail has any attachment (DB or CMS).
// Cheap check — does not parse CMS attachment JSON, only checks for non-empty string.
func HasAttachment(mail *genv.FMail) bool {
	if len(mail.DbAttachment) > 0 {
		return true
	}
	row, ok := cms.Mail[mail.CmsId]
	if !ok {
		return false
	}
	s := row.Attachment
	return s != "" && s != "null" && s != "[]"
}

// ResolvePendingMails loads and resolves pending mails during lazy-load.
// Assigns sqflake IDs, writes resolved mails to the mails table, invalidates
// pending rows. Sends pushd notification if any mails were resolved.
func ResolvePendingMails(userId cms.FUserId, mailbox *genv.FMailbox) error {
	pendingMails, pendingIds, err := wdb.LoadPendings(userId)
	if err != nil {
		return err
	}
	if len(pendingMails) == 0 {
		return nil
	}

	// Assign sqflake IDs to each resolved mail (wdb.LoadPendings returns
	// mails with State=UNREAD already set, but no ID).
	for _, mail := range pendingMails {
		mail.Id = GenId()
	}

	// Atomically insert resolved mails and invalidate pending rows
	if err := wdb.ResolvePendings(userId, pendingMails, pendingIds); err != nil {
		return err
	}

	// Add resolved mails to in-memory mailbox
	for _, mail := range pendingMails {
		mailbox.Mails[mail.Id] = mail
	}

	// Best-effort pushd notification for new mail arrival
	NotifyNewMail(userId, len(pendingMails))

	return nil
}

// EnsureMailbox returns the session's mailbox, lazy-loading from DB on first
// call. On subsequent calls the cached mailbox is returned, but pending mails
// are still resolved — external systems (GM mail, event rewards) can insert
// into mail_pendings while the session is alive.
func EnsureMailbox(s genv.ISession) (*genv.FMailbox, error) {
	if s.Store().Mailbox == nil {
		mailbox, err := LoadMailbox(s.UserId())
		if err != nil {
			return nil, err
		}
		s.Store().Mailbox = mailbox
		return mailbox, nil
	}

	// Mailbox already cached — still check for new pending mails that may
	// have arrived since the last call (e.g. GM grant, event reward).
	if err := ResolvePendingMails(s.UserId(), s.Store().Mailbox); err != nil {
		return nil, err
	}
	return s.Store().Mailbox, nil
}

// LoadMailbox lazy-loads the mailbox: load mails from DB + resolve pendings.
// Returns a fully populated FMailbox ready for use.
func LoadMailbox(userId cms.FUserId) (*genv.FMailbox, error) {
	mailbox, err := wdb.LoadMails(userId)
	if err != nil {
		return nil, err
	}

	if err := ResolvePendingMails(userId, mailbox); err != nil {
		return nil, err
	}

	return mailbox, nil
}

// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/World/LocalMailWorld.cs#LocalMailWorld — change both sides
// ApplyRead updates in-memory mail states to READ.
// Only transitions mails that are currently UNREAD; skips others.
func ApplyRead(mailbox *genv.FMailbox, mailIds []cms.FMailId, readTime time.Time) {
	for _, id := range mailIds {
		mail, ok := mailbox.Mails[id]
		if !ok {
			continue
		}
		if mail.State != cms.MailStateUnread {
			continue
		}
		mail.State = cms.MailStateRead
		mail.ReadTime = readTime
	}
}

// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/World/LocalMailWorld.cs#LocalMailWorld — change both sides
// ApplyReceive updates in-memory mail state to REWARD_RECEIVED.
// If expireTime is non-zero, also sets the mail's expiry (for set_expiry_on_attachment).
func ApplyReceive(mailbox *genv.FMailbox, mailId cms.FMailId, expireTime time.Time) {
	mail, ok := mailbox.Mails[mailId]
	if !ok {
		return
	}
	mail.State = cms.MailStateRewardReceived
	if !expireTime.IsZero() {
		mail.ExpireTime = expireTime
	}
}

// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/World/LocalMailWorld.cs#LocalMailWorld — change both sides
// SERVER-PARITY (INTENTIONAL DIVERGENCE): go hard-deletes the entry (delete(mailbox.Mails, id))
// while localbackend soft-deletes (state=Deleted, row kept, filtered in ToStatusDtos) — localbackend
// keeps the row for model integrity; the localbackend mirror note is at LocalMailWorld.cs#ApplyDelete.
// ApplyDelete removes mails from the in-memory mailbox.
func ApplyDelete(mailbox *genv.FMailbox, mailIds []cms.FMailId) {
	for _, id := range mailIds {
		delete(mailbox.Mails, id)
	}
}

// ToProtoMail converts a single in-memory FMail to proto co.FMail for client response.
// Resolves CMS fields: sender_name, sender_profile from cms.Mail[cmsId].
// Falls back to CMS title/body if mail.Title/Body is empty.
// Converts time.Time -> Unix epoch seconds for proto _unix_sec fields.
func ToProtoMail(mail *genv.FMail) co.FMail {
	// CMS row lookup for sender info and title/body fallback
	var senderName, senderProfile string
	title := mail.Title
	body := mail.Body
	if cmsRow, ok := cms.Mail[mail.CmsId]; ok {
		senderName = cmsRow.SenderName
		senderProfile = cmsRow.SenderProfile
		if title == "" {
			title = cmsRow.Title
		}
		if body == "" {
			body = cmsRow.Body
		}
	}

	// Convert time.Time -> Unix epoch seconds; zero time -> 0
	var createdUnixSec, readUnixSec, expireUnixSec int64
	if !mail.CreatedTime.IsZero() {
		createdUnixSec = mail.CreatedTime.Unix()
	}
	if !mail.ReadTime.IsZero() {
		readUnixSec = mail.ReadTime.Unix()
	}
	if !mail.ExpireTime.IsZero() {
		expireUnixSec = mail.ExpireTime.Unix()
	}

	// Resolve attachment items for display (raw No/Amount for client)
	attachedItems := rawAttachment(mail)

	return co.FMail{
		MailId:                mail.Id,
		CmsId:                 mail.CmsId,
		State:                 mail.State,
		CreatedUnixSec:        createdUnixSec,
		ReadUnixSec:           readUnixSec,
		ExpireUnixSec:         expireUnixSec,
		SetExpiryOnAttachment: mail.SetExpiryOnAttach,
		Title:                 title,
		Body:                  body,
		BodyFormatValue:       mail.BodyFormatValue,
		AttachedItems:         attachedItems,
		SenderName:            senderName,
		SenderProfile:         senderProfile,
	}
}

// ToProtoMails converts in-memory mailbox to proto FMail slice for client response.
// Delegates per-mail conversion to ToProtoMail. Skips deleted mails defensively.
func ToProtoMails(mailbox *genv.FMailbox) []co.FMail {
	result := make([]co.FMail, 0, len(mailbox.Mails))

	for _, mail := range mailbox.Mails {
		// Skip deleted mails (should not be in mailbox, but defensive)
		if mail.State == cms.MailStateDeleted {
			continue
		}
		// Filter expired mails at read time — the in-memory cache may hold
		// mails whose expire_dt has passed since they were loaded from DB.
		if !mail.ExpireTime.IsZero() && mail.ExpireTime.Before(timeop.UnixSecNow()) {
			continue
		}
		result = append(result, ToProtoMail(mail))
	}

	return result
}

// NotifyNewMail sends a pushd notification for new mail (best-effort).
// Logs a warning on error but does not propagate it — mail delivery must
// not fail because of notification infrastructure issues.
func NotifyNewMail(userId cms.FUserId, mailCount int) {
	if mailCount <= 0 {
		return
	}
	if err := notifier.SendNewMailNotification(userId, int32(mailCount)); err != nil {
		zapper.Warn("NotifyNewMail failed",
			"UserId", userId, "MailCount", mailCount, "Error", err)
	}
}
