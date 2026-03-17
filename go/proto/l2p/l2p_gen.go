package l2p

import (
	"fs1/cms"
	"fs1/proto/co"
	"strconv"
)

var ProtocolVersion int32 = 1

type IPacket interface {
	PacketType() EL2pType
}

type EL2pType int32

const (
	L2pRegisterUser       EL2pType = 0
	L2pUnregisterUser     EL2pType = 1
	L2pChangeProfile      EL2pType = 2
	L2pJoinGuildChannel   EL2pType = 3
	L2pLeaveGuildChannel  EL2pType = 4
	L2pCreateChannel      EL2pType = 5
	L2pDeleteChannel      EL2pType = 6
	L2pCheckForbiddenName EL2pType = 7
	L2pSystemMsg          EL2pType = 8
	L2pPersonalMsg        EL2pType = 9
)

const L2pMax EL2pType = 10

var gL2pNames = [...]string{
	"RegisterUser",
	"UnregisterUser",
	"ChangeProfile",
	"JoinGuildChannel",
	"LeaveGuildChannel",
	"CreateChannel",
	"DeleteChannel",
	"CheckForbiddenName",
	"SystemMsg",
	"PersonalMsg",
}

func (this EL2pType) String() string {
	if this >= 0 && this < L2pMax {
		return gL2pNames[this]
	}
	return "EL2pType(" + strconv.FormatInt(int64(this), 10) + ")"
}

type FRegisterUser struct {
	UserId    cms.FUserId
	SessionId uint64
	UserName  string
	RegServer co.FRegServer
	GuildId   cms.FGuildId
}

func (this *FRegisterUser) PacketType() EL2pType {
	return L2pRegisterUser
}

type FUnregisterUser struct {
	SessionId uint64
}

func (this *FUnregisterUser) PacketType() EL2pType {
	return L2pUnregisterUser
}

type FChangeProfile struct {
	UserId    cms.FUserId
	SessionId uint64
	UserName  string
}

func (this *FChangeProfile) PacketType() EL2pType {
	return L2pChangeProfile
}

type FJoinGuildChannel struct {
	UserId  cms.FUserId
	GuildId cms.FGuildId
}

func (this *FJoinGuildChannel) PacketType() EL2pType {
	return L2pJoinGuildChannel
}

type FLeaveGuildChannel struct {
	UserId  cms.FUserId
	GuildId cms.FGuildId
}

func (this *FLeaveGuildChannel) PacketType() EL2pType {
	return L2pLeaveGuildChannel
}

type FCreateChannel struct {
	ChanName string
}

func (this *FCreateChannel) PacketType() EL2pType {
	return L2pCreateChannel
}

type FDeleteChannel struct {
	ChanId cms.FChannelId
}

func (this *FDeleteChannel) PacketType() EL2pType {
	return L2pDeleteChannel
}

type FCheckForbiddenName struct {
	Nickname string
}

func (this *FCheckForbiddenName) PacketType() EL2pType {
	return L2pCheckForbiddenName
}

type FSystemMsg struct {
	Msg string
}

func (this *FSystemMsg) PacketType() EL2pType {
	return L2pSystemMsg
}

type FPersonalMsg struct {
	UserId cms.FUserId
	Msg    string
}

func (this *FPersonalMsg) PacketType() EL2pType {
	return L2pPersonalMsg
}
