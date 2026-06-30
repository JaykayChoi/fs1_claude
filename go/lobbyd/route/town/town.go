package town

import "github.com/gin-gonic/gin"

// Route registers the town (상업 발전/투자) endpoints under the caller's secure group.
//
//   - POST /town/invest — single-TX gold→commerce-exp investment (handleInvest)
//
// Registered from route/session.go inside the /secure group (session lock held per
// request), following the xxx.Route(secure) convention. The town domain owns commerce
// development + the per-user invest accumulator (genv.TownWorldStore); the trade 시세 domain reads
// a port's commerce level from there cross-domain.
func Route(secure *gin.RouterGroup) {
	secure.POST("/town/invest", handleInvest)
}
