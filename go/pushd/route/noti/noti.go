package noti

import (
	"fmt"
	"fs1/pushd/hub"
	"net/http"
	"time"

	"github.com/gin-gonic/gin"
)

var gStartTime time.Time

func RouteNoti(engine *gin.Engine) {
	gStartTime = time.Now()

	// health check
	engine.GET("/health", handleHealth)

	// notification service
	engine.POST("/register", handleRegister)
	engine.POST("/unregister", handleUnregister)
	engine.POST("/checkForbiddenName", handleCheckForbiddenName)
	engine.POST("/joinGuildChannel", handleJoinGuildChannel)
	engine.POST("/leaveGuildChannel", handleLeaveGuildChannel)
	engine.POST("/createChannel", handleCreateChannel)
	engine.POST("/deleteChannel", handleDeleteChannel)
	engine.POST("/systemMsg", handleSystemMsg)
	engine.POST("/personalMsg", handlePersonalMsg)
	engine.POST("/gameEvent", handleGameEvent)
	engine.POST("/changeProfile", handleChangeProfile)
}

func handleHealth(c *gin.Context) {
	c.JSON(http.StatusOK, gin.H{
		"UpTime":             fmt.Sprintf("%v", time.Since(gStartTime)),
		"ConcurrentUsers":    hub.UserCnt(),
		"ConcurrentChannels": hub.ChannelCnt(),
		"Service Name":       "Noti",
	})
}
