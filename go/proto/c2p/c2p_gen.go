package c2p

import (
	"fs1/cms"
	"strconv"
)

var ProtocolVersion int32 = 1

type IPacket interface {
	PacketType() EC2pType
}

type EC2pType int32

const (
	C2pStatus   EC2pType = 0
	C2pFetch    EC2pType = 1
	C2pMessage  EC2pType = 2
	C2pChannels EC2pType = 3
	C2pJoin     EC2pType = 4
	C2pLeave    EC2pType = 5
)

const C2pMax EC2pType = 6

var gC2pNames = [...]string{
	"Status",
	"Fetch",
	"Message",
	"Channels",
	"Join",
	"Leave",
}

func (this EC2pType) String() string {
	if this >= 0 && this < C2pMax {
		return gC2pNames[this]
	}
	return "EC2pType(" + strconv.FormatInt(int64(this), 10) + ")"
}

type FStatus struct {
}

func (this *FStatus) PacketType() EC2pType {
	return C2pStatus
}

type FFetch struct {
	ReqTime int64
}

func (this *FFetch) PacketType() EC2pType {
	return C2pFetch
}

type FMessage struct {
	ChanId cms.FChannelId
	Msg    string
}

func (this *FMessage) PacketType() EC2pType {
	return C2pMessage
}

type FChannels struct {
	All bool
}

func (this *FChannels) PacketType() EC2pType {
	return C2pChannels
}

type FJoin struct {
	ChanId cms.FChannelId
}

func (this *FJoin) PacketType() EC2pType {
	return C2pJoin
}

type FLeave struct {
	ChanId cms.FChannelId
}

func (this *FLeave) PacketType() EC2pType {
	return C2pLeave
}
