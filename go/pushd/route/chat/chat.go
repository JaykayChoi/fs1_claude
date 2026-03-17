package chat

import (
	"errors"
	"fmt"
	"fs1/pushd/hub"
	"net/http"
	"time"

	"github.com/gin-gonic/gin"
)

var (
	gErrUnauthorized = errors.New("unauthorized")
	gStartTime       time.Time
)

func RouteChat(engine *gin.Engine) {
	gStartTime = time.Now()

	// health check
	engine.GET("/health", handleHealth)

	// chat service
	chatGroup := engine.Group("/chat", AuthRequired)
	{
		chatGroup.POST("/status", handleStatus)
		chatGroup.POST("/fetch", handleFetch)
		chatGroup.POST("/msg", handleMsg)
		chatGroup.POST("/channels", handleChannels)
		chatGroup.POST("/join", handleJoin)
		chatGroup.POST("/leave", handleLeave)
	}
}

func handleHealth(c *gin.Context) {
	c.JSON(http.StatusOK, gin.H{
		"UpTime":             fmt.Sprintf("%v", time.Since(gStartTime)),
		"ConcurrentUsers":    hub.UserCnt(),
		"ConcurrentChannels": hub.ChannelCnt(),
		"Service Name":       "Chat",
	})
}

func AuthRequired(c *gin.Context) {
	session := hub.Default(c)

	if session == nil {
		c.Error(fmt.Errorf("invalid session"))
		c.AbortWithStatus(http.StatusUnauthorized)
		return
	}

	c.Next()
}
