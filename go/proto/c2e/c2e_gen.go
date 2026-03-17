package c2e

import (
	"strconv"
)

var ProtocolVersion int32 = 1

type IPacket interface {
	PacketType() EC2eType
}

type EC2eType int32

const (
	C2eStatus EC2eType = 0
)

const C2eMax EC2eType = 1

var gC2eNames = [...]string{
	"Status",
}

func (this EC2eType) String() string {
	if this >= 0 && this < C2eMax {
		return gC2eNames[this]
	}
	return "EC2eType(" + strconv.FormatInt(int64(this), 10) + ")"
}

type FStatus struct {
	Platform string
	Version  string
}

func (this *FStatus) PacketType() EC2eType {
	return C2eStatus
}
