// realmd binary — Phase H walking-skeleton.
//
// 역할:
//   1. lobbyd/pushd 노드 evict 시 stale ownership (users.last_lobbyd_id /
//      last_pushd_id) 일괄 정리 — cleanup.go 로직 + 주기 daemon.
//   2. 운영 admin HTTP — /healthz, /admin/allKick (stub).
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
	"os"
	"runtime/pprof"
	"time"

	"github.com/gin-gonic/gin"
)

// Phase H boot wiring 의 stop signal — Shutdown 에서 close + 종료 대기.
// gCleanupDone 는 cleanup goroutine 이 진입할 때 close 되지 않고 goroutine 함수
// 가 종료할 때 close. cleanupAfterServe 가 이걸 await 하여 in-flight cycle 이
// wredis.Close / wdb.Cleanup 와 race 하지 않도록 보장.
var (
	gCleanupStop chan struct{}
	gCleanupDone chan struct{}
)

// gCleanupShutdownTimeout — cleanup goroutine 의 in-flight cycle 이 hang 했을 때
// shutdown 이 무한 대기하지 않도록 가드. wdb 함수가 ctx 미지원이라 per-cycle
// cancel 불가 — bounded await 로 차선책. timeout 초과 시 (DB 락 / 네트워크 stall
// 등) 강제 진행하고 in-flight cycle 은 자체 종료까지 대기.
const gCleanupShutdownTimeout = 5 * time.Second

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

	// Cleanup daemon. 실 wdb/wredis 함수에 binding.
	deps := &FCleanerDeps{
		DistinctLastLobbydIds: wdb.GetDistinctNonZeroLastLobbydIds,
		DistinctLastPushdIds:  wdb.GetDistinctNonZeroLastPushdIds,
		// IsLive 3-tuple fail-safe (plan iter 4.1): cleanup 에서 Redis 장애로
		// ok=false 면 alive=true 취급 — Redis 일시 장애로 멀쩡한 노드의
		// ownership 을 wipe 하는 catastrophic 회귀 회피. ok=true 일 때만
		// alive=false 를 신뢰해 evict.
		IsLobbydLive: func(id int) bool {
			alive, _, ok := wredis.IsLive(wredis.ServiceTypeLobbyd, id)
			return alive || !ok
		},
		// IsPushdLive — pushd 가 같은 process 에서 "pushd" (chat) + "pushd-notify"
		// 두 service type 으로 register. half-dead (한쪽만 alive) 시 evict 하지
		// 않도록 OR 의미: 양쪽 중 하나라도 alive 면 live 취급. 양쪽 다 dead 면 evict.
		// fail-safe (`alive || !ok`) 는 각각 적용 — Redis 장애 시 보수적으로 live.
		IsPushdLive: func(id int) bool {
			chatAlive, _, chatOk := wredis.IsLive(wredis.ServiceTypePushd, id)
			notifyAlive, _, notifyOk := wredis.IsLive(wredis.ServiceTypePushdNotify, id)
			return chatAlive || !chatOk || notifyAlive || !notifyOk
		},
		ClearLobbydForNode: wdb.ClearLastLobbydIdForNode,
		ClearPushdForNode:  wdb.ClearLastPushdIdForNode,
	}
	gCleanupStop = make(chan struct{})
	gCleanupDone = make(chan struct{})
	go func() {
		defer close(gCleanupDone)
		RunCleanupLoop(
			deps,
			time.Duration(gconf.CleanupPeriodSec)*time.Second,
			gCleanupStop,
			func(r FCleanupResult) {
				if r.LobbydEvicted+r.PushdEvicted > 0 || len(r.Errors) > 0 {
					zapper.Info("realmd cleanup cycle",
						"LobbydCandidates", r.LobbydCandidates,
						"LobbydEvicted", r.LobbydEvicted,
						"LobbydRowsCleared", r.LobbydRowsCleared,
						"PushdCandidates", r.PushdCandidates,
						"PushdEvicted", r.PushdEvicted,
						"PushdRowsCleared", r.PushdRowsCleared,
						"ErrorCount", len(r.Errors))
				}
				for _, err := range r.Errors {
					zapper.Warn("realmd cleanup error", "Error", err)
				}
			},
		)
	}()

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
// 핵심 순서 (HIGH shutdown race fix):
//   1. cleanup goroutine 에 stop 신호 + bounded await (in-flight cycle 종료까지)
//   2. wredis.Close (gClient=nil — IsLive 가 false 반환 시작)
//   3. wdb.Cleanup (sql.DB close)
//
// (1) 의 await 가 핵심: 이거 없이 wredis.Close 가 먼저 돌면 in-flight cycle 의
// IsLive 가 false 받아서 live 노드도 dead 판정 → ClearLastXxxForNode 가 우리
// 노드의 ownership 을 wipe → 다른 lobbyd 의 사용자들이 ownership 잃음 (silent
// multi-user corruption).
//
// gCleanupShutdownTimeout 으로 bounded — wdb 함수가 ctx 미지원이라 cycle hang
// 시 영구 대기 위험. 초과 시 warning 후 강제 진행 (남은 in-flight 는 process
// exit 으로 정리).
func cleanupAfterServe() {
	if gCleanupStop != nil {
		close(gCleanupStop)
		gCleanupStop = nil
		select {
		case <-gCleanupDone:
		case <-time.After(gCleanupShutdownTimeout):
			zapper.Warn("cleanup goroutine 종료 timeout — 강제 shutdown 진행",
				"Timeout", gCleanupShutdownTimeout)
		}
	}
	_ = wredis.Close()
	wdb.Cleanup()
	app.Cleanup()
}
