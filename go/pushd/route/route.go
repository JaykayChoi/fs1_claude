package route

import (
	"fs1/common/websvc"
	"fs1/common/zapper"
	"fs1/pushd/gconf"
	"fs1/pushd/route/chat"
	"time"

	"github.com/gin-gonic/gin"
)

func Init(svcs []*websvc.FWebSvc) {
	initLogger()

	for _, w := range svcs {
		initRoute(w)
	}
}

// RoutePushd registers all pushd endpoints on the gin engine:
//   - /health          — health check (unauthenticated)
//   - /status          — pushd session init (authenticated)
//   - /fetch           — unified long-poll for all categories (authenticated)
//   - /chat/*          — chat-specific endpoints (msg/channels/join/leave)
func RoutePushd(engine *gin.Engine) {
	gStartTime = time.Now()

	engine.GET("/health", handleHealth)
	engine.POST("/status", AuthRequired, handleStatus)
	engine.POST("/fetch", AuthRequired, handleFetch)

	chat.RouteChat(engine)
}

func initRoute(w *websvc.FWebSvc) {
	if len(gconf.TrustedProxies) > 0 {
		w.Engine().SetTrustedProxies(gconf.TrustedProxies)
		zapper.Info("TrustedProxies enabled", "Addresses", gconf.TrustedProxies)
	} else {
		w.Engine().SetTrustedProxies(nil)
		zapper.Debug("TrustedProxies disabled")
	}

	w.Engine().Use(ginLogger)

	w.Configure()
}
