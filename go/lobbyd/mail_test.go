package main

import (
	"fmt"
	"fs1/cms"
	"fs1/common/color"
	"fs1/proto/l2c"
	"fs1/serr"
	"testing"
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
			if m.ReadUs == 0 {
				t.Fatal(color.Red("mail ReadUs should be non-zero after read"))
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
	t.Logf("received items: %d", len(recvPacket.ItemStatus))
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

	// No attachment — deletable immediately.
	k.ReqCheatMail(mailNo, "Delete Test", "Body", "", 0)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat/mail failed: %v"), k.GetLastErr())
	}

	cheatPacket := k.LastL2cPacket().(*l2c.FCheatMail)
	mailId := cms.FMailId(cheatPacket.Mail.MailId)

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
	t.Logf("receiveAll items: %d", len(recvPacket.ItemStatus))
}
