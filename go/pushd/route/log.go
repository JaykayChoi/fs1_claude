package route

import (
	"fs1/common/config"
	"fs1/common/zapper"
	"fs1/pushd/hub"
	"fs1/pushd/route/rtutil"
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

	hasError := len(c.Errors) > 0

	fields := make([]zapper.Field, 0)
	if hasError {
		fields = append(fields, zapper.Strings("error", c.Errors.Errors()))
	}
	fields = append(fields,
		zapper.String("path", path),
		zapper.String("query", query),
		zapper.Int("status", c.Writer.Status()),
		zapper.String("method", c.Request.Method),
		zapper.String("ip", c.ClientIP()),
		zapper.String("user-agent", c.Request.UserAgent()),
		zapper.Duration("latency", latency),
		zapper.Int("content-length", c.Writer.Size()),
	)

	if hasError {
		gLogger.Info("Failed", fields...)
	} else {
		shouldLog, isAntiSpam, logCounter := gAntiSpamLog.Filter(path)
		if !shouldLog {
			return
		}
		if s := hub.Default(c); s != nil {
			shouldLog, isAntiSpam, logCounter = s.AntiSpamLog().Filter(path)
			if !shouldLog {
				return
			}
		}
		if isAntiSpam {
			fields = append(fields, zapper.Int("log-counter", logCounter))
		}
		gLogger.Info("Handled", fields...)
	}
}
