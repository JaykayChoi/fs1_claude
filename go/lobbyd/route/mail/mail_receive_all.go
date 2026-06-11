package mail

import (
	"cmp"
	"fs1/cms"
	"fs1/common/timeop"
	"fs1/common/zapper"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/witem"
	"fs1/lobbyd/world/wmail"
	"fs1/lobbyd/world/wtrack"
	"fs1/proto/co"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"
	"slices"
	"time"

	"github.com/gin-gonic/gin"
)

// handleReceiveAll claims attachments from ALL eligible mails in one call.
// Eligible: state is UNREAD or READ, has attachment, not expired.
//
// Per-mail transaction model (Phase 3): each mail is received independently —
// build its own fresh diff → ValidateDiff → per-mail DB tx → apply to memory.
// This is required by the storage capacity gate: a single combined diff/tx would
// be all-or-nothing, so one over-capacity mail would block the whole batch.
// Instead, a mail that fails validation (capacity overflow, item limit, etc.)
// stays UNRECEIVED and the loop continues to the next mail. Only SUCCESSFUL
// mails contribute to the response item_status and the GetItem accumulation hook.
//
// Ordering matters for cumulative capacity: mails are processed sequentially and
// each ApplyToInventory mutates the in-memory inventory, so mail N's validation
// sees the goods already granted by mails 1..N-1. Each diff is built fresh from
// its own attachment so a failed mail never poisons a later mail's diff.
//
// Flow: session -> validate store/mailbox -> collect eligible mails ->
// per-mail (build diff -> validate -> DB tx -> memory apply) -> aggregate
// item_status of successes -> GetItem hook once over all granted items -> respond.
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

	// Sort by mail id before truncating so WHICH mails are processed is
	// deterministic and client-predictable. mailbox.Mails is a map, so the
	// collection order above follows Go's randomized map iteration; without this
	// sort the surviving 50 would differ run-to-run for the same mailbox state.
	slices.SortFunc(eligible, func(a, b eligibleMail) int {
		return cmp.Compare(uint64(a.mail.Id), uint64(b.mail.Id))
	})

	// Cap batch size to mailbox capacity to bound transaction count.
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

	// Per-mail receive loop. Each iteration is fully independent: a failed mail
	// is skipped (left UNRECEIVED) and does not abort the batch.
	//   - allItems: granted items of SUCCESSFUL mails only — fed once to the
	//     GetItem accumulation hook after the loop (GO_RULE.md standing rule).
	//   - successDiffs: applied diffs of successful mails — aggregated into the
	//     response item_status after all applies complete (so each diff's live
	//     AppliedGroup reflects the final inventory amount).
	allItems := make([]*genv.FItem, 0)
	successDiffs := make([]*genv.FItemDiff, 0, len(eligible))

	for _, e := range eligible {
		attachedItems := wmail.ResolveAttachment(e.mail)
		if len(attachedItems) == 0 {
			continue
		}

		// Build a FRESH diff per mail so a failed mail cannot poison later state.
		itemDiff := genv.NewItemDiff()
		for _, item := range attachedItems {
			witem.IncItemGroupToDiff(s, item, itemDiff)
		}

		// Validate this mail's diff alone (overflow, storage capacity, etc.).
		// On failure: skip this mail, keep it UNRECEIVED, continue to the next.
		if err := witem.ValidateDiff(c, s, itemDiff); err != nil {
			continue
		}

		// DB: per-mail atomic tx — grant inventory items + update this mail state.
		// Lock order: items -> mails (per GO_RULE.md). Reuses the single-receive
		// wdb shape (ReceiveMailItems) rather than the combined batch.
		if err := wdb.ReceiveMailItems(s.UserId(), e.mail.Id, e.expireTime, itemDiff); err != nil {
			// A DB failure on one mail leaves it UNRECEIVED; log and continue so
			// the remaining mails still get a chance. Memory is untouched for this
			// mail (apply happens only after a successful tx below).
			zapper.Error("Failed to receive mail in receive-all batch",
				"Error", err.Error(), "UserId", s.NumUserId(), "MailId", uint64(e.mail.Id))
			continue
		}

		// Memory: update inventory and mail state to match DB (only on success).
		witem.ApplyToInventory(s, itemDiff)
		wmail.ApplyReceive(mailbox, e.mail.Id, e.expireTime)

		allItems = append(allItems, attachedItems...)
		successDiffs = append(successDiffs, itemDiff)
	}

	// GetItem 적립 훅 (GO_RULE.md standing rule) — 성공한 메일의 지급 아이템만.
	// 각 메일 tx 는 이미 커밋됨 — 훅 실패는 로그만 남기고 응답은 성공시킨다.
	if err := wtrack.AccumulateGetItems(s, allItems); err != nil {
		zapper.Error("Failed to accumulate get-item track on mail receive all",
			"Error", err.Error(), "UserId", s.NumUserId())
	}

	out := &l2c.FMailReceiveAll{
		ItemStatus: aggregateItemStatus(s, successDiffs),
	}

	c.JSON(http.StatusOK, out)
}

// aggregateItemStatus flattens the per-mail success diffs into one item_status
// list, deduped by item Id. The same stackable item granted by two mails shares
// one live inventory group, so any of its proto entries already carries the
// final amount; keeping the last occurrence is correct and matches the previous
// single-combined-diff behavior (one entry per item, final amount). Called only
// AFTER all mails are applied so AppliedGroup amounts are final.
func aggregateItemStatus(s *session.FSession, diffs []*genv.FItemDiff) []co.FItem {
	if len(diffs) == 0 {
		return witem.DiffToProtoStatus(s, genv.NewItemDiff(), s.Store().Inven)
	}

	// idxById tracks where each item Id already sits in out, so a later diff's
	// entry for the same item replaces the earlier (final-amount) one.
	out := make([]co.FItem, 0)
	idxById := make(map[cms.FItemId]int)

	for _, diff := range diffs {
		for _, item := range witem.DiffToProtoStatus(s, diff, s.Store().Inven) {
			if i, ok := idxById[item.Id]; ok {
				out[i] = item
				continue
			}
			idxById[item.Id] = len(out)
			out = append(out, item)
		}
	}

	return out
}
