package mail

// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalMailBackend.cs#LocalMailBackend — change both sides

import (
	"fs1/cms"
	"fs1/common/timeop"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/wcrew"
	"fs1/lobbyd/world/wfacility"
	"fs1/lobbyd/world/witem"
	"fs1/lobbyd/world/wmail"
	"fs1/lobbyd/world/wtrack"
	"fs1/proto/c2l"
	"fs1/proto/co"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"
	"time"

	"github.com/gin-gonic/gin"
)

// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalMailBackend.cs#LocalMailBackend — change both sides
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

	// GetItem 적립 (GO_RULE.md standing rule) — 첨부로 지급된 각 아이템. 단일 트랜잭션:
	// trackDiff 를 미리 만들어 ReceiveMailItems 의 동일 tx 에 동봉(예전 별도 tx 의
	// AccumulateGetItems 제거), tx 성공 후 메모리에 반영한다.
	trackDiff := genv.NewTrackDiff()
	for _, item := range attachedItems {
		if item.Row == nil || item.Amount <= 0 {
			continue
		}
		wtrack.AccumulateToDiff(s, cms.TrackingTypeGetItem, item.Amount, int(item.Row.No), 0, trackDiff)
	}

	// Part D (users.level shadow) — an attachment can carry cms.ExpItemNo (attachments are
	// resolved by ItemNo only, no ItemType filter), so detect a level change BEFORE
	// ApplyToInventory (reads the OLD Exp total from memory) and thread it into the
	// tx-owning Save so it commits in the same tx as the grant.
	var userLevel *int32
	if lv, changed := witem.UserLevelDeltaFromDiff(s.Store().Inven, itemDiff); changed {
		userLevel = &lv
	}

	// DB: atomic batch — grant inventory items + update mail state + main_quests accumulation.
	// Lock order: users -> items -> mails -> main_quests (per GO_RULE.md).
	if err := wdb.ReceiveMailItems(s.UserId(), packet.MailId, expireTime, itemDiff, trackDiff, userLevel); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeMailSaveFailed, err)
		return
	}

	// Memory: update inventory and mail state to match DB
	witem.ApplyToInventory(s, itemDiff)
	wmail.ApplyReceive(mailbox, packet.MailId, expireTime)
	wtrack.ApplyTrackDiff(s, trackDiff)

	// item_diff: the granted attachment items as a SIGNED DELTA (positive grants), the
	// same shape every other grant handler uses (harvest / quest reward / produced items).
	// The client applies it additively to ItemStore AND opens the 보상 획득 reward popup
	// from it (RewardPopupClassification). Post-state (DiffToProtoStatus) was the legacy
	// japchae shape, replaced so the popup shows the acquired amount, not the total holding.
	out := &l2c.FMailReceive{
		ItemDiff: witem.ItemDiffToProtoItems(s, itemDiff),
	}
	// 변경분이 있을 때만 동봉 — 변경 없으면 비워 두어 클라가 스킵한다.
	if trackDiff.HasChange() {
		out.TrackDiff = genv.ToProtoTrackDiff(trackDiff)
	}

	// D3: a facility/crew mail attachment also returns its facility/crew status so the
	// client stores update in-session (item-proto/ItemDiff excludes facility/crew).
	// Omit-when-empty — a goods-only mail leaves both arrays nil.
	if facs := witem.FacilitiesFromDiff(itemDiff); len(facs) > 0 {
		out.Facility = make([]co.FFacility, 0, len(facs))
		for _, f := range facs {
			out.Facility = append(out.Facility, wfacility.ToProtoFacility(f))
		}
	}
	if crews := witem.CrewsFromDiff(itemDiff); len(crews) > 0 {
		out.Crew = make([]co.FCrew, 0, len(crews))
		for _, cr := range crews {
			out.Crew = append(out.Crew, wcrew.ToProtoCrew(cr))
		}
	}

	c.JSON(http.StatusOK, out)
}
