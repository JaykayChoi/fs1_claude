package route

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"bytes"
	"encoding/json"
	"io"
	"sync/atomic"
	"time"

	"github.com/gin-gonic/gin"

	"fs1/common/config"
	"fs1/common/websvc"
	"fs1/common/zapper"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/prom"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
)

var gLogger *zapper.FLogger
var gAntiSpamLog rtutil.FAntiSpamLog
var gReqBeforeLoginSeq atomic.Uint64

func initLogger(w *websvc.FWebSvc) {
	gAntiSpamLog = rtutil.NewGlobalAntiSpamLog()

	if config.IsProduction() {
		gLogger = zapper.FileLogger()
	} else {
		gLogger = zapper.GlobalLogger()
	}
	w.Engine().Use(ginLogger)
}

func ginLogger(c *gin.Context) {
	start := time.Now()
	path := c.Request.URL.Path

	bodySizeThreshold := gconf.Var().RequestBodyThresholdToLog
	// Read request body for logging
	var requestBody string
	if bodySizeThreshold > 0 && c.Request.Body != nil {
		payload, err := io.ReadAll(c.Request.Body)
		if err == nil {
			requestBody = string(payload)
			// Restore the request body for further processing
			c.Request.Body = io.NopCloser(bytes.NewBuffer(payload))
		}
	}

	apiLog := rtutil.StartApiLog(c)
	defer rtutil.EndApiLog(apiLog)

	c.Next()

	end := time.Now()
	latency := end.Sub(start)
	end = end.UTC()

	contentLength := c.Writer.Size()

	s := session.Default(c)
	if shouldSampleMetrics(s) {
		prom.ObservePlayerRequest(path, c.Writer.Status(), latency, contentLength)
	}

	if len(c.Errors) > 0 {
		// Append error field if this is an erroneous request.
		fields := []zapper.Field{
			zapper.Strings("Error", c.Errors.Errors()),
			zapper.String("Path", path),
			zapper.Int("Status", c.Writer.Status()),
			zapper.String("Method", c.Request.Method),
			zapper.String("Ip", c.ClientIP()),
			zapper.String("UserAgent", c.Request.UserAgent()),
			zapper.Duration("Latency", latency),
			zapper.Int("ContentLength", contentLength),
			zapper.String("SessionId", s.Id()),
			zapper.Int("AccountId", s.NumSafeAccountId()),
			zapper.Int("UserId", s.NumSafeUserId()),
			zapper.String("Nickname", s.SafeNickname()),
			zapper.Int("ServerId", s.NumSafeServerId()),
		}

		if bodyJson := getReqBodyJsonForFailed(requestBody, bodySizeThreshold); bodyJson != nil {
			fields = append(fields, zapper.Any("ReqBody", bodyJson))
		}

		fields = append(fields, apiLog.Fields()...)
		gLogger.Info("Failed", fields...)
	} else {
		shouldLog, isAntiSpam, logCounter := s.AntiSpamLog().Filter(path)
		if !shouldLog {
			return
		}

		if !isAntiSpam {
			shouldLog, isAntiSpam, logCounter = gAntiSpamLog.Filter(path)
			if !shouldLog {
				return
			}
		}

		fields := []zapper.Field{
			zapper.String("Path", path),
			zapper.Int("Status", c.Writer.Status()),
			zapper.String("Method", c.Request.Method),
			zapper.String("Ip", c.ClientIP()),
			zapper.String("UserAgent", c.Request.UserAgent()),
			zapper.Duration("Latency", latency),
			zapper.Int("ContentLength", contentLength),
			zapper.String("SessionId", s.Id()),
			zapper.Int("AccountId", s.NumSafeAccountId()),
			zapper.Int("UserId", s.NumSafeUserId()),
			zapper.String("Nickname", s.SafeNickname()),
			zapper.Int("ServerId", s.NumSafeServerId()),
			zapper.String("Region", s.Region()),
		}

		if isAntiSpam {
			fields = append(fields, zapper.Int("LogCounter", logCounter))
		}

		if bodyJson := getReqBodyJsonForHandled(requestBody, bodySizeThreshold); bodyJson != nil {
			fields = append(fields, zapper.Any("ReqBody", bodyJson))
		}

		fields = append(fields, apiLog.Fields()...)
		gLogger.Info("Handled", fields...)
	}
}

func shouldSampleMetrics(s *session.FSession) bool {
	id := s.NumId()

	if id == 0 {
		seq := gReqBeforeLoginSeq.Add(1)
		return seq%uint64(gconf.MetricsSamplingRate) == 1
	}

	return id%uint64(gconf.MetricsSamplingRate) == 1
}

func getReqBodyJsonForFailed(body string, sizeThreshold int) *json.RawMessage {
	// logging disabled
	if sizeThreshold <= 0 {
		return nil
	}

	if len(body) > sizeThreshold {
		return nil
	}

	if len(body) == 0 {
		return nil
	}

	bodyJson := json.RawMessage(body)

	if !json.Valid(bodyJson) {
		return nil
	}

	return &bodyJson
}

func getReqBodyJsonForHandled(body string, sizeThreshold int) *json.RawMessage {
	// logging disabled
	if sizeThreshold <= 0 {
		return nil
	}

	if len(body) > sizeThreshold {
		return nil
	}

	if len(body) == 0 {
		return nil
	}

	bodyJson := json.RawMessage(body)

	return &bodyJson
}
*/
