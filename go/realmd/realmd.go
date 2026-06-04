// realmd binary — Phase H walking-skeleton.
//
// 역할:
//  1. 스케줄 프레임워크 (server-list provider + cron scheduler) — 미래 PerServer /
//     PerCluster 잡(시세 등)의 인프라. 현재 등록된 잡은 없음.
//  2. 운영 admin HTTP — /healthz, /admin/allKick (stub).
//
// 비포함 (launch-prep):
//   - Sentinel HA
//   - Lua atomic eviction (wredis 의 ProcessTimeout)
//   - Prometheus 메트릭
//   - Redis keyspace expired event subscriber
//   - allKick 실 구현
package main

import (
	"fs1/common/app"
	"fs1/common/dbe"
	"fs1/common/websvc"
	"fs1/common/wredis"
	"fs1/common/zapper"
	"fs1/lobbyd/wdb"
	"fs1/realmd/gconf"
	"fs1/realmd/route/admin"
	"fs1/realmd/schedule"
	"os"
	"runtime/pprof"
	"time"

	"github.com/gin-gonic/gin"
)

// Boot wiring. The schedule framework (server-list provider + cron scheduler) is
// the infra for future PerServer/PerCluster jobs (trade price, investment, …).
// gScheduler.Stop() (called in cleanupAfterServe) drains in-flight jobs AND joins
// the provider's refresh goroutine before wredis.Close / wdb.Cleanup.
var (
	gScheduler          *schedule.FScheduler
	gServerListProvider *schedule.FServerListProvider
)

// gSchedulerShutdownTimeout — scheduler 의 in-flight job 이 hang 했을 때 shutdown 이
// 무한 대기하지 않도록 bound. timeout 초과 시 강제 진행하고 in-flight job 은 자체
// 종료까지 대기. (현재 등록된 job 은 없음 — 미래 PerServer job 대비 generic guard.)
const gSchedulerShutdownTimeout = 5 * time.Second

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

	// wdb — lobbyd 의 wdb 패키지를 realmd 자체 dbe config 로 init.
	if err := wdb.InitWithConfig(&dbe.FConfig{
		Name:         gconf.WdbConfig.Name,
		DataSource:   gconf.WdbConfig.DataSource,
		MaxOpenConns: gconf.WdbConfig.MaxOpenConns,
		MaxIdleConns: gconf.WdbConfig.MaxIdleConns,
		MaxLifeTime:  gconf.WdbConfig.MaxLifeTime,
		MaxIdleTime:  gconf.WdbConfig.MaxIdleTime,
	}); err != nil {
		zapper.Fatal("wdb.InitWithConfig failed", "Error", err)
	}

	// wredis — 노드 liveness 조회 + (향후) Publish.
	if err := wredis.Init(&gconf.WredisConfig); err != nil {
		zapper.Fatal("wredis.Init failed", "Error", err)
	}

	// Schedule framework boot. server-list provider 는 future PerServer/PerCluster
	// fan-out job (trade price, investment, …) 의 server 목록 소스. scheduler 는 그
	// 위에서 cron job 을 돌린다. 현재 등록된 job 은 없음 — 인프라만 준비한다
	// (job 추가는 gScheduler.RegisterGlobal / RegisterPerServer).
	gServerListProvider = schedule.NewServerListProvider(
		wdb.GetServers,
		time.Duration(gconf.ScheduleServerListRefreshSec)*time.Second,
	)
	if err := gServerListProvider.Start(); err != nil {
		zapper.Fatal("server list provider start failed", "Error", err)
		return
	}
	gScheduler = schedule.New(gServerListProvider)
	gScheduler.Start()

	serve()

	cleanupAfterServe()
}

func serve() {
	adminSvc := websvc.Init(&websvc.FDesc{
		Name:              gconf.AdminSvcConfig.Name,
		BindAddr:          gconf.AdminSvcConfig.BindAddr,
		ShutdownTimeout:   gconf.ShutdownTimeout,
		ReadHeaderTimeout: gconf.AdminSvcConfig.ReadHeaderTimeout,
		ReadTimeout:       gconf.AdminSvcConfig.ReadHeaderTimeout * 2,
		MaxHeaderBytes:    gconf.AdminSvcConfig.MaxHeaderBytes,
		PreAcceptQueue:    gconf.AdminSvcConfig.PreAcceptQueue,
		RouterCb: func(engine *gin.Engine) {
			// pushd/lobbyd 와 일관성: reverse proxy 뒤 운영 시 c.ClientIP() 와
			// X-Forwarded-For 처리 위함. 빈 slice 면 proxy 무신뢰 (정상 모드).
			_ = engine.SetTrustedProxies(gconf.TrustedProxies)
			admin.Route(engine, &admin.FDeps{
				WredisPing: wredis.Ping,
				WdbPing:    wdb.Ping,
			})
		},
	})

	// pushd/gatewayd 와 일관성: Configure() 를 명시 호출해야 MiddleWareCb /
	// RouterCb 가 실제 gin engine 에 등록된다 (`go/common/websvc/svc.go:75-82`
	// 의 Configure 가 RouterCb 를 invoke). 누락 시 /healthz, /readyz,
	// /admin/allKick 모두 404 — pre-existing standalone-boot 버그였음.
	//
	// 동일 패턴: `go/pushd/route/route.go:28`, `go/gatewayd/route/route.go:27`
	// 의 `w.Configure()` 호출.
	//
	// 호출 횟수: 정확히 1회 (gin 은 같은 path 중복 GET 등록 시 panic). 본 main
	// 은 single-call path 라 OK 지만 future refactor 시 주의.
	adminSvc.Configure()

	websvc.RunUntilSignal([]*websvc.FWebSvc{adminSvc}, nil)
}

// cleanupAfterServe — process 종료 시퀀스.
//
// 순서:
//  1. gScheduler.Stop() 을 bounded await (in-flight job drain + provider refresh
//     goroutine join 까지)
//  2. wredis.Close
//  3. wdb.Cleanup
//
// gScheduler.Stop() 을 wredis/wdb close 보다 *먼저* await 하는 이유: 스케줄 job 이
// wredis/wdb 를 쓰는데 close 가 먼저 돌면 in-flight job 이 끊긴 자원으로 오동작할 수
// 있다. 현재 등록된 job 은 없지만 이 종료 순서 invariant 는 유지한다. Stop() 은
// 비차단 ctx 를 반환하고 gSchedulerShutdownTimeout 으로 bound — hang 시 강제 진행.
func cleanupAfterServe() {
	if gScheduler != nil {
		select {
		case <-gScheduler.Stop().Done():
		case <-time.After(gSchedulerShutdownTimeout):
			zapper.Warn("scheduler 종료 timeout — 강제 shutdown 진행",
				"Timeout", gSchedulerShutdownTimeout)
		}
	}
	_ = wredis.Close()
	wdb.Cleanup()
	app.Cleanup()
}
