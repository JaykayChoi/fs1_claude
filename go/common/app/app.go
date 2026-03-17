package app

import (
	"flag"
	"fs1/common/config"
	"fs1/common/zapper"
	"log"
	"os"
	"time"
)

type FContext struct {
	Name              string   // used in normal logging eg) codegen
	ShortName         string   // used in environment variable eg) CG
	ConfigFolders     []string // folders for config files, default is ./config
	RunEnv            string   // developement or production: if empty, default is development
	IgnoreUnusedFlags bool

	startTime time.Time
}

var gInitialized bool = false
var gCtx *FContext

// if failed, bye~
func Init(ctx *FContext) {
	gCtx = ctx
	gCtx.startTime = time.Now()

	if len(gCtx.RunEnv) > 0 {
		// config will use it, should be set before initializaing config
		os.Setenv(config.EnvKey, gCtx.RunEnv)
	}

	if err := config.Init(ctx.ShortName, gCtx.ConfigFolders...); err != nil {
		log.Fatalf("Config failed: %v", err)
	}

	if err := zapper.Init(config.Sub("log")); err != nil {
		log.Fatalf("Zapper failed: %v", err)
	}

	if !gCtx.IgnoreUnusedFlags && len(flag.Args()) > 0 {
		zapper.Debug("Remaining unknown arugments", "Args", flag.Args())
	}

	zapper.Info("Init app",
		"Name", gCtx.Name,
		"RunEnv", config.GetRunEnv(),
		"Console", zapper.ConsoleLevel(),
		"File", zapper.FileLevel())

	gInitialized = true
}

// call it before you exit if you don't want to miss any log
func Cleanup() {
	if !gInitialized {
		return
	}

	elasped := time.Since(gCtx.startTime)
	zapper.Info("Cleanup app", "Name", gCtx.Name, "Runtime", elasped)

	zapper.Cleanup()
}
