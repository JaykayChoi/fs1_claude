package mail

import (
	"github.com/gin-gonic/gin"
)

// Route registers all mail API endpoints under the secure group.
// Requires authenticated session — all handlers call session.Default(c).
func Route(secure *gin.RouterGroup) {
	secure.POST("/mail/status", handleStatus)
	secure.POST("/mail/read", handleRead)
	secure.POST("/mail/receive", handleReceive)
	secure.POST("/mail/receiveAll", handleReceiveAll)
	secure.POST("/mail/delete", handleDelete)
}
