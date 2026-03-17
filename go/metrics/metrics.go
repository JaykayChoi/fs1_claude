package main

import (
	"fs1/cms"
	"fs1/common/app"
	"fs1/common/webreq"
	"fs1/common/websvc"
	"fs1/common/zapper"
	"fs1/metrics/es"
	"fs1/metrics/gconf"
	"fs1/metrics/genv"
	"fs1/metrics/route"
	"time"
)

func main() {
	gconf.InitBeforeApp()

	app.Init(&app.FContext{
		Name:      gconf.AppName,
		ShortName: gconf.AppShortName,
		RunEnv:    gconf.RunEnv,
	})

	if err := gconf.InitAfterApp(); err != nil {
		zapper.Fatal("Cannot initialize gconf", "Error", err)
	}

	zapper.Debug("Loading cms")

	if err := cms.Init("", ""); err != nil {
		zapper.Fatal("Cannot initialize cms", "Error", err)
	}

	if err := genv.Init(); err != nil {
		zapper.Fatal("Cannot initialize genv", "Error", err)
	}

	if err := es.Init(); err != nil {
		zapper.Fatal("Cannot initialize elastic search", "Error", err)
	}

	serve()

	app.Cleanup()
}

func serve() {
	w := websvc.Init(&websvc.FDesc{
		Name:            gconf.ViewerSvcName,
		BindAddr:        gconf.ViewerBindAddr,
		ShutdownTimeout: gconf.ShutdownTimeout,
	})

	route.Init(w)

	if gconf.OpenBrowserAfterDuration > 0 {
		go func() {
			time.Sleep(gconf.OpenBrowserAfterDuration)
			zapper.Debug("Opening browser", "URL", gconf.ViewerBindAddr)
			url := "http://" + gconf.ViewerBindAddr
			if err := webreq.OpenBrowser(url); err != nil {
				zapper.Warn("Cannot open browser", "URL", url, "Error", err)
			}
		}()
	}

	w.RunUntilSiganl()
}
