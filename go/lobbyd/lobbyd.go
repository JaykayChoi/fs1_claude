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
	"fs1/lobbyd/genv"
	// "fs1/lobbyd/gm"        // FS1: 주석 처리된 패키지
	"fs1/lobbyd/plog"
	// "fs1/lobbyd/prom"      // FS1: 주석 처리된 패키지
	"fs1/lobbyd/route"
	"fs1/lobbyd/session"
	"fs1/lobbyd/social"
	"fs1/lobbyd/subsys"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world"
	"fs1/lobbyd/world/wtrack"
	// Legacy "fs1/lobbyd/wredis" (game-state Redis, dormant) NOT imported.
	// Phase A0 uses fs1/common/wredis for service-registry infrastructure.

	"github.com/google/uuid"

	"net/http"
	_ "net/http/pprof"
	"os"
)

// Phase A-full: kick subscriber goroutine cancel + completion 채널. Cancel 후
// Done 을 await 해서 wredis.Close 와 ps.Close 의 race (subscriber 의 deferred
// ps.Close 가 wredis gClient 와 동시에 닫히면 use-after-close) 방지.
var gKickSubscriberCancel context.CancelFunc
var gKickSubscriberDone chan struct{}

// Phase A0: wredis Register stop function, captured at boot, invoked on shutdown.
var gWredisStop func()

// C3: heartbeat-fail watcher goroutine 종료 signal — graceful shutdown 시 close
// 해서 goroutine 회수. threshold=0 (FailSignal 영구 open) 환경에서 in-process
// 재시작 시 goroutine leak 방지.
var gWredisFailWatchStop chan struct{}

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

	genv.LoadOceanData()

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
			Addr:                   gconf.WredisConfig.Addr,
			Password:               gconf.WredisConfig.Password,
			DB:                     gconf.WredisConfig.Db,
			HeartbeatFailThreshold: gconf.WredisConfig.HeartbeatFailThreshold,
		}
		if err := wredis.Init(wredisCfg); err != nil {
			zapper.Error("wredis.Init failed — running without registry", "Error", err)
		} else {
			// Phase A-full: kick subscriber 를 Register 이전에 띄움 (boot-ordering).
			// 등록 즉시 다른 lobbyd 가 dup-kick 보내는 race 를 최소화.
			ctx, cancel := context.WithCancel(context.Background())
			gKickSubscriberCancel = cancel
			gKickSubscriberDone = make(chan struct{})
			go func() {
				defer close(gKickSubscriberDone)
				session.RunKickSubscriber(ctx)
			}()

			ccuFn := func() int32 { return int32(session.Ccu()) }
			// Codex #2: bind ":9001" 같은 host-less addr 를 registry 에 그대로 넣으면
			// 외부 클라가 도달 못 함. BindToAdvertise 가 ":port" 면 hostname prepend.
			advertiseAddr := wredis.BindToAdvertise(gconf.UserBindAddr)
			reg, regErr := wredis.Register(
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
				gWredisStop = reg.Stop
				zapper.Info("wredis registered",
					"Service", wredis.ServiceTypeLobbyd, "NodeId", gconf.SqflakeNodeId,
					"BindAddr", gconf.UserBindAddr, "AdvertiseAddr", advertiseAddr)

				// C3: heartbeat 연속 실패 (gconf.WredisConfig.HeartbeatFailThreshold)
				// 시 self-signal SIGINT 보내 graceful shutdown 트리거. websvc 의 기존
				// signal handler 가 받아 routine shutdown 흐름을 그대로 탐 — 별도
				// shutdown path 없이 단일 경로 유지. threshold=0 면 FailSignal close
				// 안 됨 → 이 goroutine 은 gWredisFailWatchStop 으로 graceful exit.
				gWredisFailWatchStop = make(chan struct{})
				go func(failSignal <-chan struct{}, stopCh <-chan struct{}) {
					select {
					case <-failSignal:
						zapper.Error("wredis heartbeat fail threshold reached — initiating graceful self-shutdown",
							"NodeId", gconf.SqflakeNodeId,
							"Threshold", gconf.WredisConfig.HeartbeatFailThreshold)
						if p, err := os.FindProcess(os.Getpid()); err == nil {
							_ = p.Signal(os.Interrupt)
						}
					case <-stopCh:
						// graceful shutdown 경로 — goroutine 회수.
					}
				}(reg.FailSignal, gWredisFailWatchStop)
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

	// play track 키 집합 빌드 — 누락 시 모든 play track 적립이 조용히 no-op
	wtrack.Init()
}

func cleanupAfterServe() {
	gconf.StopCvarWatcher()
	session.Shutdown()
	world.Shutdown()
	aid.Shutdown()
	social.Shutdown()
	// 순서: heartbeat goroutine 먼저 종료 (gWredisStop) → fail-watch goroutine 회수
	// (gWredisFailWatchStop close). 반대 순서면 heartbeat 가 마지막 한 번 write
	// 실패 시 closeFailSignal 가 fire 하고 그 사이 fail-watch 가 이미 stop 받고
	// 종료 — error log "heartbeat fail threshold reached" 가 spurious 하게 찍힘.
	if gWredisStop != nil {
		gWredisStop() // unregister + stop heartbeat goroutine
	}
	if gWredisFailWatchStop != nil {
		close(gWredisFailWatchStop) // C3 self-shutdown goroutine release
	}
	// Phase A-full: kick subscriber 종료 — wredis.Close 전에 cancel + completion
	// 대기. Cancel 만 호출하고 wredis.Close 로 바로 진행하면 subscriber goroutine
	// 안의 `defer ps.Close()` 가 이미 닫힌 gClient 의 connection 을 만져 race /
	// use-after-close. Done 채널이 close 될 때까지 await.
	if gKickSubscriberCancel != nil {
		gKickSubscriberCancel()
	}
	if gKickSubscriberDone != nil {
		<-gKickSubscriberDone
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
