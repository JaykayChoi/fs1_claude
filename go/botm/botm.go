package main

import (
	"fs1/botm/gconf"
	"fs1/botm/genv"
	"fs1/botm/man"
	"fs1/botm/route"
	"fs1/cms"
	"fs1/common/app"
	"fs1/common/websvc"
	"fs1/common/zapper"
	"time"
)

func main() {
	gconf.InitBeforeApp()

	app.Init(&app.FContext{
		Name:      gconf.AppName,
		ShortName: gconf.AppShortName,
		RunEnv:    gconf.RunEnv,
	})

	initToServe()
	serve()
	cleanupAfterServe()
}

func initToServe() {
	if err := gconf.InitAfterApp(); err != nil {
		zapper.Fatal("Cannot initialize gconf", "Error", err)
	}

	zapper.Debug("Loading cms")

	if err := cms.Init("", ""); err != nil {
		zapper.Fatal("Cannot initialize cms", "Error", err)
	}

	man.Init()
}

func cleanupAfterServe() {
	man.Terminate()
	app.Cleanup()
}

func serve() {
	w := websvc.Init(&websvc.FDesc{
		Name:            gconf.ViewerSvcName,
		BindAddr:        gconf.ViewerBindAddr,
		ShutdownTimeout: gconf.ShutdownTimeout,
	})

	route.Init(w)
	autoStartBots()
	w.RunUntilSiganl()
}

func autoStartBots() {
	if !gconf.FlagAuto {
		return
	}

	go func() {
		time.Sleep(1 * time.Second)
		man.GMan.StartBots(genv.NewStartFlags())
	}()
}
