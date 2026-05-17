package route

import (
	"fs1/common/config"
	"fs1/common/zapper"
	"fs1/gatewayd/route/rtutil"
	"time"

	"github.com/gin-gonic/gin"
)

var gLogger *zapper.FLogger
var gAntiSpamLog rtutil.FAntiSpamLog

func initLogger() {
	gAntiSpamLog = rtutil.NewGlobalAntiSpamLog()

	if config.IsProduction() {
		gLogger = zapper.FileLogger()
	} else {
		gLogger = zapper.GlobalLogger()
	}
}

func ginLogger(c *gin.Context) {
	start := time.Now()
	path := c.Request.URL.Path
	query := c.Request.URL.RawQuery
	c.Next()

	end := time.Now()
	latency := end.Sub(start)

	contentLength := c.Writer.Size()

	if len(c.Errors) > 0 {
		// Append error field if this is an erroneous request.
		gLogger.Info("Failed",
			zapper.Strings("Error", c.Errors.Errors()),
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
		shouldLog, isAntiSpam, logCounter := gAntiSpamLog.Filter(path)
		if !shouldLog {
			return
		}
		fields := []zapper.Field{
			zapper.String("path", path),
			zapper.String("query", query),
			zapper.Int("status", c.Writer.Status()),
			zapper.String("method", c.Request.Method),
			zapper.String("ip", c.ClientIP()),
			zapper.String("user-agent", c.Request.UserAgent()),
			zapper.Duration("latency", latency),
			zapper.Int("content-length", contentLength),
		}
		if isAntiSpam {
			fields = append(fields, zapper.Int("log-counter", logCounter))
		}
		gLogger.Info("Handled", fields...)
	}
}
