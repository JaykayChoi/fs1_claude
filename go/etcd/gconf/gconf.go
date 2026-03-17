package gconf

import (
	"flag"
	"fmt"
	"fs1/common/config"
	"fs1/common/zapper"
	"fs1/proto/co"
	"os"
	"time"

	"github.com/robfig/cron/v3"
)

const AppName string = "etcd"
const AppShortName string = "ED"
const UserAgentKey string = "user-agent"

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

type FPlayerSvcConfig struct {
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
var PlayerSvcConfig FPlayerSvcConfig
var GmSvcConfig FSvcConfig
var S3Config FS3Config
var MaintenanceSchedule FMaintenanceSchedule
var VersionCtrl FVersionCtrl
var SvcUrls [MaxRedirectionUrlType]FSvcUrls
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
	TrustedProxies = config.GetStringSlice("player.trustedProxies")

	// For the client
	PlayerSvcConfig.Name = "EtcSvc"
	PlayerSvcConfig.Locale = config.GetString("player.locale")
	PlayerSvcConfig.BindAddr = config.GetString("player.bindAddr")
	PlayerSvcConfig.ReadHeaderTimeout = time.Second * time.Duration(config.GetInt("player.readHeaderTimeoutSec"))
	PlayerSvcConfig.MaxHeaderBytes = config.GetInt("player.maxHeaderKb") << 10
	PlayerSvcConfig.PreAcceptQueue = config.GetInt("player.preAcceptQueue")
	// For GM tool
	GmSvcConfig.Name = "GmSvc"
	GmSvcConfig.BindAddr = config.GetString("gmService.bindAddr")
	GmSvcConfig.ReadHeaderTimeout = time.Second * time.Duration(config.GetInt("gmService.readHeaderTimeoutSec"))
	GmSvcConfig.MaxHeaderBytes = config.GetInt("gmService.maxHeaderKb") << 10
	GmSvcConfig.PreAcceptQueue = config.GetInt("gmService.preAcceptQueue")
	// S3
	S3Config.Profile = config.GetString("s3.profile")
	S3Config.BucketName = config.GetString("s3.bucketName")
	S3Config.VObjectKey = config.GetString("s3.vFileName")
	S3Config.MObjectKey = config.GetString("s3.mFileName")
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
