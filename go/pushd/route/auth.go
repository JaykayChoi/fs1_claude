package route

import (
	"fmt"
	"fs1/pushd/hub"
	"net/http"
	"time"

	"github.com/gin-gonic/gin"
)

var gStartTime time.Time

// AuthRequired validates the pushd session from the X-Secret-Session header.
// Shared by all authenticated pushd endpoints (/fetch, /status, /chat/*).
func AuthRequired(c *gin.Context) {
	session := hub.Default(c)

	if session == nil {
		c.Error(fmt.Errorf("invalid session"))
		c.AbortWithStatus(http.StatusUnauthorized)
		return
	}

	c.Next()
}

func handleHealth(c *gin.Context) {
	c.JSON(http.StatusOK, gin.H{
		"UpTime":             fmt.Sprintf("%v", time.Since(gStartTime)),
		"ConcurrentUsers":    hub.UserCnt(),
		"ConcurrentChannels": hub.ChannelCnt(),
		"Service Name":       "Pushd",
	})
}
