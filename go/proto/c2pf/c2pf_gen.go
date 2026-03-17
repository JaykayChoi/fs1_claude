package c2pf

import (
	"strconv"
)

var ProtocolVersion int32 = 1

type IPacket interface {
	PacketType() EC2pfType
}

type EC2pfType int32

const (
	C2pfRead   EC2pfType = 0
	C2pfWrite  EC2pfType = 1
	C2pfDelete EC2pfType = 2
)

const C2pfMax EC2pfType = 3

var gC2pfNames = [...]string{
	"Read",
	"Write",
	"Delete",
}

func (this EC2pfType) String() string {
	if this >= 0 && this < C2pfMax {
		return gC2pfNames[this]
	}
	return "EC2pfType(" + strconv.FormatInt(int64(this), 10) + ")"
}

type FRead struct {
}

func (this *FRead) PacketType() EC2pfType {
	return C2pfRead
}

type FWrite struct {
	Preference string
}

func (this *FWrite) PacketType() EC2pfType {
	return C2pfWrite
}

type FDelete struct {
}

func (this *FDelete) PacketType() EC2pfType {
	return C2pfDelete
}
