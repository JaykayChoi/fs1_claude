package gm

import (
	"errors"
	"fmt"
	"fs1/lobbyd/gconf"
	"net/http"
	"time"

	"github.com/gin-gonic/gin"
)

var (
	gStartTime      time.Time
	gErrUnversioned = errors.New("unversioned")
)

func Route(engine *gin.Engine) {
	gStartTime = time.Now()

	// health check
	engine.GET("/health", handleHealth)

	// endpoint service
	endpointGroup := engine.Group("/gm")
	{
		endpointGroup.POST("/version/status", handleVersionStatus)
		endpointGroup.POST("/maintenance/status", handleMaintenanceStatus)
	}
}

func handleHealth(c *gin.Context) {
	c.JSON(http.StatusOK, gin.H{
		"UpTime":       fmt.Sprintf("%v", time.Since(gStartTime)),
		"Service Name": gconf.GmSvcName,
	})
}
