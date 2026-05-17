// realmd 의 admin HTTP route — Phase H walking-skeleton.
//
// 현재는 /healthz (process liveness) + /readyz (deep health) + /admin/allKick
// stub. 운영 강화 (실 allKick 구현, /admin/reload, /admin/dump-state 등) 는
// launch-prep 또는 후속.
package admin

import (
	"context"
	"fs1/common/zapper"
	"net/http"
	"time"

	"github.com/gin-gonic/gin"
)

// FDeps — Route 가 deep health (/readyz) 에 사용하는 외부 의존성. caller 가
// wredis/wdb Ping 함수를 주입 — admin 패키지 자체는 wredis/wdb 미의존.
// 둘 다 ctx 받음 — 500ms timeout 이 양쪽 ping 에 모두 전파되어 어느 한쪽이라도
// stall 하면 readyz 가 hang 되지 않고 503.
type FDeps struct {
	WredisPing func(ctx context.Context) error
	WdbPing    func(ctx context.Context) error
}

func Route(engine *gin.Engine, deps *FDeps) {
	engine.GET("/healthz", handleHealthz)
	engine.GET("/readyz", makeHandleReadyz(deps))
	engine.POST("/admin/allKick", handleAllKick)
}

// handleHealthz — process liveness 만 검증 (`{"ok": true}` 하드코딩).
//
// k8s **liveness probe** 전용. wredis/wdb 의존성 점검은 /readyz 가 담당.
func handleHealthz(c *gin.Context) {
	c.JSON(http.StatusOK, gin.H{"ok": true, "service": "realmd"})
}

// makeHandleReadyz — k8s **readiness probe** 용 deep health.
//
// wredis (Redis 연결) + wdb (DB 연결) 둘 다 Ping 성공해야 200. 어느 한쪽이라도
// 실패면 503 — k8s 가 트래픽 안 보내고 backoff. timeout (500ms) 은 Redis/DB
// 한쪽이 stall 했을 때 readiness probe 자체가 hang 되지 않도록 bounded.
//
// realmd 는 client-facing 트래픽 안 받지만 admin 도구 (운영 dashboard) 가
// readyz 로 운영 상태 확인. deps 가 nil 이면 항상 200 (test / 미설정 환경).
func makeHandleReadyz(deps *FDeps) gin.HandlerFunc {
	return func(c *gin.Context) {
		if deps == nil {
			c.JSON(http.StatusOK, gin.H{"ok": true, "service": "realmd", "checks": "skipped"})
			return
		}
		result := gin.H{"ok": true, "service": "realmd"}
		ctx, cancel := context.WithTimeout(c.Request.Context(), 500*time.Millisecond)
		defer cancel()
		if deps.WredisPing != nil {
			if err := deps.WredisPing(ctx); err != nil {
				result["ok"] = false
				result["wredis"] = err.Error()
			} else {
				result["wredis"] = "ok"
			}
		}
		if deps.WdbPing != nil {
			if err := deps.WdbPing(ctx); err != nil {
				result["ok"] = false
				result["wdb"] = err.Error()
			} else {
				result["wdb"] = "ok"
			}
		}
		code := http.StatusOK
		if result["ok"] == false {
			code = http.StatusServiceUnavailable
		}
		c.JSON(code, result)
	}
}

// handleAllKick — Phase H stub. 향후 wredis.Publish 로 모든 lobbyd 의 kick
// subscriber 에 broadcast 해서 전체 사용자 강제 logout (유지보수 모드 진입 시).
// 현재는 501 — caller 가 호출하더라도 silently 성공한 척하지 않게.
func handleAllKick(c *gin.Context) {
	zapper.Warn("/admin/allKick called — Phase H stub, not implemented yet")
	c.JSON(http.StatusNotImplemented, gin.H{
		"error":  "not implemented",
		"detail": "Phase H walking-skeleton stub. Will broadcast to lobbyd:kick.",
	})
}
