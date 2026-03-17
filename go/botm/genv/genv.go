package genv

import (
	"fmt"
	"fs1/botm/gconf"
	"fs1/cms"
	"fs1/proto/botco"
	"fs1/proto/c2l"
	"time"
)

type IMan interface {
	UpdateSummary(index int, summary *FBotSummary)
	UpdatePacketReport(index int, stat *FPacketStat)
}

type EBotState uint8

type FBotSummary struct {
	AccountId cms.FAccountId
	SessionId uint64
	State     EBotState
	Err       error
}

type FPacketStat struct {
	Packet     c2l.EC2lType
	ReqTime    time.Time
	LatencySec float64
	Err        error
}

type FBotDetail struct {
	Index         int
	Name          string
	HeroLv        int
	Adv           botco.FAdvStatus
	PacketHistory []*FPacketStat
}

const (
	StateCreated EBotState = iota
	StateLogin
	StateEntered
	StateError
	MaxState
)

var gStrsBotState = [...]string{
	"Created",
	"Login",
	"Entered",
	"Error",
}

var GMan IMan

func NewStartFlags() *botco.FStartFlags {
	return &botco.FStartFlags{
		Addr:   gconf.LobbydAddr,
		Prefix: gconf.BotPrefix,
		Count:  int32(gconf.BotCount),
	}
}

func (this EBotState) String() string {
	if this >= 0 && this < MaxState {
		return gStrsBotState[this]
	}

	return fmt.Sprintf("EState(%d)", this)
}
