package gconf

import (
	"flag"
	"fs1/common/config"
	"fs1/common/wredis"
	"fs1/common/zapper"
	"os"
	"time"
)

const AppName string = "pushd"
const AppShortName string = "PD"
const HeaderSessionIdKey string = "X-Secret-Session"

var CpuProfile string
var BlockedTextPath string

type FSvcConfig struct {
	Name               string
	BindAddr           string
	TrustedProxies     []string
	ReadHeaderTimeout  time.Duration
	MaxHeaderBytes     int
	PreAcceptQueue     int
	FetchIntervalInSec int
	FetchLoopInterval  time.Duration
}

type S3Config struct {
	Enabled      bool
	Profile      string
	BucketName   string
	LocalStorage string
}

var RunEnv string
var ShutdownTimeout time.Duration
var TrustedProxies []string
var ChatSvcConfig FSvcConfig
var NotiSvcConfig FSvcConfig
var PrefSvcConfig FSvcConfig
var PrefS3Config S3Config
var PrefCacheEnabled bool
var PrefCacheTimeout time.Duration
var PrefCacheMaxEntries int
var SqflakeNodeId int
var WredisConfig wredis.FConfig

// Phase D5: idle 한 FPushSession 정리. 운영자가 yml 에서 조정 가능.
var PushdIdleTimeoutSec int      // default 300 (= 5분 무활동)
var PushdIdleReaperPeriodSec int // default 60 (= 1분 마다 점검)

// Phase D2-D6: 이 pushd 가 service 하는 서버 (월드) ID 리스트. 정적 Pub/Sub
// 채널 (chat:global:server:{N}, system:server:{N}) 의 boot-time 구독 단위.
// dev 환경 server 1 개일 때는 [1]. multi-server 운영 시 yml 에 명시.
var ServerIds []int
var GlobalAntiSpamLog []config.FAntiSpamEntry
var SessionAntiSpamLog []config.FAntiSpamEntry

func InitBeforeApp() {
	flag.StringVar(&RunEnv, "env", "development", "Development or production run environment")
	flag.StringVar(&CpuProfile, "cpuprofile", "", "write cpu profile to file")
	usage := flag.Bool("help", false, "show usage")

	flag.Parse()

	if *usage {
		flag.Usage()
		os.Exit(0)
	}
}

// resolveServerIds 는 yml 의 serverIds 항목을 환경에 따라 해석한다.
// development: 미설정 시 [1] fallback (단일 서버 로컬 개발 편의).
// production : 미설정/빈 리스트 시 panic — 운영 plan 누락으로 인한 system:server:N
// 채널 silent drop 을 차단.
// 외부에서 호출하기 위함이 아닌, InitAfterApp 의 unit-test 가능한 분리 helper.
func resolveServerIds(raw []int, isSet bool, isDev bool) []int {
	if isSet && len(raw) > 0 {
		return raw
	}
	if isDev {
		return []int{1}
	}
	panic("pushd: serverIds not configured for production — must list every cms.FServerId routed to this pushd cluster in env yml (silent broadcast drop prevention)")
}

func InitAfterApp() error {
	RunEnv = config.GetRunEnv()

	globalAntiSpamLog, sessionAntiSpamLog, err := config.LoadAntiSpamLog("log")
	if err != nil {
		return err
	}
	GlobalAntiSpamLog = globalAntiSpamLog
	SessionAntiSpamLog = sessionAntiSpamLog

	ShutdownTimeout = time.Second * time.Duration(config.GetInt("shutdownTimeoutSec"))
	TrustedProxies = config.GetStringSlice("trustedProxies")
	// For the client
	ChatSvcConfig.Name = "ChatSvc"
	ChatSvcConfig.BindAddr = config.GetString("chat.bindAddr")
	ChatSvcConfig.ReadHeaderTimeout = time.Second * time.Duration(config.GetInt("chat.readHeaderTimeoutSec"))
	ChatSvcConfig.MaxHeaderBytes = config.GetInt("chat.maxHeaderKb") << 10
	ChatSvcConfig.PreAcceptQueue = config.GetInt("chat.preAcceptQueue")
	ChatSvcConfig.FetchIntervalInSec = config.GetInt("chat.fetchIntervalInSec")
	ChatSvcConfig.FetchLoopInterval = time.Duration(config.GetInt("chat.fetchLoopIntervalInMSec")) * time.Millisecond

	// For the lobbyd
	NotiSvcConfig.Name = "NotiSvc"
	NotiSvcConfig.BindAddr = config.GetString("notify.bindAddr")
	NotiSvcConfig.ReadHeaderTimeout = time.Second * time.Duration(config.GetInt("notify.readHeaderTimeoutSec"))
	NotiSvcConfig.MaxHeaderBytes = config.GetInt("notify.maxHeaderKb") << 10
	NotiSvcConfig.PreAcceptQueue = config.GetInt("chat.preAcceptQueue")
	// For the player
	PrefSvcConfig.Name = "PrefSvc"
	PrefSvcConfig.BindAddr = config.GetString("preference.bindAddr")
	PrefSvcConfig.ReadHeaderTimeout = time.Second * time.Duration(config.GetInt("preference.readHeaderTimeoutSec"))
	PrefSvcConfig.MaxHeaderBytes = config.GetInt("preference.maxHeaderKb") << 10
	PrefSvcConfig.PreAcceptQueue = config.GetInt("preference.preAcceptQueue")
	PrefS3Config.Enabled = config.GetBool("preference.s3.enabled")
	PrefS3Config.Profile = config.GetString("preference.s3.profile")
	PrefS3Config.BucketName = config.GetString("preference.s3.bucketName")
	PrefS3Config.LocalStorage = config.GetString("preference.s3.localStorage")
	PrefCacheEnabled = config.GetBool("preference.cache.enabled")
	PrefCacheTimeout = time.Hour * time.Duration(config.GetInt("preference.cache.timeoutHour"))
	PrefCacheMaxEntries = config.GetInt("preference.cache.maxEntries")

	if PrefS3Config.Enabled {
		zapper.Info("S3 is enabled")
	} else {
		zapper.Info("S3 is disabled")
	}

	// For Id generator
	SqflakeNodeId = config.GetInt("sqflake.nodeId")

	// Phase D5: pushd idle reaper. yml 누락 시 default fallback.
	PushdIdleTimeoutSec = config.GetInt("idle.timeoutSec")
	if PushdIdleTimeoutSec == 0 {
		PushdIdleTimeoutSec = 300
	}
	PushdIdleReaperPeriodSec = config.GetInt("idle.reaperPeriodSec")
	if PushdIdleReaperPeriodSec == 0 {
		PushdIdleReaperPeriodSec = 60
	}

	// Phase D2-D6 / Step 4 pre-launch: pushd 가 service 하는 server 리스트.
	// 정적 Pub/Sub 채널 (chat:global:server:{N}, system:server:{N}) boot-time
	// 구독 단위. 운영에서 잘못 떨어지면 server=N 메시지가 silent drop 되므로
	// production 환경에서는 명시 강제 (fail-fast). development 만 fallback [1].
	ServerIds = resolveServerIds(
		config.GetIntSlice("serverIds"),
		config.IsSet("serverIds"),
		config.IsDevelopment(),
	)

	// Word filter
	BlockedTextPath = config.GetString("wordFilter.blockedTextPath")

	// Wredis (service registry — Phase A0)
	WredisConfig.Addr = config.GetString("wredis.addr")
	WredisConfig.Password = config.GetString("wredis.password")
	WredisConfig.DB = config.GetInt("wredis.db")

	return nil
}
