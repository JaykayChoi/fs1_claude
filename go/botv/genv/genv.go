package genv

import (
	"fs1/proto/botco"
	"fs1/proto/botm2v"
)

type INetClient interface {
	IsRunningBots() bool
	IsAuthorized() bool
	ServerInfo() *botco.FServer
	StartFlags() *botco.FStartFlags
	Summary() []botco.FBotSummary
	PacketStats() []botco.FPacketStat
	BotStateCounts() []botco.FBotStateCount
	BotDetail() *botm2v.FGetBot
	Login(addr string) error
	Logout() error
	GetStartFlags() error
	Start(flags *botco.FStartFlags) error
	Stop() error
	ListBots() error
	ListPackets() error
	GetBot(index int) error
}

var GNetClient INetClient // set by net.Init()
