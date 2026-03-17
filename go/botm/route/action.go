package route

import (
	"fmt"
	"fs1/proto/botm2v"
	"fs1/proto/botv2m"
	"net/http"

	"github.com/gin-gonic/gin"
)

func handleStart(c *gin.Context) {
	packet := &botv2m.FStart{}
	if err := c.ShouldBindJSON(packet); err != nil {
		sendErr(c, fmt.Errorf("cannot bind json: %w", err))
		return
	}

	if err := gBotMan.StartBots(&packet.Flags); err != nil {
		sendErr(c, fmt.Errorf("cannot start: %w", err))
		return
	}

	out := &botm2v.FStart{}

	c.JSON(http.StatusOK, out)
}

func handleStop(c *gin.Context) {
	packet := &botv2m.FStop{}
	if err := c.ShouldBindJSON(packet); err != nil {
		sendErr(c, fmt.Errorf("cannot bind json: %w", err))
		return
	}

	gBotMan.StopBots()

	out := &botm2v.FStart{}

	c.JSON(http.StatusOK, out)
}
