package gconf

import (
	"flag"
	"fs1/common/config"
	"fs1/common/zapper"
	"os"
	"time"
)

const AppName string = "metrics viewer"
const AppShortName string = "MV"
const ViewerSvcName string = "Viewer"

var RunEnv string
var ShutdownTimeout time.Duration
var ViewerBindAddr string
var EsUrl string
var EsApiKey string
var EsIndexGlob string
var EsHitsSize int
var EsScrollContextDuration time.Duration
var EsConnectTimeout time.Duration
var CacheDir string
var OpenBrowserAfterDuration time.Duration

func InitBeforeApp() {
	flag.StringVar(&RunEnv, "env", "development", "run environment of development or production")
	usage := flag.Bool("help", false, "show usage")

	flag.Parse()

	if *usage {
		flag.Usage()
		os.Exit(0)
	}
}

func InitAfterApp() error {
	RunEnv = config.GetRunEnv()
	ShutdownTimeout = time.Second

	ViewerBindAddr = config.GetString("viewer.bindAddr")

	EsUrl = config.GetString("es.url")
	EsApiKey = config.GetString("es.apiKey")
	EsIndexGlob = config.GetString("es.indexPrefix") + "*"
	EsHitsSize = config.GetInt("es.hitsSize")
	EsScrollContextDuration =
		time.Duration(config.GetInt("es.scrollContextDurationSec")) * time.Second
	EsConnectTimeout =
		time.Duration(config.GetInt("es.connectTimeoutSec")) * time.Second

	CacheDir = config.GetString("cache.dir")
	OpenBrowserAfterDuration =
		time.Duration(config.GetInt("openBrowserAfterSec")) * time.Second

	zapper.Info("Elasticsearch config",
		"Url", EsUrl, "IndexGlob", EsIndexGlob, "HitsSize", EsHitsSize,
		"ScrollContextDuration", EsScrollContextDuration)

	return nil
}
