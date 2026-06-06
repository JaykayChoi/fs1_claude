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
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"
	"time"

	"github.com/gin-gonic/gin"
)

// handleReceiveAll claims attachments from ALL eligible mails in one call.
// Eligible: state is UNREAD or READ, has attachment, not expired.
// All item rewards are combined into a single diff and applied atomically.
//
// Flow: session -> validate store/mailbox -> collect eligible mails ->
// resolve all attachments -> build combined item diff -> validate diff ->
// DB atomic batch (items + all mail states) -> memory update -> respond.
func handleReceiveAll(c *gin.Context) {
	s := session.Default(c)

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	mailbox := s.Store().Mailbox
	if mailbox == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidState)
		return
	}

	now := timeop.UnixSecNow()

	// Collect eligible mails: UNREAD or READ, has attachment, not expired
	type eligibleMail struct {
		mail       *genv.FMail
		expireTime time.Time // non-zero only for set_expiry_on_attachment
	}
	var eligible []eligibleMail

	for _, mail := range mailbox.Mails {
		// Only UNREAD or READ mails can have their attachment claimed
		if mail.State != cms.MailStateUnread && mail.State != cms.MailStateRead {
			continue
		}

		// Skip mails without attachment
		if !wmail.HasAttachment(mail) {
			continue
		}

		// Skip expired mails
		if !mail.ExpireTime.IsZero() && mail.ExpireTime.Before(now) {
			continue
		}

		// Calculate expiry for set_expiry_on_attachment mails
		var expireTime time.Time
		if mail.SetExpiryOnAttach {
			if cmsRow, ok := cms.Mail[mail.CmsId]; ok && cmsRow.RetensionSec > 0 {
				expireTime = now.Add(time.Duration(cmsRow.RetensionSec) * time.Second)
			}
		}

		eligible = append(eligible, eligibleMail{mail: mail, expireTime: expireTime})
	}

	// Cap batch size to mailbox capacity to bound transaction size.
	// If more eligible mails exist, the client must call again.
	if len(eligible) > int(cms.MailboxSize) {
		eligible = eligible[:cms.MailboxSize]
	}

	// Nothing to receive — return empty success
	if len(eligible) == 0 {
		out := &l2c.FMailReceiveAll{
			ItemStatus: witem.DiffToProtoStatus(s, genv.NewItemDiff(), s.Store().Inven),
		}
		c.JSON(http.StatusOK, out)
		return
	}

	// Resolve all attachments and build combined item diff
	// (allItems: GetItem 적립 훅에 메일 전체의 지급 아이템을 전달하기 위해 수집)
	itemDiff := genv.NewItemDiff()
	allItems := make([]*genv.FItem, 0)
	for _, e := range eligible {
		attachedItems := wmail.ResolveAttachment(e.mail)
		for _, item := range attachedItems {
			witem.IncItemGroupToDiff(s, item, itemDiff)
		}
		allItems = append(allItems, attachedItems...)
	}

	// Validate combined diff (overflow, capacity checks)
	if err := witem.ValidateDiff(c, s, itemDiff); err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}

	// Build wdb batch entries for all eligible mails
	entries := make([]wdb.FMailReceiveEntry, len(eligible))
	for i, e := range eligible {
		entries[i] = wdb.FMailReceiveEntry{
			MailId:     e.mail.Id,
			ExpireTime: e.expireTime,
		}
	}

	// DB: atomic batch — grant all inventory items + update all mail states.
	// Lock order: items -> mails (per GO_RULE.md).
	if err := wdb.ReceiveAllMailItems(s.UserId(), entries, itemDiff); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	// Memory: update inventory and mail states to match DB
	witem.ApplyToInventory(s, itemDiff)
	for _, e := range eligible {
		wmail.ApplyReceive(mailbox, e.mail.Id, e.expireTime)
	}

	// GetItem 적립 훅 (GO_RULE.md standing rule) — 수령한 모든 메일의 지급 아이템.
	// 본 tx 는 이미 커밋됨 — 훅 실패는 로그만 남기고 응답은 성공시킨다
	if err := wtrack.AccumulateGetItems(s, allItems); err != nil {
		zapper.Error("Failed to accumulate get-item track on mail receive all",
			"Error", err.Error(), "UserId", s.NumUserId())
	}

	out := &l2c.FMailReceiveAll{
		ItemStatus: witem.DiffToProtoStatus(s, itemDiff, s.Store().Inven),
	}

	c.JSON(http.StatusOK, out)
}
