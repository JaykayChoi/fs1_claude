package gconf

import (
	"flag"
	"fs1/common/config"
	"fs1/common/zapper"
	"os"
	"sync/atomic"
	"time"
)

const AppName string = "bot manager"
const AppShortName string = "BM"
const ViewerSvcName string = "Viewer"
const HeaderSessionIdKey string = "X-Secret-Session"

var RunEnv string

var ShutdownTimeout time.Duration
var ViewerBindAddr string
var TrustedProxies []string
var CompressionEnabled bool
var CompressionExcludedPaths []string
var CompressionSizeThreshold int
var LobbydAddr string
var BotPrefix string
var BotCount int
var BotShouldShareHttpClient bool
var BotTickInterval time.Duration
var BotMaxRetrySleep time.Duration
var BotLoginInterval time.Duration
var BotMaxPacketHistory int
var PingSamples int
var PingSessionTimeOutMargin time.Duration
var PingInterval time.Duration
var PingReportSkipCount int
var AdvStageIntervalMin time.Duration
var AdvStageIntervalMax time.Duration
var AdvWinBossRate float64
var AdvChallengeBossRate float64
var AdvSummonBossIntervalMin time.Duration
var AdvSummonBossIntervalMax time.Duration
var AdvSummonBossMaxTry int
var AdvSummonBossWinRate float64
var HuntCreateIntervalMin time.Duration
var HuntCreateIntervalMax time.Duration
var TalentCreateIntervalMin time.Duration
var TalentCreateIntervalMax time.Duration
var EquipUpdateIntervalMin time.Duration
var EquipUpdateIntervalMax time.Duration
var SummonWasIntervalMin time.Duration
var SummonWasIntervalMax time.Duration

var LogBotIndex atomic.Int32

var FlagAddr string
var FlagPrefix string
var FlagCount int
var FlagAuto bool

func InitBeforeApp() {
	flag.StringVar(&RunEnv, "env", "development", "run environment of development or production")
	usage := flag.Bool("help", false, "show usage")
	flag.StringVar(&FlagAddr, "addr", "", "lobbyd address")
	flag.StringVar(&FlagPrefix, "prefix", "", "bot name prefix")
	flag.IntVar(&FlagCount, "count", 0, "bot count")
	flag.BoolVar(&FlagAuto, "auto", false, "auto start bots")

	flag.Parse()

	if *usage {
		flag.Usage()
		os.Exit(0)
	}
}

func InitAfterApp() error {
	RunEnv = config.GetRunEnv()

	ShutdownTimeout = time.Second * time.Duration(config.GetInt("shutdownTimeoutSec"))

	ViewerBindAddr = config.GetString("viewer.bindAddr")
	TrustedProxies = config.GetStringSlice("viewer.trustedProxies")
	CompressionEnabled = config.GetBool("viewer.compression.enabled")
	CompressionExcludedPaths = config.GetStringSlice("viewer.compression.excludedPaths")
	CompressionSizeThreshold = config.GetInt("viewer.compression.sizeThreshold")

	LobbydAddr = config.GetString("startFlags.addr")
	BotPrefix = config.GetString("startFlags.prefix")
	BotCount = config.GetInt("startFlags.count")

	BotShouldShareHttpClient = config.GetBool("bot.shouldShareHttpClient")
	BotTickInterval = time.Millisecond * time.Duration(config.GetInt("bot.tickIntervalMs"))
	BotMaxRetrySleep = time.Millisecond * time.Duration(config.GetInt("bot.maxRetrySleepMs"))
	botLoginRatePerSec := config.GetInt("bot.loginRatePerSec")
	if botLoginRatePerSec == 0 {
		BotLoginInterval = 0
	} else {
		BotLoginInterval = time.Second / time.Duration(botLoginRatePerSec)
	}
	BotMaxPacketHistory = config.GetInt("bot.maxPacketHistory")

	PingSamples = config.GetInt("ping.samples")
	PingSessionTimeOutMargin =
		time.Second * time.Duration(config.GetInt("ping.sessionTimeOutMarginSec"))
	PingInterval = time.Second * time.Duration(config.GetInt("ping.intervalSec"))
	PingReportSkipCount = config.GetInt("ping.reportSkipCount")

	AdvStageIntervalMin = time.Second * time.Duration(config.GetInt("adv.stageInterval.minSec"))
	AdvStageIntervalMax = time.Second * time.Duration(config.GetInt("adv.stageInterval.maxSec"))
	AdvWinBossRate = config.GetFloat64("adv.winBossRate")
	AdvChallengeBossRate = config.GetFloat64("adv.challengeBossRate")
	AdvSummonBossIntervalMin = time.Second *
		time.Duration(config.GetInt("adv.summonBoss.interval.minSec"))
	AdvSummonBossIntervalMax = time.Second *
		time.Duration(config.GetInt("adv.summonBoss.interval.maxSec"))
	AdvSummonBossMaxTry = config.GetInt("adv.summonBoss.maxTry")
	AdvSummonBossWinRate = config.GetFloat64("adv.summonBoss.winRate")

	HuntCreateIntervalMin = time.Second * time.Duration(config.GetInt("hunt.interval.minSec"))
	HuntCreateIntervalMax = time.Second * time.Duration(config.GetInt("hunt.interval.maxSec"))

	TalentCreateIntervalMin = time.Second * time.Duration(config.GetInt("talent.interval.minSec"))
	TalentCreateIntervalMax = time.Second * time.Duration(config.GetInt("talent.interval.maxSec"))

	EquipUpdateIntervalMin = time.Second * time.Duration(config.GetInt("equip.interval.minSec"))
	EquipUpdateIntervalMax = time.Second * time.Duration(config.GetInt("equip.interval.maxSec"))

	SummonWasIntervalMin = time.Second * time.Duration(config.GetInt("summonWas.interval.minSec"))
	SummonWasIntervalMax = time.Second * time.Duration(config.GetInt("summonWas.interval.maxSec"))

	zapper.Debug("Config", "ShareHttpClient", BotShouldShareHttpClient)

	loadVar()
	overrideByFlag()

	return nil
}

func loadVar() {
	LogBotIndex.Store(int32(config.GetInt("var.logBotIndex")))
}

func overrideByFlag() {
	if len(FlagAddr) > 0 {
		LobbydAddr = FlagAddr
	}
	if len(FlagPrefix) > 0 {
		BotPrefix = FlagPrefix
	}
	if FlagCount > 0 {
		BotCount = FlagCount
	}

	zapper.Info("Default flags to start",
		"LobbydAddr", LobbydAddr, "BotPrefix", BotPrefix, "BotCount", BotCount)
}
