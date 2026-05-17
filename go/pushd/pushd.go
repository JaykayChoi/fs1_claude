package main

import (
	"fs1/cms"
	"fs1/common/app"
	"fs1/common/websvc"
	"fs1/common/wredis"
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

// Phase A0: wredis Register stop function, captured at boot, invoked on shutdown.
var gWredisStop func()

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

	// Phase A0/Codex#1: pushd 는 두 service type 으로 등록:
	//   "pushd"        — ChatSvcConfig.BindAddr (clients → /chat/fetch 등)
	//   "pushd-notify" — NotiSvcConfig.BindAddr (lobbyd → /register, /unregister 등)
	// gatewayd 는 "pushd" 를 보고 client URL 반환, notifier 는 "pushd-notify" 를
	// 보고 internal RPC. 둘 다 같은 nodeId 라 P2C / pickPushdForUser 일관성 유지.
	// 두 등록이 다 성공한 뒤에야 gWredisStop 캡쳐 — 한쪽이 실패하면 양쪽 모두
	// best-effort 청소.
	if gconf.WredisConfig.Addr != "" {
		if err := wredis.Init(&gconf.WredisConfig); err != nil {
			zapper.Error("wredis.Init failed — running without registry", "Error", err)
		} else {
			ccuFn := func() int32 { return int32(hub.UserCnt()) }

			// Codex #2: ":9022" / ":9021" 같은 host-less bind addr → advertise 로 변환.
			chatAdvertise := wredis.BindToAdvertise(gconf.ChatSvcConfig.BindAddr)
			notifyAdvertise := wredis.BindToAdvertise(gconf.NotiSvcConfig.BindAddr)

			regChat, chatErr := wredis.Register(
				wredis.ServiceTypePushd,
				gconf.SqflakeNodeId,
				chatAdvertise,
				"", // ver: empty for now; Phase A full will inject build SHA
				ccuFn,
			)
			if chatErr != nil {
				zapper.Error("wredis.Register pushd (chat) failed", "Error", chatErr)
			} else {
				zapper.Info("wredis registered",
					"Service", wredis.ServiceTypePushd, "NodeId", gconf.SqflakeNodeId,
					"BindAddr", gconf.ChatSvcConfig.BindAddr, "AdvertiseAddr", chatAdvertise)
			}

			regNotify, notifyErr := wredis.Register(
				wredis.ServiceTypePushdNotify,
				gconf.SqflakeNodeId,
				notifyAdvertise,
				"",
				ccuFn,
			)
			if notifyErr != nil {
				zapper.Error("wredis.Register pushd-notify failed", "Error", notifyErr)
			} else {
				zapper.Info("wredis registered",
					"Service", wredis.ServiceTypePushdNotify, "NodeId", gconf.SqflakeNodeId,
					"BindAddr", gconf.NotiSvcConfig.BindAddr, "AdvertiseAddr", notifyAdvertise)
			}

			// pushd 는 HeartbeatFailThreshold=0 (default) — FailSignal 사용 안 함.
			// Redis 장애 시에도 self-shutdown 안 하고 운영자가 인지하도록 stderr log 만.
			gWredisStop = func() {
				if regChat != nil {
					regChat.Stop()
				}
				if regNotify != nil {
					regNotify.Stop()
				}
			}
		}
	}

	serve()

	if gWredisStop != nil {
		gWredisStop()
	}
	_ = wredis.Close()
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
