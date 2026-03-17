package main

import (
	"fs1/common/app"
	"fs1/common/websvc"
	"fs1/common/zapper"
	"os"
	"runtime/pprof"

	"fs1/etcd/gconf"
	"fs1/etcd/maintenance"
	"fs1/etcd/route"
	"fs1/etcd/route/endpoint"
	"fs1/etcd/route/gm"
	"fs1/etcd/selector"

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
		zapper.Error("maintenace initialization failed", "error", err)
	}

	svcs := initSvcs()
	route.Init(svcs)
	websvc.RunUntilSignal(svcs, nil)

	app.Cleanup()
}

func initSvcs() []*websvc.FWebSvc {
	ew := websvc.Init(&websvc.FDesc{
		Name:              gconf.PlayerSvcConfig.Name,
		BindAddr:          gconf.PlayerSvcConfig.BindAddr,
		ShutdownTimeout:   gconf.ShutdownTimeout,
		ReadHeaderTimeout: gconf.PlayerSvcConfig.ReadHeaderTimeout,
		ReadTimeout:       gconf.PlayerSvcConfig.ReadHeaderTimeout * 2,
		MaxHeaderBytes:    gconf.PlayerSvcConfig.MaxHeaderBytes,
		PreAcceptQueue:    gconf.PlayerSvcConfig.PreAcceptQueue,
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
