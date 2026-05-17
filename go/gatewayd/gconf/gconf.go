package gconf

import (
	"flag"
	"fmt"
	"fs1/common/config"
	"fs1/common/wredis"
	"fs1/common/zapper"
	"fs1/proto/co"
	"os"
	"time"

	"github.com/robfig/cron/v3"
)

const AppName string = "gatewayd"
const AppShortName string = "GW"
const UserAgentKey string = "user-agent"

// Service names — flow into websvc.FDesc.Name → log fields, metric labels,
// operational dashboards. Extracted to const so gconf_test.go can guard
// against accidental revert to historical "EtcSvc"/etc.
const UserSvcName string = "UserSvc"
const GmSvcName string = "GmSvc"

// applyDefaultSvcNames seeds UserSvcConfig.Name and GmSvcConfig.Name from the
// canonical const. Extracted from InitAfterApp so gconf_test can verify the
// runtime assignment — catches the "someone replaces UserSvcName const ref with
// a string literal" regression that the const test alone cannot detect.
func applyDefaultSvcNames() {
	UserSvcConfig.Name = UserSvcName
	GmSvcConfig.Name = GmSvcName
}

var CpuProfile string

type FS3Config struct {
	Profile    string
	BucketName string
	VObjectKey string
	MObjectKey string
}

type FSvcConfig struct {
	Locale            string
	Name              string
	BindAddr          string
	ReadHeaderTimeout time.Duration
	MaxHeaderBytes    int
	PreAcceptQueue    int
}

type FUserSvcConfig struct {
	Locale string
	FSvcConfig
}

type FMaintenanceSchedule struct {
	StartCron     string
	DurationInMin int
}

type FVersionCtrl struct {
	UseS3         bool
	LocalFilePath string
}

type FSvcUrls struct {
	Patch      string
	Lobbyd     string
	Chat       string
	Preference string
}

var RunEnv string
var ShutdownTimeout time.Duration
var TrustedProxies []string
var UserSvcConfig FUserSvcConfig
var GmSvcConfig FSvcConfig
var S3Config FS3Config
var MaintenanceSchedule FMaintenanceSchedule
var VersionCtrl FVersionCtrl
var SvcUrls [MaxRedirectionUrlType]FSvcUrls
var WredisConfig wredis.FConfig
var GlobalAntiSpamLog []config.FAntiSpamEntry
var KvForClent []co.FKvPair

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

func InitAfterApp() error {
	RunEnv = config.GetRunEnv()

	globalAntiSpamLog, _, err := config.LoadAntiSpamLog("log")
	if err != nil {
		return err
	}
	GlobalAntiSpamLog = globalAntiSpamLog

	ShutdownTimeout = time.Second * time.Duration(config.GetInt("shutdownTimeoutSec"))
	TrustedProxies = config.GetStringSlice("user.trustedProxies")

	// Service names (UserSvcConfig.Name + GmSvcConfig.Name) set together to
	// keep operational identifiers in one canonical place.
	applyDefaultSvcNames()

	// For the client
	UserSvcConfig.Locale = config.GetString("user.locale")
	UserSvcConfig.BindAddr = config.GetString("user.bindAddr")
	UserSvcConfig.ReadHeaderTimeout = time.Second * time.Duration(config.GetInt("user.readHeaderTimeoutSec"))
	UserSvcConfig.MaxHeaderBytes = config.GetInt("user.maxHeaderKb") << 10
	UserSvcConfig.PreAcceptQueue = config.GetInt("user.preAcceptQueue")
	// For GM tool (Name already set via applyDefaultSvcNames above)
	GmSvcConfig.BindAddr = config.GetString("gmService.bindAddr")
	GmSvcConfig.ReadHeaderTimeout = time.Second * time.Duration(config.GetInt("gmService.readHeaderTimeoutSec"))
	GmSvcConfig.MaxHeaderBytes = config.GetInt("gmService.maxHeaderKb") << 10
	GmSvcConfig.PreAcceptQueue = config.GetInt("gmService.preAcceptQueue")
	// S3
	S3Config.Profile = config.GetString("s3.profile")
	S3Config.BucketName = config.GetString("s3.bucketName")
	S3Config.VObjectKey = config.GetString("s3.vFileName")
	S3Config.MObjectKey = config.GetString("s3.mFileName")
	// Wredis (service registry — Phase A0)
	WredisConfig.Addr = config.GetString("wredis.addr")
	WredisConfig.Password = config.GetString("wredis.password")
	WredisConfig.DB = config.GetInt("wredis.db")
	// Version control
	VersionCtrl = FVersionCtrl{
		UseS3:         config.GetBool("version.useS3"),
		LocalFilePath: fmt.Sprintf("%s/%s", config.GetString("version.localFilePath"), S3Config.VObjectKey),
	}
	// Urls
	for i := range MaxRedirectionUrlType {
		urlType := RedirectionUrlType(i)
		urlTypeStr := urlType.String()
		if urlTypeStr == "" {
			return fmt.Errorf("invalid redirection type: %d", urlType)
		}
		SvcUrls[urlType].Patch = config.GetString("urls." + urlTypeStr + ".patch")
		SvcUrls[urlType].Lobbyd = config.GetString("urls." + urlTypeStr + ".lobbyd")
		SvcUrls[urlType].Chat = config.GetString("urls." + urlTypeStr + ".chat")
		SvcUrls[urlType].Preference = config.GetString("urls." + urlTypeStr + ".preference")
	}
	// 정기 점검 설정
	expression := config.GetString("maintenance.startCron")
	if _, err := cron.ParseStandard(expression); err != nil {
		return fmt.Errorf("Invalid cron expression: %v\n", err)
	}
	MaintenanceSchedule.StartCron = expression
	MaintenanceSchedule.DurationInMin = config.GetInt("maintenance.durationInMin")

	// KVs
	if err := loadKvForClient(); err != nil {
		return err
	}

	return nil
}

func loadKvForClient() error {
	kvMap := config.GetStringMapString("kvForClient")
	if len(kvMap) == 0 {
		return fmt.Errorf("no kvForClient found or kvForClient is empty")
	}

	for k, v := range kvMap {
		KvForClent = append(KvForClent, co.FKvPair{
			Key:   k,
			Value: v,
		})

		zapper.Info("Loaded kvForClient", "Key", k, "Value", v)
	}

	return nil
}
