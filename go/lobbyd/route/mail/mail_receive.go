package mail

import (
	"fs1/cms"
	"fs1/common/timeop"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/common/zapper"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/witem"
	"fs1/lobbyd/world/wmail"
	"fs1/lobbyd/world/wtrack"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"
	"time"

	"github.com/gin-gonic/gin"
)

// handleReceive claims the attachment of a single mail.
// Valid from UNREAD or READ state (simplified state machine — no mandatory
// read-first). Transitions mail to REWARD_RECEIVED and grants item rewards.
//
// set_expiry_on_attachment: if the CMS mail has this flag, the mail's expiry
// timer starts NOW (retension_sec from CMS), not from creation time. This
// lets "claim your reward" mails sit in the inbox indefinitely until opened.
//
// Flow: parse -> session -> validate store/mailbox -> validate mail state ->
// resolve attachment -> build item diff -> validate diff -> DB atomic
// (items + mail state) -> memory update -> respond.
func handleReceive(c *gin.Context) {
	packet := &c2l.FMailReceive{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)

	// ValidateStoreComplete checks core store readiness (currently returns true
	// unconditionally, but called per spec for forward-compatibility)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	mailbox := s.Store().Mailbox
	if mailbox == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidState)
		return
	}

	// Validate mail exists
	mail, ok := mailbox.Mails[packet.MailId]
	if !ok {
		rtutil.JsonSerr(c, serr.CodeMailNotFound)
		return
	}

	// Validate state: must be UNREAD or READ (not already received/deleted)
	if mail.State == cms.MailStateRewardReceived {
		rtutil.JsonSerr(c, serr.CodeMailAlreadyReceived)
		return
	}
	if mail.State == cms.MailStateDeleted {
		rtutil.JsonSerr(c, serr.CodeMailNotFound)
		return
	}

	// Validate not expired
	now := timeop.UnixSecNow()
	if !mail.ExpireTime.IsZero() && mail.ExpireTime.Before(now) {
		rtutil.JsonSerr(c, serr.CodeMailExpired)
		return
	}

	// Resolve attachment items from DB attachment or CMS attachment
	attachedItems := wmail.ResolveAttachment(mail)
	if len(attachedItems) == 0 {
		rtutil.JsonSerr(c, serr.CodeMailNoAttachment)
		return
	}

	// Build item diff from attached items
	itemDiff := genv.NewItemDiff()
	for _, item := range attachedItems {
		witem.IncItemGroupToDiff(s, item, itemDiff)
	}

	// Validate diff (overflow, capacity checks)
	if err := witem.ValidateDiff(c, s, itemDiff); err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}

	// Calculate expiry for set_expiry_on_attachment mails:
	// expiry starts NOW, duration from CMS retension_sec.
	var expireTime time.Time
	if mail.SetExpiryOnAttach {
		if cmsRow, ok := cms.Mail[mail.CmsId]; ok && cmsRow.RetensionSec > 0 {
			expireTime = now.Add(time.Duration(cmsRow.RetensionSec) * time.Second)
		}
	}

	// DB: atomic batch — grant inventory items + update mail state.
	// Lock order: items -> mails (per GO_RULE.md).
	if err := wdb.ReceiveMailItems(s.UserId(), packet.MailId, expireTime, itemDiff); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeMailSaveFailed, err)
		return
	}

	// Memory: update inventory and mail state to match DB
	witem.ApplyToInventory(s, itemDiff)
	wmail.ApplyReceive(mailbox, packet.MailId, expireTime)

	// GetItem 적립 훅 (GO_RULE.md standing rule) — 첨부로 지급된 각 아이템.
	// 본 tx 는 이미 커밋됨 — 훅 실패는 로그만 남기고 응답은 성공시킨다
	if err := wtrack.AccumulateGetItems(s, attachedItems); err != nil {
		zapper.Error("Failed to accumulate get-item track on mail receive",
			"Error", err.Error(), "UserId", s.NumUserId())
	}

	out := &l2c.FMailReceive{
		ItemStatus: witem.DiffToProtoStatus(s, itemDiff, s.Store().Inven),
	}

	c.JSON(http.StatusOK, out)
}
