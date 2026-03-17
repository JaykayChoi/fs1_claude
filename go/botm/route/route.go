package route

import (
	"fmt"
	"fs1/botm/gconf"
	"fs1/botm/man"
	"fs1/botm/ps"
	"fs1/botm/session"
	"fs1/common/config"
	"fs1/common/websvc"
	"fs1/common/zapper"
	"fs1/proto/botco"
	"fs1/proto/botm2v"
	"fs1/proto/botv2m"
	"net/http"
	"time"

	"github.com/SecondQuestCorp/gzip"
	"github.com/gin-gonic/gin"
)

var gLogger *zapper.FLogger
var gBotMan *man.FManager // shortcut

func Init(w *websvc.FWebSvc) {
	gBotMan = man.GMan
	if len(gconf.TrustedProxies) > 0 {
		w.Engine().SetTrustedProxies(gconf.TrustedProxies)
		zapper.Info("TrustedProxies enabled", "Addresses", gconf.TrustedProxies)
	} else {
		w.Engine().SetTrustedProxies(nil)
		zapper.Debug("TrustedProxies disabled")
	}

	// register global handlers(middlewares)
	if config.IsProduction() {
		gLogger = zapper.FileLogger()
	} else {
		gLogger = zapper.GlobalLogger()
	}
	w.Engine().Use(ginLogger)

	if gconf.CompressionEnabled {
		paths := gzip.WithExcludedPaths(gconf.CompressionExcludedPaths)
		threshold := gzip.WithCompressionSizeThreshold(gconf.CompressionSizeThreshold)
		w.Engine().Use(gzip.Gzip(gzip.DefaultCompression, paths, threshold))
		zapper.Debug("Gzip compression enabled", "ExcludePaths", gconf.CompressionExcludedPaths,
			"Threshold", gconf.CompressionSizeThreshold)
	} else {
		zapper.Debug("Gzip compression disabled")
	}

	// for easy testing
	if config.IsDevelopment() {
		// to test graceful shutdown
		w.Engine().GET("/", func(c *gin.Context) {
			time.Sleep(gconf.ShutdownTimeout)
			c.String(http.StatusOK, "botm welcomes you")
		})
	}

	session.Init()
	w.Engine().Use(session.Handler)
	api := w.Engine().Group("/api", session.AuthRequired)

	w.Engine().POST("/login", handleLogin)
	w.Engine().POST("/logout", handleLogout)

	// action.go
	api.POST("/start", handleStart)
	api.POST("/stop", handleStop)

	// info.go
	api.POST("/getStartFlags", handleGetStartFlags)
	api.POST("/listBots", handleListBots)
	api.POST("/listPackets", handleListPackets)
	api.POST("/getBot", handleGetBot)
}

func ginLogger(c *gin.Context) {
	start := time.Now()
	path := c.Request.URL.Path
	query := c.Request.URL.RawQuery
	c.Next()

	end := time.Now()
	latency := end.Sub(start)
	end = end.UTC()

	contentLength := c.Writer.Size()

	if len(c.Errors) > 0 {
		// Append error field if this is an erroneous request.
		gLogger.Info("Failed",
			zapper.Strings("error", c.Errors.Errors()),
			zapper.String("path", path),
			zapper.String("query", query),
			zapper.Int("status", c.Writer.Status()),
			zapper.String("method", c.Request.Method),
			zapper.String("ip", c.ClientIP()),
			zapper.String("user-agent", c.Request.UserAgent()),
			zapper.Duration("latency", latency),
			zapper.Int("content-length", contentLength),
		)
	} else {
		gLogger.Info("Handled",
			zapper.String("path", path),
			zapper.String("query", query),
			zapper.Int("status", c.Writer.Status()),
			zapper.String("method", c.Request.Method),
			zapper.String("ip", c.ClientIP()),
			zapper.String("user-agent", c.Request.UserAgent()),
			zapper.Duration("latency", latency),
			zapper.Int("content-length", contentLength),
		)
	}
}

func handleLogin(c *gin.Context) {
	packet := &botv2m.FLogin{}
	if err := c.ShouldBindJSON(packet); err != nil {
		sendErr(c, fmt.Errorf("cannot bind json: %w", err))
		return
	}
	if checkProtocolVersion(&packet.Client) == false {
		sendErr(c, fmt.Errorf("protocol version mismatch"))
		return
	}

	s := session.Default(c)
	s.Login(&packet.Client)

	out := &botm2v.FLogin{
		SessionId: fmt.Sprintf("%v", s.Id()),
		Running:   gBotMan.IsRunningBots(),
		Server:    *ps.GetServerInfo(),
	}

	c.JSON(http.StatusOK, out)
}

func handleLogout(c *gin.Context) {
	s := session.Default(c)

	out := &botm2v.FLogout{}

	if s.Id() != 0 {
		s.Logout()
		out.Status = "success"
	} else {
		out.Status = "already logout"
	}

	c.JSON(http.StatusOK, out)
}

func checkProtocolVersion(client *botco.FClient) bool {
	if botv2m.ProtocolVersion != client.V2MVersion {
		return false
	}
	if botm2v.ProtocolVersion != client.M2VVersion {
		return false
	}
	return true
}

func sendErr(c *gin.Context, err error) {
	out := &botm2v.FError{Msg: err.Error()}
	c.Error(err)
	c.JSON(http.StatusBadRequest, out)
}
