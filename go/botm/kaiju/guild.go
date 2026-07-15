package kaiju

import (
	"encoding/json"

	"fs1/cms"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
)

// guild handlers — 길드 API 드라이버. mail.go / auction.go 패턴 동일.
// 길드 API 는 로그인 스윕(ReqStatus)에 포함되지 않는다: 길드는 UI 진입 시 온디맨드로
// 로드되는 도메인이라, 각 테스트/봇이 필요 시 직접 ReqGuildStatus 등을 호출한다.
// 응답은 LastL2cPacket().(*l2c.FGuildXxx) 로 읽고, 에러코드는 GetLastSerr() 로 읽는다.

func (this *FKaiju) ReqGuildCreate(name string, joinPolicy cms.EGuildJoinPolicy) {
	packet := &c2l.FGuildCreate{Name: name, JoinPolicy: joinPolicy}
	this.request("/secure/guild/create", packet, this.onGuildCreate)
}

func (this *FKaiju) onGuildCreate() (l2c.IPacket, error) {
	packet := &l2c.FGuildCreate{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}
	return packet, nil
}

// ReqGuildJoin drives /guild/join — auto-join OR approval-apply depending on the target
// guild's join_policy (the server branches; the request is identical for both).
func (this *FKaiju) ReqGuildJoin(guildId cms.FGuildId) {
	packet := &c2l.FGuildJoin{GuildId: guildId}
	this.request("/secure/guild/join", packet, this.onGuildJoin)
}

func (this *FKaiju) onGuildJoin() (l2c.IPacket, error) {
	packet := &l2c.FGuildJoin{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}
	return packet, nil
}

func (this *FKaiju) ReqGuildApprove(guildId cms.FGuildId, userId cms.FUserId) {
	packet := &c2l.FGuildApprove{GuildId: guildId, UserId: userId}
	this.request("/secure/guild/approve", packet, this.onGuildApprove)
}

func (this *FKaiju) onGuildApprove() (l2c.IPacket, error) {
	packet := &l2c.FGuildApprove{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}
	return packet, nil
}

func (this *FKaiju) ReqGuildReject(guildId cms.FGuildId, userId cms.FUserId) {
	packet := &c2l.FGuildReject{GuildId: guildId, UserId: userId}
	this.request("/secure/guild/reject", packet, this.onGuildReject)
}

func (this *FKaiju) onGuildReject() (l2c.IPacket, error) {
	packet := &l2c.FGuildReject{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}
	return packet, nil
}

func (this *FKaiju) ReqGuildLeave() {
	this.request("/secure/guild/leave", &c2l.FGuildLeave{}, this.onGuildLeave)
}

func (this *FKaiju) onGuildLeave() (l2c.IPacket, error) {
	packet := &l2c.FGuildLeave{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}
	return packet, nil
}

func (this *FKaiju) ReqGuildKick(userId cms.FUserId) {
	packet := &c2l.FGuildKick{UserId: userId}
	this.request("/secure/guild/kick", packet, this.onGuildKick)
}

func (this *FKaiju) onGuildKick() (l2c.IPacket, error) {
	packet := &l2c.FGuildKick{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}
	return packet, nil
}

func (this *FKaiju) ReqGuildTransferMaster(userId cms.FUserId) {
	packet := &c2l.FGuildTransferMaster{UserId: userId}
	this.request("/secure/guild/transferMaster", packet, this.onGuildTransferMaster)
}

func (this *FKaiju) onGuildTransferMaster() (l2c.IPacket, error) {
	packet := &l2c.FGuildTransferMaster{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}
	return packet, nil
}

func (this *FKaiju) ReqGuildAppointVice(userId cms.FUserId) {
	packet := &c2l.FGuildAppointVice{UserId: userId}
	this.request("/secure/guild/appointVice", packet, this.onGuildAppointVice)
}

func (this *FKaiju) onGuildAppointVice() (l2c.IPacket, error) {
	packet := &l2c.FGuildAppointVice{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}
	return packet, nil
}

func (this *FKaiju) ReqGuildRemoveVice(userId cms.FUserId) {
	packet := &c2l.FGuildRemoveVice{UserId: userId}
	this.request("/secure/guild/removeVice", packet, this.onGuildRemoveVice)
}

func (this *FKaiju) onGuildRemoveVice() (l2c.IPacket, error) {
	packet := &l2c.FGuildRemoveVice{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}
	return packet, nil
}

func (this *FKaiju) ReqGuildDisband() {
	this.request("/secure/guild/disband", &c2l.FGuildDisband{}, this.onGuildDisband)
}

func (this *FKaiju) onGuildDisband() (l2c.IPacket, error) {
	packet := &l2c.FGuildDisband{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}
	return packet, nil
}

func (this *FKaiju) ReqGuildStatus() {
	this.request("/secure/guild/status", &c2l.FGuildStatus{}, this.onGuildStatus)
}

func (this *FKaiju) onGuildStatus() (l2c.IPacket, error) {
	packet := &l2c.FGuildStatus{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}
	return packet, nil
}

func (this *FKaiju) ReqGuildMembers(guildId cms.FGuildId) {
	packet := &c2l.FGuildMembers{GuildId: guildId}
	this.request("/secure/guild/members", packet, this.onGuildMembers)
}

func (this *FKaiju) onGuildMembers() (l2c.IPacket, error) {
	packet := &l2c.FGuildMembers{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}
	return packet, nil
}

func (this *FKaiju) ReqGuildSearch(text string) {
	packet := &c2l.FGuildSearch{Text: text}
	this.request("/secure/guild/search", packet, this.onGuildSearch)
}

func (this *FKaiju) onGuildSearch() (l2c.IPacket, error) {
	packet := &l2c.FGuildSearch{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}
	return packet, nil
}

func (this *FKaiju) ReqGuildSetEmblem(emblemNo int32) {
	packet := &c2l.FGuildSetEmblem{EmblemNo: emblemNo}
	this.request("/secure/guild/setEmblem", packet, this.onGuildSetEmblem)
}

func (this *FKaiju) onGuildSetEmblem() (l2c.IPacket, error) {
	packet := &l2c.FGuildSetEmblem{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}
	return packet, nil
}

func (this *FKaiju) ReqGuildStorageGet() {
	this.request("/secure/guild/storageGet", &c2l.FGuildStorageGet{}, this.onGuildStorageGet)
}

func (this *FKaiju) onGuildStorageGet() (l2c.IPacket, error) {
	packet := &l2c.FGuildStorageGet{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}
	return packet, nil
}

func (this *FKaiju) ReqGuildStorageDeposit(itemNo cms.FItemNo, amount int64) {
	packet := &c2l.FGuildStorageDeposit{ItemNo: itemNo, Amount: amount}
	this.request("/secure/guild/storageDeposit", packet, this.onGuildStorageDeposit)
}

func (this *FKaiju) onGuildStorageDeposit() (l2c.IPacket, error) {
	packet := &l2c.FGuildStorageDeposit{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}
	return packet, nil
}

func (this *FKaiju) ReqGuildStorageWithdraw(itemNo cms.FItemNo, amount int64) {
	packet := &c2l.FGuildStorageWithdraw{ItemNo: itemNo, Amount: amount}
	this.request("/secure/guild/storageWithdraw", packet, this.onGuildStorageWithdraw)
}

func (this *FKaiju) onGuildStorageWithdraw() (l2c.IPacket, error) {
	packet := &l2c.FGuildStorageWithdraw{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}
	return packet, nil
}
