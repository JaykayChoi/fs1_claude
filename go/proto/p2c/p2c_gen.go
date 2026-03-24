package p2c

import (
	"fs1/cms"
	"fs1/proto/co"
	"strconv"
)

var ProtocolVersion int32 = 1

type IPacket interface {
	PacketType() EP2cType
}

type EP2cType int32

const (
	P2cStatus   EP2cType = 0
	P2cFetch    EP2cType = 1
	P2cMsg      EP2cType = 2
	P2cChannels EP2cType = 3
	P2cJoin     EP2cType = 4
	P2cLeave    EP2cType = 5
)

const P2cMax EP2cType = 6

var gP2cNames = [...]string{
	"Status",
	"Fetch",
	"Msg",
	"Channels",
	"Join",
	"Leave",
}

func (this EP2cType) String() string {
	if this >= 0 && this < P2cMax {
		return gP2cNames[this]
	}
	return "EP2cType(" + strconv.FormatInt(int64(this), 10) + ")"
}

type FStatus struct {
	FetchIntervalInSec int32
	Channels           []co.FChatChannel
}

func (this *FStatus) PacketType() EP2cType {
	return P2cStatus
}

type FFetch struct {
	ReqTime int64
	Events  []co.FPushdEvent
}

func (this *FFetch) PacketType() EP2cType {
	return P2cFetch
}

type FMsg struct {
}

func (this *FMsg) PacketType() EP2cType {
	return P2cMsg
}

type FChannels struct {
	ChannelList []co.FChatChannel
}

func (this *FChannels) PacketType() EP2cType {
	return P2cChannels
}

type FJoin struct {
	Channel co.FChatChannel
}

func (this *FJoin) PacketType() EP2cType {
	return P2cJoin
}

type FLeave struct {
	ChanId cms.FChannelId
}

func (this *FLeave) PacketType() EP2cType {
	return P2cLeave
}
