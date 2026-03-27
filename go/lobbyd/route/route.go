package route

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fs1/common/config"
	"fs1/common/websvc"
	"fs1/common/zapper"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/session"
	"net/http"
	"time"

	"github.com/SecondQuestCorp/gzip"
	"github.com/gin-gonic/gin"
)

func Init(w *websvc.FWebSvc) {
	if len(gconf.TrustedProxies) > 0 {
		w.Engine().SetTrustedProxies(gconf.TrustedProxies)
		zapper.Info("TrustedProxies enabled", "Addresses", gconf.TrustedProxies)
	} else {
		w.Engine().SetTrustedProxies(nil)
		zapper.Debug("TrustedProxies disabled")
	}

	// register global handlers(middlewares)
	initLogger(w)

	if gconf.CompressionEnabled {
		paths := gzip.WithExcludedPaths(gconf.CompressionExcludedPaths)
		threshold := gzip.WithCompressionSizeThreshold(gconf.CompressionSizeThreshold)
		w.Engine().Use(gzip.Gzip(gzip.DefaultCompression, paths, threshold))
		zapper.Debug("Gzip compression enabled", "ExcludePaths", gconf.CompressionExcludedPaths,
			"Threshold", gconf.CompressionSizeThreshold)
	} else {
		zapper.Debug("Gzip compression disabled")
	}

	w.Engine().Use(session.Handler)

	// for easy testing
	if config.IsDevelopment() {
		// to test graceful shutdown
		w.Engine().GET("/", func(c *gin.Context) {
			time.Sleep(gconf.ShutdownTimeout)
			c.String(http.StatusOK, "lobbyd welcomes you")
		})
	}

	RouteSession(w)
	RouteHealth(w)
}
*/
