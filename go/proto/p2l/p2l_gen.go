package p2l

import (
	"fs1/cms"
	"fs1/proto/co"
	"strconv"
)

var ProtocolVersion int32 = 1

type IPacket interface {
	PacketType() EP2lType
}

type EP2lType int32

const (
	P2lRegisterUser       EP2lType = 0
	P2lUnregisterUser     EP2lType = 1
	P2lChangeProfile      EP2lType = 2
	P2lJoinGuildChannel   EP2lType = 3
	P2lLeaveGuildChannel  EP2lType = 4
	P2lCreateChannel      EP2lType = 5
	P2lDeleteChannel      EP2lType = 6
	P2lCheckForbiddenName EP2lType = 7
	P2lSystemMsg          EP2lType = 8
	P2lPersonalMsg        EP2lType = 9
)

const P2lMax EP2lType = 10

var gP2lNames = [...]string{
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

func (this EP2lType) String() string {
	if this >= 0 && this < P2lMax {
		return gP2lNames[this]
	}
	return "EP2lType(" + strconv.FormatInt(int64(this), 10) + ")"
}

type FRegisterUser struct {
	UserId    cms.FUserId
	SessionId uint64
}

func (this *FRegisterUser) PacketType() EP2lType {
	return P2lRegisterUser
}

type FUnregisterUser struct {
	SessionId uint64
}

func (this *FUnregisterUser) PacketType() EP2lType {
	return P2lUnregisterUser
}

type FChangeProfile struct {
	UserId    cms.FUserId
	SessionId uint64
}

func (this *FChangeProfile) PacketType() EP2lType {
	return P2lChangeProfile
}

type FJoinGuildChannel struct {
	UserId  cms.FUserId
	GuildId cms.FGuildId
}

func (this *FJoinGuildChannel) PacketType() EP2lType {
	return P2lJoinGuildChannel
}

type FLeaveGuildChannel struct {
	UserId  cms.FUserId
	GuildId cms.FGuildId
}

func (this *FLeaveGuildChannel) PacketType() EP2lType {
	return P2lLeaveGuildChannel
}

type FCreateChannel struct {
	ChatChannel co.FChatChannel
}

func (this *FCreateChannel) PacketType() EP2lType {
	return P2lCreateChannel
}

type FDeleteChannel struct {
	ChanId cms.FChannelId
}

func (this *FDeleteChannel) PacketType() EP2lType {
	return P2lDeleteChannel
}

type FCheckForbiddenName struct {
	Passed bool
}

func (this *FCheckForbiddenName) PacketType() EP2lType {
	return P2lCheckForbiddenName
}

type FSystemMsg struct {
	Msg string
}

func (this *FSystemMsg) PacketType() EP2lType {
	return P2lSystemMsg
}

type FPersonalMsg struct {
	UserId cms.FUserId
	Msg    string
}

func (this *FPersonalMsg) PacketType() EP2lType {
	return P2lPersonalMsg
}
