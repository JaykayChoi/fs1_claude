package mail

// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalMailBackend.cs#LocalMailBackend — change both sides

import (
	"fs1/cms"
	"fs1/common/timeop"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/wmail"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalMailBackend.cs#LocalMailBackend — change both sides
// handleRead marks one or more mails as READ.
// Only transitions UNREAD -> READ; mails already in READ or later states
// are silently skipped (idempotent). This matches wmail.ApplyRead behavior.
//
// Flow: parse -> session -> validate mailbox loaded -> filter UNREAD mails
// -> DB update per mail -> memory update -> respond.
func handleRead(c *gin.Context) {
	packet := &c2l.FMailRead{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	// Write APIs require mailbox to be pre-loaded via mail/status
	mailbox := s.Store().Mailbox

	now := timeop.UnixSecNow()

	// Collect valid UNREAD mail IDs for DB update.
	// Invalid or non-UNREAD mails are silently skipped (idempotent).
	var readIds []cms.FMailId
	for _, mailId := range packet.MailIds {
		mail, ok := mailbox.Mails[mailId]
		if !ok {
			continue
		}
		if mail.State != cms.MailStateUnread {
			continue
		}
		readIds = append(readIds, mailId)
	}

	// DB: atomically update all mails to READ state with read_dt
	if err := wdb.UpdateMailsRead(s.UserId(), readIds, now); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeMailSaveFailed, err)
		return
	}

	// Memory: update in-memory state to match DB
	wmail.ApplyRead(mailbox, readIds, now)

	out := &l2c.FMailRead{}
	c.JSON(http.StatusOK, out)
}
