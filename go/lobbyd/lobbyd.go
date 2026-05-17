package main

import (
	"context"
	"fs1/cms"
	"fs1/common/app"
	"fs1/common/websvc"
	"fs1/common/wredis"
	"fs1/common/zapper"
	"fs1/lobbyd/aid"
	"fs1/lobbyd/gconf"
	// "fs1/lobbyd/gm"        // FS1: 주석 처리된 패키지
	"fs1/lobbyd/plog"
	// "fs1/lobbyd/prom"      // FS1: 주석 처리된 패키지
	"fs1/lobbyd/route"
	"fs1/lobbyd/session"
	"fs1/lobbyd/social"
	"fs1/lobbyd/subsys"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world"
	// "fs1/lobbyd/world/wtrack" // FS1: 주석 처리된 패키지
	// Legacy "fs1/lobbyd/wredis" (game-state Redis, dormant) NOT imported.
	// Phase A0 uses fs1/common/wredis for service-registry infrastructure.

	"github.com/google/uuid"

	"net/http"
	_ "net/http/pprof"
)

// Phase A-full: kick subscriber goroutine cancel.
var gKickSubscriberCancel context.CancelFunc

// Phase A0: wredis Register stop function, captured at boot, invoked on shutdown.
var gWredisStop func()

func main() {
	gconf.InitBeforeApp()

	app.Init(&app.FContext{
		Name:      gconf.AppName,
		ShortName: gconf.AppShortName,
		RunEnv:    gconf.RunEnv,
	})

	initToServe()

	startProfile()
	// FS1: 주석 처리된 패키지 호출
	// gm.Start()
	// prom.Start()

	serve()
	cleanupAfterServe()
}

func initToServe() {
	uuid.EnableRandPool()

	if err := gconf.InitAfterApp(); err != nil {
		zapper.Fatal("Cannot initialize gconf", "Error", err)
	}

	zapper.Debug("Loading cms")

	if err := cms.Init("", gconf.Locale); err != nil {
		zapper.Fatal("Cannot initialize cms", "Error", err)
	}

	if err := gconf.InitAfterCms(); err != nil {
		zapper.Fatal("Cannot initialize gconf after cms loading", "Error", err)
	}

	if err := subsys.Init(); err != nil {
		zapper.Fatal("Cannot initialize subsystems", "Error", err)
	}

	if err := wdb.Init(); err != nil {
		zapper.Fatal("Cannot initialize world database", "Error", err)
	}

	// Phase A0 walking skeleton: connect to Redis registry. If Addr unset,
	// skip registration (e.g. single-instance dev runs). If Init succeeds,
	// register this lobbyd so gatewayd's /endpoint/status can return its URL.
	if gconf.WredisConfig.Addr != "" {
		wredisCfg := &wredis.FConfig{
			Addr:     gconf.WredisConfig.Addr,
			Password: gconf.WredisConfig.Password,
			DB:       gconf.WredisConfig.Db,
		}
		if err := wredis.Init(wredisCfg); err != nil {
			zapper.Error("wredis.Init failed — running without registry", "Error", err)
		} else {
			// Phase A-full: kick subscriber 를 Register 이전에 띄움 (boot-ordering).
			// 등록 즉시 다른 lobbyd 가 dup-kick 보내는 race 를 최소화.
			ctx, cancel := context.WithCancel(context.Background())
			gKickSubscriberCancel = cancel
			go session.RunKickSubscriber(ctx)

			ccuFn := func() int32 { return int32(session.Ccu()) }
			// Codex #2: bind ":9001" 같은 host-less addr 를 registry 에 그대로 넣으면
			// 외부 클라가 도달 못 함. BindToAdvertise 가 ":port" 면 hostname prepend.
			advertiseAddr := wredis.BindToAdvertise(gconf.UserBindAddr)
			stop, regErr := wredis.Register(
				wredis.ServiceTypeLobbyd,
				gconf.SqflakeNodeId,
				advertiseAddr,
				"", // ver: empty for now; Phase A full will inject build SHA
				ccuFn,
			)
			if regErr != nil {
				zapper.Error("wredis.Register failed — gatewayd P2C will skip this node",
					"NodeId", gconf.SqflakeNodeId, "Error", regErr)
			} else {
				gWredisStop = stop
				zapper.Info("wredis registered",
					"Service", wredis.ServiceTypeLobbyd, "NodeId", gconf.SqflakeNodeId,
					"BindAddr", gconf.UserBindAddr, "AdvertiseAddr", advertiseAddr)
			}
		}
	}

	if err := aid.Init(); err != nil {
		zapper.Fatal("Cannot initialize account id", "Error", err)
	}

	if err := plog.Init(); err != nil {
		zapper.Fatal("Cannot initialize panic log", "Error", err)
	}

	if err := world.Init(); err != nil {
		zapper.Fatal("Cannot initialize world", "Error", err)
	}

	if err := social.Init(); err != nil {
		zapper.Fatal("Cannot initialize social", "Error", err)
	}

	// wtrack.Init()
}

func cleanupAfterServe() {
	gconf.StopCvarWatcher()
	session.Shutdown()
	world.Shutdown()
	aid.Shutdown()
	social.Shutdown()
	if gWredisStop != nil {
		gWredisStop() // unregister + stop heartbeat goroutine
	}
	// Phase A-full: kick subscriber 종료 — wredis.Close 보다 먼저 cancel 해야
	// Subscribe 의 ReceiveMessage 가 ctx done 으로 깔끔히 빠진다.
	if gKickSubscriberCancel != nil {
		gKickSubscriberCancel()
	}
	_ = wredis.Close()
	wdb.Cleanup()
	app.Cleanup()
}

func serve() {
	w := websvc.Init(&websvc.FDesc{
		Name:              gconf.UserSvcName,
		BindAddr:          gconf.UserBindAddr,
		ShutdownTimeout:   gconf.ShutdownTimeout,
		IdleTimeout:       gconf.IdleTimeout,
		ReadHeaderTimeout: gconf.ReadHeaderTimeout,
		ReadTimeout:       gconf.ReadHeaderTimeout * 2,
		MaxHeaderBytes:    gconf.MaxHeaderBytes,
		PreAcceptQueue:    gconf.PreAcceptQueue,
		RecoveryHandler:   plog.Recovery(),
	})

	route.Init(w)
	w.RunUntilSiganl()
}

// https://go.dev/blog/pprof
// https://go.dev/blog/pgo
// curl -o test1.pgo "http://localhost:9031/debug/pprof/profile?seconds=30"
// go tool pprof lobbyd test1.pgo
// or,
// go tool pprof http://localhost:9031/debug/pprof/profile?seconds=30
func startProfile() {
	if gconf.IsProfileEnabled {
		zapper.Info("Profile is enabled", "Address", gconf.ProfileBindAddr)
		go func() {
			err := http.ListenAndServe(gconf.ProfileBindAddr, nil)
			if err != nil {
				zapper.Error("Profile server failed", "Error", err)
			}
		}()
	} else {
		zapper.Debug("Profile is disabled")
	}
}
