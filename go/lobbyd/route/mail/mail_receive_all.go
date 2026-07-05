package mail

// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalMailBackend.cs#LocalMailBackend — change both sides

import (
	"cmp"
	"fs1/cms"
	"fs1/common/timeop"
	"fs1/common/zapper"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/wcrew"
	"fs1/lobbyd/world/wfacility"
	"fs1/lobbyd/world/witem"
	"fs1/lobbyd/world/wmail"
	"fs1/lobbyd/world/wtrack"
	"fs1/proto/co"
	"fs1/proto/l2c"
	"maps"
	"net/http"
	"slices"
	"time"

	"github.com/gin-gonic/gin"
)

// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalMailBackend.cs#LocalMailBackend — change both sides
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
// per-mail (build diff -> validate -> build trackDiff -> DB tx -> memory apply)
// -> aggregate item_status + trackDiff of successes -> respond.
func handleReceiveAll(c *gin.Context) {
	s := session.Default(c)

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	mailbox := s.Store().Mailbox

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
			ItemDiff: aggregateItemDiff(s, nil),
		}
		c.JSON(http.StatusOK, out)
		return
	}

	// Per-mail receive loop. Each iteration is fully independent and mirrors the
	// single-mail handleReceive exactly: build fresh diff -> validate -> build this
	// mail's GetItem accumulation -> ONE DB tx (items + mail state + main_quests) ->
	// apply all three to memory. A failed mail is skipped (left UNRECEIVED) and
	// contributes nothing.
	//
	//   - successDiffs: applied diffs of successful mails — aggregated into the
	//     response item_status after all applies complete (so each diff's live
	//     AppliedGroup reflects the final inventory amount).
	//   - respTrack: the response TrackDiff, built by merging each successful mail's
	//     fresh per-mail trackDiff (last-writer-wins per quest/play-track key; since
	//     accumulateToMainQuestDiff chains oldCount off the LIVE store, each successive
	//     mail's value is the running cumulative post-state, so the last write is the
	//     correct aggregate). It is NOT persisted as one blob — each mail persists its
	//     OWN increment in its OWN tx (below), so respTrack is purely for the wire.
	//
	// CRITICAL ordering (two invariants that a deferred apply would break):
	//   1. Cumulative capacity: each successful mail is applied to memory IMMEDIATELY,
	//      so mail N's ValidateDiff sees the goods granted by mails 1..N-1 — two mails
	//      that each individually fit but together overflow are correctly rejected on
	//      the second. (Deferring the apply lets both pass — a storage-cap bypass.)
	//   2. No phantom accumulation: a mail's trackDiff is built off the live store and
	//      committed in the SAME tx as its items. A mail whose tx fails accumulates
	//      nothing and applies nothing — its items can never advance the quest count
	//      the DB never recorded.
	successDiffs := make([]*genv.FItemDiff, 0, len(eligible))
	respTrack := genv.NewTrackDiff()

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

		// Validate against the live inventory, which already reflects every mail
		// received earlier in this batch (each is applied immediately below) — this is
		// what enforces cumulative storage capacity. On failure: skip this mail, keep
		// it UNRECEIVED, continue to the next.
		if err := witem.ValidateDiff(c, s, itemDiff); err != nil {
			continue
		}

		// Build THIS mail's GetItem accumulation as a fresh diff off the live store
		// (which reflects prior received mails, so the running count chains correctly).
		mailTrack := genv.NewTrackDiff()
		for _, item := range attachedItems {
			if item.Row == nil || item.Amount <= 0 {
				continue
			}
			wtrack.AccumulateToDiff(s, cms.TrackingTypeGetItem, item.Amount, int(item.Row.No), 0, mailTrack)
		}

		// Part D (users.level shadow) — mail attachments are resolved by ItemNo only (no
		// ItemType filter), so THIS mail's attachment can carry cms.ExpItemNo. Detect BEFORE
		// ApplyToInventory (reads the OLD Exp total, which by now already reflects mails
		// 1..N-1 applied earlier in this loop — exactly the per-mail chaining mailTrack
		// uses) and thread THIS mail's own result into its own tx, mirroring the per-mail
		// trackDiff below (never a combined post-loop diff/write).
		var mailUserLevel *int32
		if lv, changed := witem.UserLevelDeltaFromDiff(s.Store().Inven, itemDiff); changed {
			mailUserLevel = &lv
		}

		// Single tx per mail: items + mail state + this mail's main_quests accumulation
		// (+ users.level when this mail's Exp fold crosses a threshold) commit atomically
		// (lock order users(5) < items(8) < mails(9) < main_quests(14)). A DB failure leaves
		// the mail UNRECEIVED and applies nothing — no phantom inventory, no phantom quest
		// progress, no phantom level write.
		if err := wdb.ReceiveMailItems(s.UserId(), e.mail.Id, e.expireTime, itemDiff, mailTrack, mailUserLevel); err != nil {
			zapper.Error("Failed to receive mail in receive-all batch",
				"Error", err.Error(), "UserId", s.NumUserId(), "MailId", uint64(e.mail.Id))
			continue
		}

		// Memory: mirror the committed grant + mail state + accumulation. Applying here
		// (NOT deferred) is what makes the next mail's ValidateDiff/AccumulateToDiff see
		// this mail's effect.
		witem.ApplyToInventory(s, itemDiff)
		wmail.ApplyReceive(mailbox, e.mail.Id, e.expireTime)
		wtrack.ApplyTrackDiff(s, mailTrack)
		successDiffs = append(successDiffs, itemDiff)

		// Merge this mail's accumulation into the response diff (last-writer-wins: each
		// successive mail carries the running cumulative post-state, so the final write
		// per quest/key is the aggregate the client should apply).
		if mailTrack.MainQuest != nil && mailTrack.MainQuest.Row != nil {
			respTrack.MainQuest = mailTrack.MainQuest
		}
		maps.Copy(respTrack.PlayTracks, mailTrack.PlayTracks)
	}

	out := &l2c.FMailReceiveAll{
		ItemDiff: aggregateItemDiff(s, successDiffs),
	}
	// 변경분이 있을 때만 동봉 — 각 메일이 자기 tx 로 이미 영속화했으므로 respTrack 은
	// 성공한 메일들의 누적 결과다. 변경 없으면 비워 두어 클라가 스킵한다.
	if respTrack.HasChange() {
		out.TrackDiff = genv.ToProtoTrackDiff(respTrack)
	}

	// D3: facility/crew attachments across the successful mails are aggregated into the
	// response so the client stores update in-session (ItemDiff excludes facility/crew).
	// Collected from successDiffs — the same already-applied per-mail diffs aggregateItemDiff
	// reads — so only successfully-received mails contribute, mirroring the item_diff path.
	// Omit-when-empty: a goods-only receiveAll leaves both arrays nil.
	out.Facility, out.Crew = aggregateFacilitiesCrews(successDiffs)

	c.JSON(http.StatusOK, out)
}

// aggregateFacilitiesCrews flattens the per-mail success diffs into the receiveAll
// response facility/crew arrays. Facilities are keyed by their freshly-minted
// facility_id (unique per instance, so no dedup is actually needed, but the helper
// reads each diff once like aggregateItemDiff). Crews are deduped by crew_no — a
// crew is keyed by crew_no with no per-row id, so two mails granting the same crew
// would otherwise emit it twice. Returns nil slices when nothing was granted so the
// caller's omit-when-empty intent holds.
func aggregateFacilitiesCrews(diffs []*genv.FItemDiff) ([]co.FFacility, []co.FCrew) {
	var facilities []co.FFacility
	var crews []co.FCrew
	seenCrew := make(map[cms.FCrewNo]struct{})

	for _, diff := range diffs {
		for _, f := range witem.FacilitiesFromDiff(diff) {
			facilities = append(facilities, wfacility.ToProtoFacility(f))
		}
		for _, cr := range witem.CrewsFromDiff(diff) {
			if _, ok := seenCrew[cr.No]; ok {
				continue
			}
			seenCrew[cr.No] = struct{}{}
			crews = append(crews, wcrew.ToProtoCrew(cr))
		}
	}

	return facilities, crews
}

// aggregateItemDiff flattens the per-mail success diffs into one item_diff list,
// SUMMING the signed deltas by item Id. Unlike a post-state snapshot (keep-last by
// Id), a delta is ADDITIVE: the same stackable item granted by two mails shares one
// inventory Id, so its two per-mail "+N" deltas MUST be summed to the total granted —
// keeping only the last would under-report the reward. Each per-mail diff is in the
// Applied state; ItemDiffToProtoItems emits its signed per-action deltas (and flips it
// to Packetized — called exactly once per diff here). Called AFTER all mails are
// applied. A nil/empty slice yields an empty list (the empty-eligible path).
func aggregateItemDiff(s *session.FSession, diffs []*genv.FItemDiff) []co.FItem {
	out := make([]co.FItem, 0)
	idxById := make(map[cms.FItemId]int)

	for _, diff := range diffs {
		for _, item := range witem.ItemDiffToProtoItems(s, diff) {
			if i, ok := idxById[item.Id]; ok {
				out[i].Amount += item.Amount
				continue
			}
			idxById[item.Id] = len(out)
			out = append(out, item)
		}
	}

	return out
}
