package chat

import (
	"fs1/pushd/hub"
	"fmt"
	"net/http"

	"github.com/gin-gonic/gin"
)

// RouteChat registers chat-specific endpoints under /chat/* group.
// Auth middleware is applied at the group level.
func RouteChat(engine *gin.Engine) {
	chatGroup := engine.Group("/chat", authRequired)
	{
		chatGroup.POST("/msg", handleMsg)
		chatGroup.POST("/channels", handleChannels)
		chatGroup.POST("/join", handleJoin)
		chatGroup.POST("/leave", handleLeave)
	}
}

// authRequired validates the pushd session. Duplicated from route.AuthRequired
// to avoid circular import (route → chat → route). Same implementation —
// both delegate to hub.Default(c).
func authRequired(c *gin.Context) {
	session := hub.Default(c)

	if session == nil {
		c.Error(fmt.Errorf("invalid session"))
		c.AbortWithStatus(http.StatusUnauthorized)
		return
	}

	c.Next()
}
