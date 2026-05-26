package kaiju

import (
	"encoding/json"

	"fs1/cms"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
)

// mail handlers — walking-skeleton 의 PostLoginGameStateLoader.cs 와 1:1.
// facility.go / crew.go / fleet.go 패턴 동일.

func (this *FKaiju) ReqMailStatus() {
	this.request("/secure/mail/status", &c2l.FMailStatus{}, this.onMailStatus)
}

func (this *FKaiju) onMailStatus() (l2c.IPacket, error) {
	packet := &l2c.FMailStatus{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}
	return packet, nil
}

func (this *FKaiju) ReqCheatMail(cmsId cms.FMailNo, title, body, attachment string, expirationSec int32) {
	packet := &c2l.FCheatMail{
		CmsId:         cmsId,
		Title:         title,
		Body:          body,
		Attachment:    attachment,
		ExpirationSec: expirationSec,
	}
	this.request("/secure/cheat/mail", packet, this.onCheatMail)
}

func (this *FKaiju) onCheatMail() (l2c.IPacket, error) {
	packet := &l2c.FCheatMail{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}
	return packet, nil
}

func (this *FKaiju) ReqMailRead(mailIds []cms.FMailId) {
	this.request("/secure/mail/read", &c2l.FMailRead{MailIds: mailIds}, this.onMailRead)
}

func (this *FKaiju) onMailRead() (l2c.IPacket, error) {
	packet := &l2c.FMailRead{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}
	return packet, nil
}

func (this *FKaiju) ReqMailReceive(mailId cms.FMailId) {
	this.request("/secure/mail/receive", &c2l.FMailReceive{MailId: mailId}, this.onMailReceive)
}

func (this *FKaiju) onMailReceive() (l2c.IPacket, error) {
	packet := &l2c.FMailReceive{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}
	return packet, nil
}

func (this *FKaiju) ReqMailReceiveAll() {
	this.request("/secure/mail/receiveAll", &c2l.FMailReceiveAll{}, this.onMailReceiveAll)
}

func (this *FKaiju) onMailReceiveAll() (l2c.IPacket, error) {
	packet := &l2c.FMailReceiveAll{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}
	return packet, nil
}

func (this *FKaiju) ReqMailDelete(mailIds []cms.FMailId) {
	this.request("/secure/mail/delete", &c2l.FMailDelete{MailIds: mailIds}, this.onMailDelete)
}

func (this *FKaiju) onMailDelete() (l2c.IPacket, error) {
	packet := &l2c.FMailDelete{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}
	return packet, nil
}

// ReqCheatPendingMail inserts a pending mail (not a direct mail).
// Resolved into a real mail on the next mail/status call.
func (this *FKaiju) ReqCheatPendingMail(cmsId cms.FMailNo, title, body, attachment string, expirationSec int32) {
	packet := &c2l.FCheatMail{
		CmsId:         cmsId,
		Title:         title,
		Body:          body,
		Attachment:    attachment,
		ExpirationSec: expirationSec,
	}
	this.request("/secure/cheat/pendingMail", packet, this.onCheatPendingMail)
}

func (this *FKaiju) onCheatPendingMail() (l2c.IPacket, error) {
	// Server returns empty JSON {} — no specific packet type needed.
	return nil, nil
}
