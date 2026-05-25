package genv

import (
	"fs1/cms"
	"fs1/proto/co"
	"time"
)

// FMail represents a single mail in the user's mailbox.
// Three-layer naming: DB column = _dt, Go struct = XxxTime, Proto = _us
type FMail struct {
	Id                cms.FMailId
	CmsId             cms.FMailNo
	State             cms.EMailState
	CreatedTime       time.Time   // DB: created_dt
	ReadTime          time.Time   // DB: read_dt; zero = not read
	DeletedTime       time.Time   // DB: deleted_dt; zero = not deleted
	ExpireTime        time.Time   // DB: expire_dt; zero = no expiry
	SetExpiryOnAttach bool        // if true, expiry starts after attachment received
	Title             string      // override CMS title
	TitleFormatValue  int32
	Body              string      // override CMS body
	BodyFormatValue   int32
	DbAttachment      []co.FStackDropItem // from DB mails.attachment JSON
	ConfAttachment    []*FItem            // resolved CMS items (lazy, populated by wmail)
}

// FMailbox holds all active mails for a user. Lazy-loaded on first mail/status call.
type FMailbox struct {
	Mails map[cms.FMailId]*FMail
}
