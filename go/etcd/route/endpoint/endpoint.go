package endpoint

import (
	"errors"
	"fmt"
	"fs1/lobbyd/gconf"
	"net/http"
	"time"

	"github.com/gin-gonic/gin"
)

var (
	gErrUnversioned = errors.New("unversioned")
	gStartTime      time.Time
)

func Route(engine *gin.Engine) {
	gStartTime = time.Now()

	// health check
	engine.GET("/health", handleHealth)

	// endpoint service
	endpointGroup := engine.Group("/endpoint")
	{
		endpointGroup.POST("/status", handleStatus)
	}
}

func handleHealth(c *gin.Context) {
	c.JSON(http.StatusOK, gin.H{
		"UpTime":       fmt.Sprintf("%v", time.Since(gStartTime)),
		"Service Name": gconf.PlayerSvcName,
	})
}
