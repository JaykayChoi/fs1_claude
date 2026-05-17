// realmd 의 admin HTTP route — Phase H walking-skeleton.
//
// 현재는 healthz + /admin/allKick stub. 운영 강화 (실 allKick 구현, /admin/
// reload, /admin/dump-state 등) 는 launch-prep 또는 후속.
package admin

import (
	"fs1/common/zapper"
	"net/http"

	"github.com/gin-gonic/gin"
)

func Route(engine *gin.Engine) {
	engine.GET("/healthz", handleHealthz)
	engine.POST("/admin/allKick", handleAllKick)
}

// handleHealthz — process liveness 만 검증 (`{"ok": true}` 하드코딩).
//
// 적합한 용도: k8s **liveness probe** (process 가 살아있는지). 적합하지 않은
// 용도: k8s **readiness probe** — wredis/wdb 연결이 끊겨도 200 반환하므로
// false-positive ready 가능. 운영 deploy 시 deep `/readyz` 추가 필요
// (SESSION_TODO Tier 1 follow-up).
func handleHealthz(c *gin.Context) {
	c.JSON(http.StatusOK, gin.H{"ok": true, "service": "realmd"})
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
