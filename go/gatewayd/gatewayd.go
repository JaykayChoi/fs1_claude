package main

import (
	"fs1/common/app"
	"fs1/common/websvc"
	"fs1/common/wredis"
	"fs1/common/zapper"
	"os"
	"runtime/pprof"

	"fs1/gatewayd/gconf"
	"fs1/gatewayd/maintenance"
	"fs1/gatewayd/route"
	"fs1/gatewayd/route/endpoint"
	"fs1/gatewayd/route/gm"
	"fs1/gatewayd/selector"

	"github.com/gin-gonic/gin"
)

func main() {
	gconf.InitBeforeApp()

	app.Init(&app.FContext{
		Name:      gconf.AppName,
		ShortName: gconf.AppShortName,
		RunEnv:    gconf.RunEnv,
	})

	if err := gconf.InitAfterApp(); err != nil {
		zapper.Fatal("InitAfterApp failed", "Error", err)
		return
	}

	// Phase A0 walking skeleton: connect to Redis registry. If Addr unset (older
	// config), wredis stays uninitialized and handleStatus falls back to static URLs.
	if gconf.WredisConfig.Addr != "" {
		if err := wredis.Init(&gconf.WredisConfig); err != nil {
			zapper.Error("wredis.Init failed — falling back to static URLs", "Error", err)
			// Non-fatal: gatewayd still serves static URLs from config. Phase A full
			// will harden this with last-known-good cache; walking skeleton just degrades.
		} else {
			defer wredis.Close()
		}
	}

	if gconf.CpuProfile != "" {
		f, err := os.Create(gconf.CpuProfile)
		if err != nil {
			zapper.Fatal("Cannot create cpu profile", "Error", err)
		}
		pprof.StartCPUProfile(f)
		defer pprof.StopCPUProfile()
	}

	if _, err := selector.RefreshVersion(); err != nil {
		zapper.Fatal("selector.Start() failed.", "Error", err)
		return
	}

	if _, err := maintenance.RefreshMaintenance(); err != nil {
		zapper.Error("maintenance initialization failed", "Error", err)
	}

	svcs := initSvcs()
	route.Init(svcs)
	websvc.RunUntilSignal(svcs, nil)

	app.Cleanup()
}

func initSvcs() []*websvc.FWebSvc {
	ew := websvc.Init(&websvc.FDesc{
		Name:              gconf.UserSvcConfig.Name,
		BindAddr:          gconf.UserSvcConfig.BindAddr,
		ShutdownTimeout:   gconf.ShutdownTimeout,
		ReadHeaderTimeout: gconf.UserSvcConfig.ReadHeaderTimeout,
		ReadTimeout:       gconf.UserSvcConfig.ReadHeaderTimeout * 2,
		MaxHeaderBytes:    gconf.UserSvcConfig.MaxHeaderBytes,
		PreAcceptQueue:    gconf.UserSvcConfig.PreAcceptQueue,
		RouterCb: func(engine *gin.Engine) {
			endpoint.Route(engine)
		},
	})

	gw := websvc.Init(&websvc.FDesc{
		Name:              gconf.GmSvcConfig.Name,
		BindAddr:          gconf.GmSvcConfig.BindAddr,
		ShutdownTimeout:   gconf.ShutdownTimeout,
		ReadHeaderTimeout: gconf.GmSvcConfig.ReadHeaderTimeout,
		ReadTimeout:       gconf.GmSvcConfig.ReadHeaderTimeout * 2,
		MaxHeaderBytes:    gconf.GmSvcConfig.MaxHeaderBytes,
		PreAcceptQueue:    gconf.GmSvcConfig.PreAcceptQueue,
		RouterCb: func(engine *gin.Engine) {
			gm.Route(engine)
		},
	})

	svcs := []*websvc.FWebSvc{ew, gw}
	return svcs
}
