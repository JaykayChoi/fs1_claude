package gconf

import (
	"flag"
	"fmt"
	"fs1/cms"
	aws_ses "fs1/common/aws/ses"
	"fs1/common/config"
	"fs1/common/container"
	"fs1/common/dbe"
	"fs1/common/file"
	"fs1/common/num"
	"fs1/common/zapper"
	"fs1/proto/co"
	"os"
	"strings"
	"sync/atomic"
	"time"
)

type FSelfJWTConfig struct {
	Enabled              bool
	Issuer               string
	PrivateKeyFile       string
	PublicKeyFile        string
	RefreshIntervalInMin int
}

type FRedisConfig struct {
	Clustered bool
	Addr      string
	Password  string
	Db        int
	PoolSize  int
	// HeartbeatFailThreshold — C3: heartbeat write 가 N 연속 실패 시 lobbyd 가
	// graceful self-shutdown 트리거. 0 (yml 누락) 면 disabled. 3 권장 (운영자가
	// 일시적 Redis hiccup 으로 노드가 죽지 않도록 충분한 retry 윈도우).
	HeartbeatFailThreshold int
}

type FMailConfig struct {
	MailRemovalThresholdDays int
	Capacity                 int
}

type FGmServiceConfig struct {
	BindAddr     string
	ReadTimeout  int
	WriteTimeout int
}

type FAppleStore struct {
	KeyId           string
	KeyFile         []byte
	BundleId        string
	IssuerId        string
	ProductIdPrefix string
}

type FGoogleStore struct {
	PackageName     string
	KeyFile         []byte
	ProductIdPrefix string
}

type FOneStore struct {
	Enabled         bool
	ClientId        string
	ClientSecret    string
	ProductIdPrefix string
	EnableSandbox   bool
}

type FGalaxyStore struct {
	Enabled         bool
	PackageName     string
	KeyId           string
	KeyFile         []byte
	ProductIdPrefix string
}

type FInAppStore struct {
	Enabled     bool
	AppleStore  FAppleStore
	GoogleStore FGoogleStore
	OneStore    FOneStore
	GalaxyStore FGalaxyStore
}

type FAppSealing struct {
	Enabled    bool
	Credential string
	IV         string
	Key        string
}

type FAdMob struct {
	Enabled    bool
	Url        string
	ReqTimeout time.Duration
}

type FGemini struct {
	ApiKey       string
	Model        string
	Parallel     int
	CacheExpire  time.Duration
	ReqQueueSize int
	ReqTimeout   time.Duration
}

type FGameRule struct {
	CheckMissingHangulGlyph        bool
	AdvGotoPrevAreaWhenLoseAtFirst bool
	AdvRepeatCurrentWhenLose       bool
	ArenaPreSettlementMarginSec    int
	ArenaPostSettlementMarginSec   int
	ArenaShouldRewardWinner        bool
	ArenaShouldRewardLoser         bool
	GenNicknameAuto                bool
	UseGlobalNicknamePolicy        bool
	GlobalSummonWinFirst           bool
	RestrictChangeToFirstCluster   bool
	MateAdvRankingInCluster        bool
	GuildViceAssumeMasterAfter     time.Duration
	GuildMemberAssumeMasterAfter   time.Duration
	DgTrainingFinishMarginSec      int
	UseGmtForMonthDay              bool
}

type FComebackAccount struct {
	NormalRebateDiamondRate float64
	InactiveDays            int
	IsEventEnabled          bool
	EventRebateDiamondRate  float64
	EventInactiveDays       int
	EventStartTime          time.Time
	EventEndTime            time.Time

	Proto co.FComebackConfig
}

type FItemDiffLog struct {
	Enabled      bool
	UrlsExcluded map[string]bool
}

type FSESConfig struct {
	AWSProfile   string
	Sender       string
	TemplateName string
	CodeLifeTime time.Duration
}

type FSesForGlobal struct {
	Enabled       bool
	Senders       [cms.ClientLanguageMax]string
	TemplateNames [cms.ClientLanguageMax]string
}

const AppName string = "lobbyd"
const AppShortName string = "LD"
const UserSvcName string = "User"
const GmSvcName string = "GmService"
const HeaderSessionIdKey string = "X-Secret-Session"
const AdBonusCount = int(cms.TimeRewardAdBonusSec / cms.TimeRewardIntervalSec)

var SelfJWTConfig FSelfJWTConfig
var GoTestingStarted bool
var GoTestingCleanup bool
var RunEnv string
var RestoreLookupField string
var MoveServer string
var IntegrateAllServers bool
var Locale string
var PanicTestCreateTalent bool
var PanicTestDevAccountPrefix string
var PanicTestHealth bool
var ShutdownTimeout time.Duration
var UserBindAddr string
var TrustedProxies []string
var ReqMethodSessionId EReqMethodSessionId
var SessionTimeout time.Duration
var IdleTimeout time.Duration
var ReadHeaderTimeout time.Duration
var MaxHeaderBytes int
var PreAcceptQueue int
var CompressionEnabled bool
var CompressionExcludedPaths []string
var CompressionSizeThreshold int
var WdbConfig dbe.FConfig
var WredisConfig FRedisConfig
var AidRangeMin int
var AidRangeMax int
var AidMaxZeroDigit int
var AidFetchSize int
var CacheEnabled bool
var CacheTimeout time.Duration
var CacheMaxEntries int
var SqflakeNodeId int
var CheatEnabled bool
var TimeZoneUtcOffsetInSec int32
var ClientMinRankingRefreshInterval time.Duration
var ClientMinRankingRefreshIntervalMargin time.Duration
var UserStatMinUpdateInterval time.Duration
// var UserStatUpdateMode cms.EHeroStatUpdateMode // FS1: HeroStat CMS 미구현
var UserStatDebug bool
var GlobalAntiSpamLog []config.FAntiSpamEntry
var SessionAntiSpamLog []config.FAntiSpamEntry
var TalentCreateCooltime time.Duration
var MailConfig FMailConfig
var BlockExceptGm atomic.Bool
var GmForceLowestRankScore atomic.Bool
var UserIntentionalDelay time.Duration
var ResetCycleHour int
var ResetCycleWeekday time.Weekday
var ResetCycleDay int
var AdPassCount int
var AdPassDuration time.Duration
var AdNotiMargin time.Duration
var TimeRewardInterval time.Duration
var TimeRewardIntervalSec int
var InAppStore FInAppStore
var AppSealing FAppSealing
var AdMob FAdMob
var Gemini FGemini
var GameRule FGameRule
var ComebackAccount FComebackAccount
var ItemDiffLog FItemDiffLog
var RequiredVersions [cms.ClientPlatformMax][3]int
var BlockDevLogin atomic.Bool
var SESConfig FSESConfig
var SesForGlobal FSesForGlobal

// gm listen port
var GmServiceConfig FGmServiceConfig

// pushd — Phase G1: lobbyd→pushd RPC 는 wredis registry 의 live entry 기반 라우팅
// 으로 전환. 정적 PushdBindAddr 는 더 이상 사용하지 않으며 G4 에서 제거됨.
var IsPushdEnabled bool
var PushdReqTimeout time.Duration

// profile
var IsProfileEnabled bool
var ProfileBindAddr string

// metrics
var IsMetricsEnabled bool
var MetricsBindAddr string
var MetricsSamplingRate int
var MetricsWithProcessCollector bool
var MetricsWithGoCollector bool

func InitBeforeApp() {
	flag.StringVar(&RunEnv, "env", "development", "run environment of development or production")

	flag.StringVar(&RestoreLookupField, "restore_lookup", "",
		"restore specified lookup field of redis from database")

	flag.StringVar(&MoveServer, "move_server", "",
		"-move_server <source_server_id> <target_server_id>")

	flag.BoolVar(&IntegrateAllServers, "integrate_all_servers", false,
		"change all users' server id according to users table")

	usage := flag.Bool("help", false, "show usage")

	flag.Parse()

	if *usage {
		flag.Usage()
		os.Exit(0)
	}
}

func InitAfterApp() error {
	var err error

	RunEnv = config.GetRunEnv()

	Locale = config.GetString("locale")

	SelfJWTConfig = FSelfJWTConfig{
		Enabled: config.GetBool("selfJWT.enabled"),
	}
	if SelfJWTConfig.Enabled {
		SelfJWTConfig.Issuer = config.GetString("selfJWT.issuer")
		SelfJWTConfig.PrivateKeyFile = file.FindAbsoluteFilePath(config.GetString("selfJWT.privateKeyFile"))
		SelfJWTConfig.PublicKeyFile = file.FindAbsoluteFilePath(config.GetString("selfJWT.publicKeyFile"))
		SelfJWTConfig.RefreshIntervalInMin = config.GetInt("selfJWT.refreshIntervalInMin")
	}

	PanicTestCreateTalent = config.GetBool("panic.test.createTalent")
	PanicTestDevAccountPrefix = config.GetString("panic.test.devAccountPrefix")
	PanicTestHealth = config.GetBool("panic.test.health")

	ShutdownTimeout = time.Second * time.Duration(config.GetInt("shutdownTimeoutSec"))

	UserBindAddr = config.GetString("user.bindAddr")
	TrustedProxies = config.GetStringSlice("user.trustedProxies")
	ReqMethodSessionId, err = toReqMethodSessionId(config.GetString("user.reqMethodSessionId"))
	if err != nil {
		return err
	}
	SessionTimeout = time.Second * time.Duration(config.GetInt("user.sessionTimeoutSec"))
	IdleTimeout = time.Second * time.Duration(config.GetInt("user.idleTimeoutSec"))
	ReadHeaderTimeout = time.Second * time.Duration(config.GetInt("user.readHeaderTimeoutSec"))
	MaxHeaderBytes = config.GetInt("user.maxHeaderKb") << 10
	PreAcceptQueue = config.GetInt("user.preAcceptQueue")
	CompressionEnabled = config.GetBool("user.compression.enabled")
	CompressionExcludedPaths = config.GetStringSlice("user.compression.excludedPaths")
	CompressionSizeThreshold = config.GetInt("user.compression.sizeThreshold")
	CacheEnabled = config.GetBool("user.cache.enabled")
	CacheTimeout = time.Hour * time.Duration(config.GetInt("user.cache.timeoutHour"))
	CacheMaxEntries = config.GetInt("user.cache.maxEntries")
	BlockExceptGm.Store(config.GetBool("user.blockExceptGm"))
	BlockDevLogin.Store(config.GetBool("user.blockDevLogin"))
	GmForceLowestRankScore.Store(config.GetBool("user.gmForceLowestRankScore"))
	UserIntentionalDelay = time.Millisecond * time.Duration(config.GetInt("user.intentionalDelayMs"))

	globalAntiSpamLog, sessionAntiSpamLog, err := config.LoadAntiSpamLog("user")
	if err != nil {
		return err
	}
	GlobalAntiSpamLog = globalAntiSpamLog
	SessionAntiSpamLog = sessionAntiSpamLog

	GmServiceConfig.BindAddr = config.GetString("gmService.bindAddr")
	GmServiceConfig.ReadTimeout = config.GetInt("gmService.readTimeout")
	GmServiceConfig.WriteTimeout = config.GetInt("gmService.writeTimeout")

	WdbConfig.DataSource = config.GetString("wdb.datasource")
	WdbConfig.MaxOpenConns = config.GetInt("wdb.maxOpenConns")
	WdbConfig.MaxIdleConns = config.GetInt("wdb.maxIdleConns")
	WdbConfig.MaxLifeTime = time.Second * time.Duration(config.GetInt("wdb.maxLifeTimeSec"))
	WdbConfig.MaxIdleTime = time.Second * time.Duration(config.GetInt("wdb.maxIdleTimeSec"))
	WdbConfig.BatchInTransaction = config.GetBool("wdb.batchInTransaction")

	WredisConfig.Clustered = config.GetBool("wredis.clustered")
	WredisConfig.Addr = config.GetString("wredis.addr")
	WredisConfig.Password = config.GetString("wredis.password")
	WredisConfig.Db = config.GetInt("wredis.db")
	WredisConfig.PoolSize = config.GetInt("wredis.poolSize")
	WredisConfig.HeartbeatFailThreshold = config.GetInt("wredis.heartbeatFailThreshold")

	IsPushdEnabled = config.GetBool("pushd.enabled")
	PushdReqTimeout = time.Millisecond * time.Duration(config.GetInt("pushd.reqTimeoutMs"))

	IsProfileEnabled = config.GetBool("profile.enabled")
	ProfileBindAddr = config.GetString("profile.bindAddr")

	IsMetricsEnabled = config.GetBool("metrics.enabled")
	MetricsBindAddr = config.GetString("metrics.bindAddr")
	MetricsSamplingRate = config.GetInt("metrics.samplingRate")
	MetricsWithProcessCollector = config.GetBool("metrics.withProcessCollector")
	MetricsWithGoCollector = config.GetBool("metrics.withGoCollector")

	AidRangeMin = config.GetInt("accountId.range.min")
	AidRangeMax = config.GetInt("accountId.range.max")
	AidMaxZeroDigit = config.GetInt("accountId.maxZeroDigit")
	AidFetchSize = config.GetInt("accountId.fetchSize")
	if AidRangeMin >= AidRangeMax {
		return fmt.Errorf("accountId.range.min >= accountId.range.max")
	}

	SqflakeNodeId = config.GetInt("sqflake.nodeId")
	WdbConfig.SqflakeNodeId = SqflakeNodeId

	MailConfig.MailRemovalThresholdDays = config.GetInt("mail.removalThresholdDays")
	MailConfig.Capacity = config.GetInt("mail.capacity")

	CheatEnabled = config.GetBool("cheatEnabled")

	ClientMinRankingRefreshIntervalMargin =
		time.Duration(config.GetInt("ranking.clientMinRankingRefreshIntervalMarginSec")) * time.Second

	UserStatMinUpdateInterval = time.Second *
		time.Duration(config.GetInt("heroStat.minUpdateIntervalSec"))
	// FS1: UserStatUpdateMode CMS 미구현 - 차후 복원
	// if err := UserStatUpdateMode.Set(config.GetString("heroStat.updateMode")); err != nil {
	// 	return fmt.Errorf("invalid heroStat.updateMode: %w", err)
	// }
	UserStatDebug = config.GetBool("heroStat.debug")

	AdPassCount = config.GetInt("ad.passCount")
	AdPassDuration = time.Duration(config.GetInt("ad.passDurationMin")) * time.Minute
	AdNotiMargin = time.Duration(config.GetInt("ad.notiMarginSec")) * time.Second

	// In app purchase
	InAppStore.Enabled = config.GetBool("iap.enabled")
	if InAppStore.Enabled {
		InAppStore.AppleStore = FAppleStore{
			KeyId:           config.GetString("iap.apple.keyId"),
			BundleId:        config.GetString("iap.apple.bundleId"),
			IssuerId:        config.GetString("iap.apple.issuerId"),
			ProductIdPrefix: config.GetString("iap.apple.productIdPrefix"),
		}
		InAppStore.GoogleStore = FGoogleStore{
			PackageName:     config.GetString("iap.google.packageName"),
			ProductIdPrefix: config.GetString("iap.google.productIdPrefix"),
		}
		InAppStore.OneStore = FOneStore{
			Enabled:         config.GetBool("iap.oneStore.enabled"),
			ClientId:        config.GetString("iap.oneStore.clientId"),
			ClientSecret:    config.GetString("iap.oneStore.clientSecret"),
			ProductIdPrefix: config.GetString("iap.oneStore.productIdPrefix"),
			EnableSandbox:   config.GetBool("iap.oneStore.enableSandbox"),
		}
		InAppStore.GalaxyStore = FGalaxyStore{
			Enabled:         config.GetBool("iap.galaxyStore.enabled"),
			PackageName:     config.GetString("iap.galaxyStore.packageName"),
			KeyId:           config.GetString("iap.galaxyStore.keyId"),
			ProductIdPrefix: config.GetString("iap.galaxyStore.productIdPrefix"),
		}
		appleKeyFilePath := file.FindAbsoluteFilePath(config.GetString("iap.apple.keyFile"))
		if keyFile, err := os.ReadFile(appleKeyFilePath); err == nil {
			InAppStore.AppleStore.KeyFile = keyFile
		}
		googleKeyFilePath := file.FindAbsoluteFilePath(config.GetString("iap.google.keyFile"))
		if keyFile, err := os.ReadFile(googleKeyFilePath); err == nil {
			InAppStore.GoogleStore.KeyFile = keyFile
		}
		if InAppStore.GalaxyStore.Enabled {
			galaxyKeyFilePath := file.FindAbsoluteFilePath(config.GetString("iap.galaxyStore.keyFile"))
			if keyFile, err := os.ReadFile(galaxyKeyFilePath); err == nil {
				InAppStore.GalaxyStore.KeyFile = keyFile
			}
		}
	}

	Gemini.ApiKey = config.GetString("gemini.apiKey")
	Gemini.Model = config.GetString("gemini.model")
	Gemini.Parallel = config.GetInt("gemini.parallel")
	Gemini.CacheExpire = time.Hour * time.Duration(config.GetInt("gemini.cacheExpireHour"))
	Gemini.ReqQueueSize = config.GetInt("gemini.reqQueueSize")
	Gemini.ReqTimeout = time.Second * time.Duration(config.GetInt("gemini.reqTimeoutSec"))

	// AdMob에서 광고 검증 데이터 가져오기 위한 설정
	AdMob.Enabled = config.GetBool("ad.admob.enabled")
	AdMob.Url = config.GetString("ad.admob.url")
	AdMob.ReqTimeout = time.Millisecond * time.Duration(config.GetInt("ad.admob.reqTimeoutMs"))

	GameRule.CheckMissingHangulGlyph = config.GetBool("gameRule.checkMissingHangulGlyph")
	GameRule.AdvGotoPrevAreaWhenLoseAtFirst =
		config.GetBool("gameRule.advGotoPrevAreaWhenLoseAtFirst")
	GameRule.AdvRepeatCurrentWhenLose =
		config.GetBool("gameRule.advRepeatCurrentWhenLose")
	GameRule.ArenaPreSettlementMarginSec = config.GetInt("gameRule.arenaPreSettlementMarginSec")
	GameRule.ArenaPostSettlementMarginSec = config.GetInt("gameRule.arenaPostSettlementMarginSec")
	GameRule.ArenaShouldRewardWinner = config.GetBool("gameRule.arenaShouldRewardWinner")
	GameRule.ArenaShouldRewardLoser = config.GetBool("gameRule.arenaShouldRewardLoser")
	GameRule.GenNicknameAuto = config.GetBool("gameRule.genNicknameAuto")
	GameRule.UseGlobalNicknamePolicy = config.GetBool("gameRule.useGlobalNicknamePolicy")
	GameRule.GlobalSummonWinFirst = config.GetBool("gameRule.globalSummonWinFirst")
	GameRule.RestrictChangeToFirstCluster =
		config.GetBool("gameRule.restrictChangeToFirstCluster")
	GameRule.MateAdvRankingInCluster = config.GetBool("gameRule.mateAdvRankingInCluster")
	GameRule.GuildViceAssumeMasterAfter = time.Duration(
		config.GetInt("gameRule.guildViceAssumeMasterAfterMin")) * time.Minute
	GameRule.GuildMemberAssumeMasterAfter = time.Duration(
		config.GetInt("gameRule.guildMemberAssumeMasterAfterMin")) * time.Minute
	GameRule.DgTrainingFinishMarginSec = config.GetInt("gameRule.dgTrainingFinishMarginSec")
	GameRule.UseGmtForMonthDay = config.GetBool("gameRule.useGmtForMonthDay")

	loadComebackAccount()

	ItemDiffLog.Enabled = config.GetBool("itemDiffLog.enabled")
	ItemDiffLog.UrlsExcluded = make(map[string]bool)
	for _, url := range config.GetStringSlice("itemDiffLog.urlsExcluded") {
		ItemDiffLog.UrlsExcluded[url] = true
	}

	setTimeZoneUtfOffset()

	AppSealing = FAppSealing{
		Enabled:    config.GetBool("appSealing.enabled"),
		Credential: config.GetString("appSealing.credential"),
		IV:         config.GetString("appSealing.iv"),
		Key:        config.GetString("appSealing.key"),
	}

	if err := loadRanking(); err != nil {
		return err
	}

	if err := loadRequiredVersions(); err != nil {
		return err
	}

	if err := loadAntiHack(); err != nil {
		return err
	}

	return nil
}

func InitAfterCms() error {
	if err := loadCvar(); err != nil {
		return err
	}

	if err := loadSESConfig(); err != nil {
		return err
	}

	ClientMinRankingRefreshInterval = time.Duration(cms.RankingRefreshIntervalSec) * time.Second

	TalentCreateCooltime = time.Duration(cms.TalentCreateCooltimeSec) * time.Second
	TimeRewardInterval = time.Duration(cms.TimeRewardIntervalSec) * time.Second
	TimeRewardIntervalSec = int(cms.TimeRewardIntervalSec)

	overrideResetCycle()

	zapper.Info("Config",
		"CheatEnabled", CheatEnabled,
		"IsPushdEnabled", IsPushdEnabled,
		"AdMobEnabled", AdMob.Enabled,
		"PanicTestHealth", PanicTestHealth,
		"PanicTestCreateTalent", PanicTestCreateTalent,
		"PanicTestDevAccountPrefix", PanicTestDevAccountPrefix,
		"UserIntentionalDelay", UserIntentionalDelay,
	)

	zapper.Debug("Config in detail",
		"PushdReqTimeout", PushdReqTimeout,
		"AdMobUrl", AdMob.Url,
		"AdMobReqTimeout", AdMob.ReqTimeout,
		"ItemDIffLogEnabled", ItemDiffLog.Enabled,
		"ItemDiffLogUrlsExcluded", container.MapKeyToSlice(ItemDiffLog.UrlsExcluded),
		"ComebackAccountEventStartTime", ComebackAccount.EventStartTime,
		"ComebackAccountEventEndTime", ComebackAccount.EventEndTime,
		"SesForGlobalEnabled", SesForGlobal.Enabled,
		"RestrictChangeToFirstCluster", GameRule.RestrictChangeToFirstCluster,
		"DgTrainingFinishMarginSec", GameRule.DgTrainingFinishMarginSec,
		"UseGmtForMonthDay", GameRule.UseGmtForMonthDay,
	)

	if err := loadShop(); err != nil {
		return fmt.Errorf("failed to load shop: %w", err)
	}

	return nil
}

func InitAfterCmsForBot() error {
	ClientMinRankingRefreshInterval = time.Duration(cms.RankingRefreshIntervalSec) * time.Second

	TalentCreateCooltime = time.Duration(cms.TalentCreateCooltimeSec) * time.Second
	TimeRewardInterval = time.Duration(cms.TimeRewardIntervalSec) * time.Second
	TimeRewardIntervalSec = int(cms.TimeRewardIntervalSec)

	return nil
}

func setTimeZoneUtfOffset() {
	t := time.Now()
	_, offset := t.Zone()
	TimeZoneUtcOffsetInSec = int32(offset)
}

func overrideResetCycle() {
	if config.GetBool("resetCycle.daily.override") {
		ResetCycleHour = config.GetInt("resetCycle.daily.value")
	} else {
		ResetCycleHour = int(cms.ResetCycleHour)
	}

	if config.GetBool("resetCycle.weekly.override") {
		ResetCycleWeekday = time.Weekday(config.GetInt("resetCycle.weekly.value"))
	} else {
		ResetCycleWeekday = time.Weekday(int(cms.ResetCycleWeekday))
	}

	if config.GetBool("resetCycle.monthly.override") {
		ResetCycleDay = config.GetInt("resetCycle.monthly.value")
	} else {
		ResetCycleDay = int(cms.ResetCycleDay)
	}
}

func loadRequiredVersions() error {
	for i := 0; i < int(cms.ClientPlatformMax); i++ {
		platform := "etc"
		if i != 0 {
			platform = strings.ToLower(cms.EClientPlatform(i).String())
		}
		key := fmt.Sprintf("version.%s.required", platform)
		required := config.GetString(key)
		if len(required) == 0 {
			if len(RequiredVersions[0]) == 0 {
				return fmt.Errorf("required version for etc not found")
			}
			RequiredVersions[i] = RequiredVersions[0]
		} else {
			version, err := num.ToVersionNumber(required)
			if err != nil {
				return fmt.Errorf("invalid required version for %s: %s", platform, err)
			}
			RequiredVersions[i] = version
		}
	}

	zapper.Info("Required versions", "IOS", RequiredVersions[cms.ClientPlatformIOS],
		"AOS", RequiredVersions[cms.ClientPlatformAOS])

	return nil
}

func loadSESConfig() error {
	profile := config.GetString("ses.aws.profile")

	sender := config.GetString("ses.email.sender")
	if err := aws_ses.IsValidEmailAddress(sender); err != nil {
		return err
	}

	templateName := config.GetString("ses.email.templateName")
	if templateName == "" {
		return fmt.Errorf("empty ses template name")
	}

	codeLifeTimeInSec := time.Duration(config.GetInt("ses.email.codeLifeTimeInSec")) * time.Second

	SESConfig = FSESConfig{
		AWSProfile:   profile,
		Sender:       sender,
		TemplateName: templateName,
		CodeLifeTime: codeLifeTimeInSec,
	}

	// FS1: SesForGlobal - cms.ClientLangCode 미구현으로 주석 처리. 차후 복원.
	// SesForGlobal.Enabled = config.GetBool("sesForGlobal.enabled")
	//
	// globalTemplateNamePrefix := config.GetString("sesForGlobal.templateNamePrefix")
	// for lang := range cms.ClientLanguageMax {
	// 	if lang == cms.ClientLanguageNone {
	// 		continue
	// 	}
	//
	// 	SesForGlobal.TemplateNames[lang] = globalTemplateNamePrefix + lang.String()
	//
	// 	senderKey := fmt.Sprintf("sesForGlobal.senders.%s", cms.ClientLangCode[lang])
	// 	if !config.IsSet(senderKey) {
	// 		return fmt.Errorf("sesForGlobal sender for %s not set", cms.ClientLangCode[lang])
	// 	}
	//
	// 	SesForGlobal.Senders[lang] = config.GetString(senderKey)
	// }

	return nil
}

func loadComebackAccount() {
	ComebackAccount.NormalRebateDiamondRate =
		config.GetFloat64("comebackAccount.normalRebateDiamondRate")
	ComebackAccount.InactiveDays = config.GetInt("comebackAccount.inactiveDays")
	ComebackAccount.IsEventEnabled = config.GetBool("comebackAccount.event.enabled")
	ComebackAccount.EventRebateDiamondRate =
		config.GetFloat64("comebackAccount.event.rebateDiamondRate")
	ComebackAccount.EventInactiveDays = config.GetInt("comebackAccount.event.inactiveDays")
	ComebackAccount.EventStartTime = config.GetTime("comebackAccount.event.schedule.start")
	ComebackAccount.EventEndTime = config.GetTime("comebackAccount.event.schedule.end")

	ComebackAccount.Proto = co.FComebackConfig{
		NormalDiamondRate: ComebackAccount.NormalRebateDiamondRate,
		EventEnabled:      ComebackAccount.IsEventEnabled,
		EventDiamondRate:  ComebackAccount.EventRebateDiamondRate,
		InactiveDays:      int32(ComebackAccount.InactiveDays),
		EventStartUs:      cms.FI64Id(ComebackAccount.EventStartTime.Unix()),
		EventEndUs:        cms.FI64Id(ComebackAccount.EventEndTime.Unix()),
	}
}
