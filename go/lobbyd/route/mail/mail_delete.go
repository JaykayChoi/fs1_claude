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
// handleDelete soft-deletes one or more mails (sets state to DELETED).
// Rejects deletion if any mail has an unreceived attachment — the user
// must call receive first to claim rewards, then delete.
//
// Flow: parse -> session -> validate mailbox loaded -> validate each mail
// (exists, not deleted, no unreceived attachment) -> DB batch update ->
// memory update -> respond.
func handleDelete(c *gin.Context) {
	packet := &c2l.FMailDelete{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	mailbox := s.Store().Mailbox

	// Validate all mails before making any changes (fail-fast on first error)
	for _, mailId := range packet.MailIds {
		mail, ok := mailbox.Mails[mailId]
		if !ok {
			rtutil.JsonSerr(c, serr.CodeMailNotFound)
			return
		}

		// Cannot delete already-deleted mails
		if mail.State == cms.MailStateDeleted {
			rtutil.JsonSerr(c, serr.CodeMailNotFound)
			return
		}

		// Reject if mail has unreceived attachment — user must receive first.
		// Only REWARD_RECEIVED state means the attachment was already claimed.
		if mail.State != cms.MailStateRewardReceived && wmail.HasAttachment(mail) {
			rtutil.JsonSerr(c, serr.CodeMailHasAttachment)
			return
		}
	}

	now := timeop.UnixSecNow()

	// DB: batch-delete all mails (sets state=DELETED, deleted_dt=now)
	if err := wdb.DeleteMails(s.UserId(), packet.MailIds, now); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeMailSaveFailed, err)
		return
	}

	// Memory: remove mails from in-memory mailbox
	wmail.ApplyDelete(mailbox, packet.MailIds)

	out := &l2c.FMailDelete{}
	c.JSON(http.StatusOK, out)
}
