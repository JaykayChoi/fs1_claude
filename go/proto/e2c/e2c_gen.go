package e2c

import (
	"fs1/proto/co"
	"strconv"
)

var ProtocolVersion int32 = 1

type IPacket interface {
	PacketType() EE2cType
}

type EE2cType int32

const (
	E2cStatus EE2cType = 0
)

const E2cMax EE2cType = 1

var gE2cNames = [...]string{
	"Status",
}

func (this EE2cType) String() string {
	if this >= 0 && this < E2cMax {
		return gE2cNames[this]
	}
	return "EE2cType(" + strconv.FormatInt(int64(this), 10) + ")"
}

type FStatus struct {
	Locale           string
	NeedUpdate       bool
	ForceUpdate      bool
	NeedReview       bool
	MaintenanceOn    bool
	MaintenanceStart int64
	MaintenanceEnd   int64
	PatchUrl         string
	ServerUrl        string
	ChatUrl          string
	PreferenceUrl    string
	KvForClient      []co.FKvPair
}

func (this *FStatus) PacketType() EE2cType {
	return E2cStatus
}
