package main

import (
	"fs1/cms"
	"fs1/common/app"
	"fs1/common/websvc"
	"fs1/common/zapper"
	"fs1/pushd/gconf"
	"fs1/pushd/hub"
	"fs1/pushd/route"
	"fs1/pushd/route/chat"
	"fs1/pushd/route/noti"
	"fs1/pushd/route/pref"
	"os"
	"runtime/pprof"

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

	if err := cms.Init("", ""); err != nil {
		zapper.Fatal("Cannot initialize cms", "Error", err)
	}

	if gconf.CpuProfile != "" {
		f, err := os.Create(gconf.CpuProfile)
		if err != nil {
			zapper.Fatal("Cannot create cpu profile", "Error", err)
		}
		pprof.StartCPUProfile(f)
		defer pprof.StopCPUProfile()
	}

	serve()

	app.Cleanup()
}

func serve() {
	if !hub.Start() {
		zapper.Error("Cannot start Hub.")
		return
	}

	svcs := initSvcs()

	route.Init(svcs)
	websvc.RunUntilSignal(svcs, hub.Close)

	hub.Shutdown()
}

func initSvcs() []*websvc.FWebSvc {
	nw := websvc.Init(&websvc.FDesc{
		Name:              gconf.NotiSvcConfig.Name,
		BindAddr:          gconf.NotiSvcConfig.BindAddr,
		ShutdownTimeout:   gconf.ShutdownTimeout,
		ReadHeaderTimeout: gconf.NotiSvcConfig.ReadHeaderTimeout,
		ReadTimeout:       gconf.NotiSvcConfig.ReadHeaderTimeout * 2,
		MaxHeaderBytes:    gconf.NotiSvcConfig.MaxHeaderBytes,
		PreAcceptQueue:    gconf.NotiSvcConfig.PreAcceptQueue,
		MiddleWareCb: func(engine *gin.Engine) {
			engine.Use(hub.NotiHandler)
		},
		RouterCb: func(engine *gin.Engine) {
			noti.RouteNoti(engine)
		},
	})

	cw := websvc.Init(&websvc.FDesc{
		Name:              gconf.ChatSvcConfig.Name,
		BindAddr:          gconf.ChatSvcConfig.BindAddr,
		ShutdownTimeout:   gconf.ShutdownTimeout,
		ReadHeaderTimeout: gconf.ChatSvcConfig.ReadHeaderTimeout,
		ReadTimeout:       gconf.ChatSvcConfig.ReadHeaderTimeout * 2,
		MaxHeaderBytes:    gconf.ChatSvcConfig.MaxHeaderBytes,
		PreAcceptQueue:    gconf.ChatSvcConfig.PreAcceptQueue,
		MiddleWareCb: func(engine *gin.Engine) {
			engine.Use(hub.SessionHandler)
		},
		RouterCb: func(engine *gin.Engine) {
			chat.RouteChat(engine)
		},
	})

	pf := websvc.Init(&websvc.FDesc{
		Name:              gconf.PrefSvcConfig.Name,
		BindAddr:          gconf.PrefSvcConfig.BindAddr,
		ShutdownTimeout:   gconf.ShutdownTimeout,
		ReadHeaderTimeout: gconf.PrefSvcConfig.ReadHeaderTimeout,
		ReadTimeout:       gconf.PrefSvcConfig.ReadHeaderTimeout * 2,
		MaxHeaderBytes:    gconf.PrefSvcConfig.MaxHeaderBytes,
		PreAcceptQueue:    gconf.PrefSvcConfig.PreAcceptQueue,
		MiddleWareCb: func(engine *gin.Engine) {
			engine.Use(hub.SessionHandler)
		},
		RouterCb: func(engine *gin.Engine) {
			pref.RoutePref(engine)
		},
	})

	svcs := []*websvc.FWebSvc{nw, cw, pf}
	return svcs
}
