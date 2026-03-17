package botco

import (
	"fs1/cms"
)

type FClient struct {
	V2MVersion int32
	M2VVersion int32
	Hostname   string
	Platform   string
}

type FServer struct {
	Hostname string
	Platform string
	Arch     string
}

type FCpuInfo struct {
	Vender        string
	Family        string
	Model         string
	PhysicalCores int32
	LogicalCores  int32
	Mhz           float32
}

type FStartFlags struct {
	Addr   string
	Prefix string
	Count  int32
}

type FPacket struct {
	Name       string
	TimeUs     int64
	LatencySec float64
	Error      string
}

type FBotSummary struct {
	Name      string
	AccountId cms.FAccountId
	SessionId uint64
	State     string
}

type FBotStateCount struct {
	State string
	Count int32
}

type FPacketStat struct {
	Name   string
	Count  int32
	AvgSec float64
	MedSec float64
	MinSec float64
	MinBot int32
	MaxSec float64
	MaxBot int32
}

type FAdvStatus struct {
	Difficulty int32
}
