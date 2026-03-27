package route

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fmt"
	"fs1/common/websvc"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/session"
	"net/http"
	"time"

	"github.com/gin-gonic/gin"
)

var gStartTime time.Time

func RouteHealth(w *websvc.FWebSvc) {
	gStartTime = time.Now()

	w.Engine().GET("/health", handleHealth)
}

func handleHealth(c *gin.Context) {
	if gconf.PanicTestHealth {
		panic("test panic of handleHealth")
	}

	cacheStat := session.CacheStat()

	c.JSON(http.StatusOK, gin.H{
		"UpTime":             fmt.Sprintf("%v", time.Since(gStartTime)),
		"ConcurrentUsers":    session.Ccu(),
		"StoreCacheSize":     cacheStat.Size,
		"StoreCacheReqCount": cacheStat.ReqCount,
		"StoreCacheHitCount": cacheStat.HitCount,
		"StoreCacheHitRatio": fmt.Sprintf("%.2f%%", cacheStat.HitRatio),
	})
}
*/
