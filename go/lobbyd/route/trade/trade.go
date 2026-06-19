package trade

import "github.com/gin-gonic/gin"

// Route registers the trade endpoints under the caller's secure group.
//
//   - POST /trade/port_status — read-only 시세 list for one port (handlePortStatus)
//   - POST /trade/buy         — single-TX gold→cargo purchase (handleBuy)
//   - POST /trade/sell        — single-TX cargo→gold sale (handleSell, inverse of buy)
//
// Registered from route/session.go inside the /secure group (session lock held
// per request), next to track.Route, following the xxx.Route(secure) convention.
func Route(secure *gin.RouterGroup) {
	secure.POST("/trade/port_status", handlePortStatus)
	secure.POST("/trade/buy", handleBuy)
	secure.POST("/trade/sell", handleSell)
}
