package notifier

import (
	"encoding/json"
	"fs1/cms"
	"fs1/proto/co"
	"fs1/proto/l2p"
)

func RegisterUser(userId cms.FUserId, name string, chatProfileImageNo cms.FChatProfileImageNo, sessionId uint64, regServer *co.FRegServer, guildId cms.FGuildId) error {
	packet := l2p.FRegisterUser{
		UserId:             userId,
		UserName:           name,
		ChatProfileImageNo: chatProfileImageNo,
		SessionId:          sessionId,
		RegServer:          *regServer,
		GuildId:            guildId,
	}

	return request("/register", packet, onRegisterUser)
}

func UnregisterUser(sessionId uint64) error {
	packet := l2p.FUnregisterUser{
		SessionId: sessionId,
	}
	return request("/unregister", packet, onUnegisterUser)
}

func ChangeProfile(userId cms.FUserId, name string, chatProfileImageNo cms.FChatProfileImageNo, sessionId uint64) error {
	packet := l2p.FChangeProfile{
		UserId:             userId,
		UserName:           name,
		ChatProfileImageNo: chatProfileImageNo,
		SessionId:          sessionId,
	}

	return request("/changeProfile", packet, onChangeProfile)
}

func JoinGuildChannel(userId cms.FUserId, guildId cms.FGuildId) error {
	packet := l2p.FJoinGuildChannel{
		UserId:  userId,
		GuildId: guildId,
	}

	return request("/joinGuildChannel", packet, onJoinGuildChannel)
}

func LeaveGuildChannel(userId cms.FUserId, guildId cms.FGuildId) error {
	packet := l2p.FLeaveGuildChannel{
		UserId:  userId,
		GuildId: guildId,
	}

	return request("/leaveGuildChannel", packet, onLeaveGuildChannel)
}

func CheckForbiddenName(nickname string) error {
	packet := l2p.FCheckForbiddenName{
		Nickname: nickname,
	}

	return request("/checkForbiddenName", packet, onForbidden)
}

func SendItemBroadcasting(userName string, itemNo cms.FItemNo, itemAmount int,
	serverId cms.FServerId) error {

	msgItem := co.FSystemItemMsg{
		UserName:   userName,
		ItemNo:     itemNo,
		ItemAmount: cms.FI64Id(itemAmount),
		ServerId:   serverId,
	}

	jsonData, err := json.Marshal(msgItem)
	if err != nil {
		return err
	}

	packet := l2p.FSystemMsg{
		Msg: getSystemMsgPayload(cms.SystemMsgTypeItem, string(jsonData)),
	}
	return request("/systemMsg", packet, onSystemMsg)
}

func SendGmBroadcasting(gmMsg co.FL10NMsg) error {
	jsonData, err := json.Marshal(gmMsg)
	if err != nil {
		return err
	}

	packet := l2p.FSystemMsg{
		Msg: getSystemMsgPayload(cms.SystemMsgTypeGm, string(jsonData)),
	}
	return request("/systemMsg", packet, onSystemMsg)
}

func getSystemMsgPayload(msgType cms.ESystemMsgType, jsonStr string) string {
	return msgType.String() + ":" + jsonStr
}

func SendLostBattleField(userId cms.FUserId, zoneNo cms.FBattlefieldZoneNo) error {
	msgLostBF := co.FLostBattleFieldMsg{
		ZoneNo: zoneNo,
	}

	jsonData, err := json.Marshal(msgLostBF)
	if err != nil {
		return err
	}

	packet := l2p.FPersonalMsg{
		UserId: userId,
		Msg:    getSystemMsgPayload(cms.SystemMsgTypeLostBattleField, string(jsonData)),
	}
	return request("/personalMsg", packet, onSystemMsg)
}

func SendAssumeGuildMaster(userId, oldMasterId cms.FUserId, oldMasterName string) error {

	msgAssume := co.FAssumeGuildMasterMsg{
		OldMasterId:   oldMasterId,
		OldMasterName: oldMasterName,
	}

	jsonData, err := json.Marshal(msgAssume)
	if err != nil {
		return err
	}

	packet := l2p.FPersonalMsg{
		UserId: userId,
		Msg:    getSystemMsgPayload(cms.SystemMsgTypeAssumeGuildMaster, string(jsonData)),
	}
	return request("/personalMsg", packet, onSystemMsg)
}
