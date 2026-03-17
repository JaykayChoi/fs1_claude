package gconf

import (
	"flag"
	"fs1/common/config"
	"os"
	"time"
)

const AppName string = "bot viewer"
const AppShortName string = "BV"
const AppFyneId string = "com.fs1.botv"
const HeaderSessionIdKey string = "X-Secret-Session"

var RunEnv string

var LoginStepDelay time.Duration
var BotmConnectAddr string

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

	LoginStepDelay = time.Millisecond * time.Duration(config.GetInt("loginStepDelayMs"))
	BotmConnectAddr = config.GetString("botm.connectAddr")

	return nil
}
