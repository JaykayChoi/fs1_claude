package cheat

import (
	"encoding/json"
	"fmt"
	"fs1/cms"
	"fs1/common/timeop"
	"fs1/common/zapper"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/wmail"
	"fs1/proto/c2l"
	"fs1/proto/co"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"
	"time"

	"github.com/gin-gonic/gin"
)

// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalCheatBackend.cs#CheatMailAsync — change both sides
// SERVER-PARITY (INTENTIONAL DIVERGENCE): handlePendingMail (cheat/pendingMail — a server
// mail_pendings delivery-queue) has no localbackend twin; localbackend has no pending pipeline, so
// CheatPendingMailAsync materializes a real mail row instead.
// handleMail creates a test mail via cheat. Supports custom CMS ID, title,
// body, attachment (JSON), and expiration behavior.
//
// ExpirationSec controls expiry:
//   - -1: set_expiry_on_attachment mode (no initial expiry; starts after receive)
//   -  0: no expiry (overrides CMS retension_sec)
//   - >0: explicit expiry in N seconds from now
//
// Attachment is a JSON string of []co.FStackDropItem, e.g.:
//
//	[{"No":1001,"Amount":10}]
//
// Empty string means no attachment (CMS attachment still applies if defined).
//
// Flow: parse -> validate cheat -> lazy-load mailbox -> parse attachment ->
// create mail -> adjust expiry per ExpirationSec -> DB save -> memory update
// -> pushd notification -> respond.
func handleMail(c *gin.Context) {
	packet := &c2l.FCheatMail{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := validateCheatInProgress(c)
	if s == nil {
		return
	}

	if _, ok := cms.Mail[packet.CmsId]; !ok {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam,
			fmt.Errorf("mail CmsId %d not found in CMS", packet.CmsId))
		return
	}

	mailbox, err := wmail.EnsureMailbox(s)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeMailLoadFailed, err)
		return
	}

	// Parse attachment JSON string to []co.FStackDropItem.
	// Empty string / invalid JSON treated as no attachment.
	var attachment []co.FStackDropItem
	if packet.Attachment != "" {
		if err := json.Unmarshal([]byte(packet.Attachment), &attachment); err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
			return
		}
	}

	// Determine set_expiry_on_attachment from ExpirationSec:
	// -1 means deferred expiry (starts after attachment receive)
	setExpiryOnAttach := packet.ExpirationSec == -1

	// Create mail with CMS-driven defaults where applicable
	mail := wmail.CreateMail(
		packet.CmsId,
		packet.Title,
		packet.Body,
		0, // bodyFmt — cheat mails use raw text
		attachment,
		setExpiryOnAttach,
	)

	// Override expiry based on ExpirationSec:
	//   -1: already handled by setExpiryOnAttach (ExpireTime stays zero)
	//    0: no expiry — clear any CMS-derived expiry
	//   >0: explicit expiry in N seconds from now
	now := timeop.UnixSecNow()
	if packet.ExpirationSec == 0 {
		mail.ExpireTime = time.Time{} // override CMS retension_sec
	} else if packet.ExpirationSec > 0 {
		mail.ExpireTime = now.Add(time.Duration(packet.ExpirationSec) * time.Second)
	}

	// DB: insert new mail row
	if err := wdb.SaveMail(s.UserId(), mail); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeMailSaveFailed, err)
		return
	}

	// Memory: add to in-memory mailbox
	mailbox.Mails[mail.Id] = mail

	// Pushd: best-effort notification for new mail
	wmail.NotifyNewMail(s.UserId(), 1)

	rtutil.Log(c,
		zapper.Int("CmsId", int(packet.CmsId)),
		zapper.String("Title", packet.Title),
		zapper.Int("ExpirationSec", int(packet.ExpirationSec)),
	)

	out := &l2c.FCheatMail{
		Mail: wmail.ToProtoMail(mail),
	}

	c.JSON(http.StatusOK, out)
}

// handlePendingMail inserts a mail into mail_pendings (not mails).
// The pending is resolved into a real mail on the user's next mail/status
// call via EnsureMailbox → ResolvePendingMails. Uses the same packet as
// cheat/mail for consistency.
//
// This tests the full pending pipeline: insert pending → pushd notify →
// client re-fetches status → server resolves pending → mail appears.
func handlePendingMail(c *gin.Context) {
	packet := &c2l.FCheatMail{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := validateCheatInProgress(c)
	if s == nil {
		return
	}

	if _, ok := cms.Mail[packet.CmsId]; !ok {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam,
			fmt.Errorf("mail CmsId %d not found in CMS", packet.CmsId))
		return
	}

	var attachment []co.FStackDropItem
	if packet.Attachment != "" {
		if err := json.Unmarshal([]byte(packet.Attachment), &attachment); err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
			return
		}
	}

	setExpiryOnAttach := packet.ExpirationSec == -1

	// Calculate expiry — same semantics as handleMail:
	//   -1: deferred expiry (setExpiryOnAttach, no initial expire_dt)
	//    0: no expiry (override CMS retension_sec)
	//   >0: explicit expiry in N seconds
	var expireTime time.Time
	if !setExpiryOnAttach && packet.ExpirationSec > 0 {
		expireTime = timeop.UnixSecNow().Add(time.Duration(packet.ExpirationSec) * time.Second)
	}

	if err := wdb.InsertPending(
		s.UserId(), packet.CmsId,
		packet.Title, packet.Body, 0,
		attachment, setExpiryOnAttach, expireTime,
	); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeMailSaveFailed, err)
		return
	}

	// Pushd: notify user that a new mail is available
	wmail.NotifyNewMail(s.UserId(), 1)

	rtutil.Log(c,
		zapper.Int("CmsId", int(packet.CmsId)),
		zapper.String("Title", packet.Title),
		zapper.String("Type", "pending"),
	)

	// Return empty success — the pending will appear as a real mail
	// on the next mail/status call.
	c.JSON(http.StatusOK, gin.H{})
}
