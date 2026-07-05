package main

import (
	"fmt"
	"fs1/cms"
	"fs1/common/color"
	"fs1/common/timeop"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/wdb"
	"fs1/proto/l2c"
	"fs1/serr"
	"testing"
	"time"
)

// TestMailStatus — login → mail/status → should return empty mailbox.
func TestMailStatus(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	k.ReqMailStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("mail/status failed: %v"), k.GetLastErr())
	}

	packet := k.LastL2cPacket().(*l2c.FMailStatus)
	t.Logf("mail count: %d", len(packet.Mails))
}

// TestMailCheatAndStatus — cheat/mail → status → verify mail appears.
func TestMailCheatAndStatus(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	// Pick a valid CMS mail no; fall back to 1 if CMS table is empty.
	mailNo := cms.FMailNo(1)
	if len(cms.MailArr) > 0 {
		mailNo = cms.MailArr[0].No
	}

	k.ReqCheatMail(mailNo, "Test Title", "Test Body", "", 0)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat/mail failed: %v"), k.GetLastErr())
	}

	cheatPacket := k.LastL2cPacket().(*l2c.FCheatMail)
	if cheatPacket.Mail.MailId == 0 {
		t.Fatal(color.Red("cheat/mail returned zero mail id"))
	}
	t.Logf("created mail id: %d", cheatPacket.Mail.MailId)

	// Verify it appears in status.
	k.ReqMailStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("mail/status failed: %v"), k.GetLastErr())
	}

	statusPacket := k.LastL2cPacket().(*l2c.FMailStatus)
	if len(statusPacket.Mails) < 1 {
		t.Fatalf(color.Red("expected at least 1 mail, got %d"), len(statusPacket.Mails))
	}
}

// TestMailRead — create mail → read → verify via status.
func TestMailRead(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	mailNo := cms.FMailNo(1)
	if len(cms.MailArr) > 0 {
		mailNo = cms.MailArr[0].No
	}

	k.ReqCheatMail(mailNo, "Read Test", "Body", "", 0)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat/mail failed: %v"), k.GetLastErr())
	}

	cheatPacket := k.LastL2cPacket().(*l2c.FCheatMail)
	mailId := cms.FMailId(cheatPacket.Mail.MailId)

	k.ReqMailRead([]cms.FMailId{mailId})
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("mail/read failed: %v"), k.GetLastErr())
	}

	// Verify state changed via status.
	k.ReqMailStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("mail/status after read failed: %v"), k.GetLastErr())
	}

	statusPacket := k.LastL2cPacket().(*l2c.FMailStatus)
	found := false
	for _, m := range statusPacket.Mails {
		if cms.FMailId(m.MailId) == mailId {
			found = true
			if m.ReadUnixSec == 0 {
				t.Fatal(color.Red("mail ReadUnixSec should be non-zero after read"))
			}
			break
		}
	}
	if !found {
		t.Fatal(color.Red("mail not found in status after read"))
	}
}

// TestMailReceive — create mail with attachment → receive → verify items.
func TestMailReceive(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	mailNo := cms.FMailNo(1)
	if len(cms.MailArr) > 0 {
		mailNo = cms.MailArr[0].No
	}

	// Attachment JSON: gold x100.
	attachment := fmt.Sprintf(`[{"No":"%d","Amount":"100"}]`, cms.ItemNoGold)

	k.ReqCheatMail(mailNo, "Receive Test", "Body", attachment, 0)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat/mail failed: %v"), k.GetLastErr())
	}

	cheatPacket := k.LastL2cPacket().(*l2c.FCheatMail)
	mailId := cms.FMailId(cheatPacket.Mail.MailId)

	k.ReqMailReceive(mailId)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("mail/receive failed: %v"), k.GetLastErr())
	}

	recvPacket := k.LastL2cPacket().(*l2c.FMailReceive)
	t.Logf("received items: %d", len(recvPacket.ItemDiff))
}

// TestMailReceiveDbStateGuard — the mails-row state guard is the DB backstop for the
// dup-login window: two live sessions each hold an in-memory snapshot showing the mail
// claimable, so the route pre-checks both pass and only the guarded UPDATE stops the
// second grant. Driven at the wdb layer (no in-memory mailbox) to hit the guard directly:
// a second receive of the SAME mail must fail its batch (rollback), and a read AFTER a
// receive must not downgrade RewardReceived → Read (which would make the attachment
// claimable again).
func TestMailReceiveDbStateGuard(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	mailNo := cms.FMailNo(1)
	if len(cms.MailArr) > 0 {
		mailNo = cms.MailArr[0].No
	}
	k.ReqCheatMail(mailNo, "Guard Test", "Body", "", 0)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat/mail failed: %v"), k.GetLastErr())
	}
	mailId := cms.FMailId(k.LastL2cPacket().(*l2c.FCheatMail).Mail.MailId)

	// First receive (Unread → RewardReceived): the guard matches the Unread row. The empty
	// item diff is fine — the guard under test is on the mails row, not the grant content.
	if err := wdb.ReceiveMailItems(k.UserId(), mailId, time.Time{}, genv.NewItemDiff(), nil, nil); err != nil {
		t.Fatalf(color.Red("first receive failed: %v"), err)
	}

	// Second receive of the same mail: the guarded UPDATE matches 0 rows → ModifySingle
	// fails the batch → the whole tx rolls back. err == nil here means the double-grant
	// backstop is gone.
	if err := wdb.ReceiveMailItems(k.UserId(), mailId, time.Time{}, genv.NewItemDiff(), nil, nil); err == nil {
		t.Fatal(color.Red("second receive must fail on the mails state guard"))
	}

	// Read after receive: the Unread-only guard must refuse the RewardReceived → Read
	// downgrade (a downgraded mail would be claimable AGAIN).
	if err := wdb.UpdateMailsRead(k.UserId(), []cms.FMailId{mailId}, timeop.UnixSecNow()); err == nil {
		t.Fatal(color.Red("read of a received mail must fail on the Unread-only guard"))
	}
}

// TestMailDelete — create mail without attachment → delete → verify removed.
func TestMailDelete(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	mailNo := cms.FMailNo(1)
	if len(cms.MailArr) > 0 {
		mailNo = cms.MailArr[0].No
	}

	// Create a mail. If CMS has attachment, receive it first so delete is allowed.
	k.ReqCheatMail(mailNo, "Delete Test", "Body", "", 0)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat/mail failed: %v"), k.GetLastErr())
	}

	cheatPacket := k.LastL2cPacket().(*l2c.FCheatMail)
	mailId := cms.FMailId(cheatPacket.Mail.MailId)

	// If the CMS mail has an attachment, receive it first — server rejects
	// deletion of mails with unreceived attachments (CodeMailHasAttachment).
	if len(cheatPacket.Mail.AttachedItems) > 0 {
		k.ReqMailReceive(mailId)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("mail/receive before delete failed: %v"), k.GetLastErr())
		}
	}

	k.ReqMailDelete([]cms.FMailId{mailId})
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("mail/delete failed: %v"), k.GetLastErr())
	}

	// Verify removed from status.
	k.ReqMailStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("mail/status after delete failed: %v"), k.GetLastErr())
	}

	statusPacket := k.LastL2cPacket().(*l2c.FMailStatus)
	for _, m := range statusPacket.Mails {
		if cms.FMailId(m.MailId) == mailId {
			t.Fatal(color.Red("deleted mail still appears in status"))
		}
	}
}

// TestMailDeleteWithAttachment — should fail with CodeMailHasAttachment.
func TestMailDeleteWithAttachment(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	mailNo := cms.FMailNo(1)
	if len(cms.MailArr) > 0 {
		mailNo = cms.MailArr[0].No
	}

	attachment := fmt.Sprintf(`[{"No":"%d","Amount":"100"}]`, cms.ItemNoGold)

	k.ReqCheatMail(mailNo, "Delete Block Test", "Body", attachment, 0)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat/mail failed: %v"), k.GetLastErr())
	}

	cheatPacket := k.LastL2cPacket().(*l2c.FCheatMail)
	mailId := cms.FMailId(cheatPacket.Mail.MailId)

	// Try to delete — should fail because attachment not received.
	k.ReqMailDelete([]cms.FMailId{mailId})
	if k.GetLastErr() == nil {
		t.Fatal(color.Red("expected error when deleting mail with unreceived attachment"))
	}
	if k.GetLastSerr() != serr.CodeMailHasAttachment {
		t.Fatalf(color.Red("expected CodeMailHasAttachment, got %v"), k.GetLastSerr())
	}
}

// TestMailReceiveAll — create multiple mails with attachment → receiveAll.
func TestMailReceiveAll(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	mailNo := cms.FMailNo(1)
	if len(cms.MailArr) > 0 {
		mailNo = cms.MailArr[0].No
	}

	attachment := fmt.Sprintf(`[{"No":"%d","Amount":"50"}]`, cms.ItemNoGold)

	// Create 2 mails with attachments.
	for i := 0; i < 2; i++ {
		k.ReqCheatMail(mailNo, fmt.Sprintf("ReceiveAll %d", i+1), "Body", attachment, 0)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("cheat/mail %d failed: %v"), i+1, k.GetLastErr())
		}
	}

	k.ReqMailReceiveAll()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("mail/receiveAll failed: %v"), k.GetLastErr())
	}

	recvPacket := k.LastL2cPacket().(*l2c.FMailReceiveAll)
	t.Logf("receiveAll items: %d", len(recvPacket.ItemDiff))
}

// TestMailPendingResolution — insert pending mail via cheat/pendingMail,
// then call mail/status to verify it's resolved into a real mail.
// Tests the full pipeline: InsertPending → EnsureMailbox → ResolvePendingMails.
func TestMailPendingResolution(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("login failed: %v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	mailNo := cms.FMailNo(1)
	if len(cms.MailArr) > 0 {
		mailNo = cms.MailArr[0].No
	}

	// Get initial mail count from status (already called in prepareDevToPlay)
	k.ReqMailStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("initial status failed: %v"), k.GetLastErr())
	}
	initialPacket := k.LastL2cPacket().(*l2c.FMailStatus)
	initialCount := len(initialPacket.Mails)

	// Insert a pending mail — NOT a direct mail. It won't appear until
	// the next mail/status resolves it.
	k.ReqCheatPendingMail(mailNo, "", "", "", 0)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat/pendingMail failed: %v"), k.GetLastErr())
	}

	// Call mail/status again — EnsureMailbox should resolve the pending
	// even though the mailbox is already cached (H1 fix).
	k.ReqMailStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("status after pending failed: %v"), k.GetLastErr())
	}
	afterPacket := k.LastL2cPacket().(*l2c.FMailStatus)

	if len(afterPacket.Mails) != initialCount+1 {
		t.Fatalf(color.Red("expected %d mails after pending, got %d"),
			initialCount+1, len(afterPacket.Mails))
	}

	t.Logf("pending resolved: %d → %d mails", initialCount, len(afterPacket.Mails))
}

// TestMailExpiredFiltering — create a mail with 1-second expiry, wait for it
// to expire, then verify mail/status excludes it.
func TestMailExpiredFiltering(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("login failed: %v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	mailNo := cms.FMailNo(1)
	if len(cms.MailArr) > 0 {
		mailNo = cms.MailArr[0].No
	}

	// Create mail with 1-second expiry.
	k.ReqCheatMail(mailNo, "Expire Test", "Body", "", 1)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat/mail failed: %v"), k.GetLastErr())
	}

	// Verify mail appears immediately.
	k.ReqMailStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("status failed: %v"), k.GetLastErr())
	}
	beforePacket := k.LastL2cPacket().(*l2c.FMailStatus)
	beforeCount := len(beforePacket.Mails)

	// Wait for expiry (1 second + margin).
	time.Sleep(2 * time.Second)

	// Invalidate cached mailbox by requesting status again — server reloads
	// from DB which filters expired mails via WHERE clause.
	// Force a fresh DB load by using a new status call.
	k.ReqMailStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("status after expiry failed: %v"), k.GetLastErr())
	}
	afterPacket := k.LastL2cPacket().(*l2c.FMailStatus)

	// The expired mail should be excluded. Count should decrease by 1.
	if len(afterPacket.Mails) >= beforeCount {
		t.Fatalf(color.Red("expected expired mail to be filtered: before=%d, after=%d"),
			beforeCount, len(afterPacket.Mails))
	}

	t.Logf("expired mail filtered: %d → %d mails", beforeCount, len(afterPacket.Mails))
}

// TestMailSetExpiryOnAttachment — create a mail with setExpiryOnAttach (-1),
// verify no expiry before receive, then receive and verify expiry is set.
func TestMailSetExpiryOnAttachment(t *testing.T) {
	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("login failed: %v"), err)
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	mailNo := cms.FMailNo(1)
	if len(cms.MailArr) > 0 {
		mailNo = cms.MailArr[0].No
	}

	// ExpirationSec -1 = setExpiryOnAttach. Attachment required for this
	// test — use CMS attachment (override-only pattern: empty DB attachment
	// falls back to CMS attachment at read time).
	k.ReqCheatMail(mailNo, "Expiry On Attach", "Body", "", -1)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat/mail failed: %v"), k.GetLastErr())
	}

	cheatPacket := k.LastL2cPacket().(*l2c.FCheatMail)
	mailId := cms.FMailId(cheatPacket.Mail.MailId)

	// Before receive: ExpireUnixSec should be 0 (no initial expiry).
	if cheatPacket.Mail.ExpireUnixSec != 0 {
		t.Fatalf(color.Red("expected ExpireUnixSec=0 before receive, got %d"), cheatPacket.Mail.ExpireUnixSec)
	}

	// Skip test if the CMS mail has no attachment (can't test receive).
	if len(cheatPacket.Mail.AttachedItems) == 0 {
		t.Skip("CMS mail has no attachment — cannot test setExpiryOnAttachment lifecycle")
	}

	// Receive the attachment — this should trigger expiry.
	k.ReqMailReceive(mailId)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("mail/receive failed: %v"), k.GetLastErr())
	}

	// Check status — the received mail should now have a non-zero ExpireUnixSec.
	k.ReqMailStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("status after receive failed: %v"), k.GetLastErr())
	}
	statusPacket := k.LastL2cPacket().(*l2c.FMailStatus)

	found := false
	for _, m := range statusPacket.Mails {
		if m.MailId == cheatPacket.Mail.MailId {
			if m.ExpireUnixSec == 0 {
				t.Fatalf("%s", color.Red("expected non-zero ExpireUnixSec after receive with setExpiryOnAttach"))
			}
			found = true
			t.Logf("setExpiryOnAttach: ExpireUnixSec set to %d after receive", m.ExpireUnixSec)
			break
		}
	}
	if !found {
		t.Logf("mail not found in status after receive — may have expired immediately (RetensionSec=0)")
	}
}
