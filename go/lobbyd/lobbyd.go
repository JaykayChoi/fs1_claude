package main

import (
	"fs1/cms"
	"fs1/common/app"
	"fs1/common/websvc"
	"fs1/common/zapper"
	// "fs1/lobbyd/aid"       // FS1: 주석 처리된 패키지
	"fs1/lobbyd/gconf"
	// "fs1/lobbyd/gm"        // FS1: 주석 처리된 패키지
	"fs1/lobbyd/plog"
	// "fs1/lobbyd/prom"      // FS1: 주석 처리된 패키지
	// "fs1/lobbyd/route"     // FS1: 주석 처리된 패키지
	// "fs1/lobbyd/session"   // FS1: 주석 처리된 패키지
	// "fs1/lobbyd/social"    // FS1: 주석 처리된 패키지
	"fs1/lobbyd/subsys"
	// "fs1/lobbyd/wdb"       // FS1: 주석 처리된 패키지
	// "fs1/lobbyd/world"     // FS1: 주석 처리된 패키지
	// "fs1/lobbyd/world/wtrack" // FS1: 주석 처리된 패키지
	// "fs1/lobbyd/wredis"    // FS1: 주석 처리된 패키지

	"github.com/google/uuid"

	"net/http"
	_ "net/http/pprof"
)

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

	// FS1: 주석 처리된 패키지 초기화 — 차후 복원 예정
	// if err := wdb.Init(); err != nil {
	// 	zapper.Fatal("Cannot initialize world database", "Error", err)
	// }

	// if err := wredis.Init(); err != nil {
	// 	zapper.Fatal("Cannot initialize world redis", "Error", err)
	// }

	// if err := aid.Init(); err != nil {
	// 	zapper.Fatal("Cannot initialize account id", "Error", err)
	// }

	if err := plog.Init(); err != nil {
		zapper.Fatal("Cannot initialize panic log", "Error", err)
	}

	// if err := world.Init(); err != nil {
	// 	zapper.Fatal("Cannot initialize world", "Error", err)
	// }

	// if err := social.Init(); err != nil {
	// 	zapper.Fatal("Cannot initialize social", "Error", err)
	// }

	// wtrack.Init()
}

func cleanupAfterServe() {
	gconf.StopCvarWatcher()
	// FS1: 주석 처리된 패키지 정리 — 차후 복원 예정
	// session.Shutdown()
	// world.Shutdown()
	// aid.Shutdown()
	// social.Shutdown()
	// wdb.Cleanup()
	app.Cleanup()
}

func serve() {
	w := websvc.Init(&websvc.FDesc{
		Name:              gconf.PlayerSvcName,
		BindAddr:          gconf.PlayerBindAddr,
		ShutdownTimeout:   gconf.ShutdownTimeout,
		IdleTimeout:       gconf.IdleTimeout,
		ReadHeaderTimeout: gconf.ReadHeaderTimeout,
		ReadTimeout:       gconf.ReadHeaderTimeout * 2,
		MaxHeaderBytes:    gconf.MaxHeaderBytes,
		PreAcceptQueue:    gconf.PreAcceptQueue,
		RecoveryHandler:   plog.Recovery(),
	})

	// FS1: route 패키지 주석 처리됨 — 차후 복원 예정
	// route.Init(w)
	_ = w
	// w.RunUntilSiganl()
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
