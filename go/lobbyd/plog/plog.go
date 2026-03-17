package plog

import (
	"fmt"
	"fs1/common/color"
	"fs1/common/config"
	"log"
	"regexp"
	"time"

	"github.com/getsentry/sentry-go"
	"github.com/gin-gonic/gin"
	rotatelogs "github.com/lestrrat-go/file-rotatelogs"
)

type FLogger struct{}

var gLogger *FLogger
var gFileLogger *log.Logger
var gFileRotator *rotatelogs.RotateLogs
var gIsConsoleEnabled bool
var gReColorCode *regexp.Regexp
var gIsSentryEnabled bool

func Init() error {
	gIsConsoleEnabled = config.GetBool("panic.console")

	cfg := config.Sub("panic.file")
	if cfg == nil {
		return fmt.Errorf("no panic.log config")
	}

	maxAge := time.Hour * 24 * time.Duration(cfg.GetInt("maxAgeDay"))
	rotTime := time.Hour * time.Duration(cfg.GetInt("rotationTimeHour"))

	rotator, err := rotatelogs.New(
		cfg.GetString("path"),
		rotatelogs.WithMaxAge(maxAge),
		rotatelogs.WithRotationTime(rotTime))
	if err != nil {
		return fmt.Errorf("panic log path: %w", err)
	}

	gLogger = &FLogger{}
	gFileRotator = rotator
	gFileLogger = log.New(rotator, "", log.Ltime)
	gReColorCode = regexp.MustCompile(`\x1b\[[0-9;]*[a-zA-Z]`)

	gIsSentryEnabled = config.GetBool("panic.sentry.enabled")
	if gIsSentryEnabled {
		errSentry := sentry.Init(sentry.ClientOptions{
			Dsn: config.GetString("panic.sentry.dsn"),
		})
		if errSentry != nil {
			return fmt.Errorf("sentry initialize failed: %w", errSentry)
		}
	}

	return nil
}

func Dump(p interface{}, origin string, stack []byte) {
	gFileLogger.Printf("%s panic: %v\n%s\n", origin, p, string(stack))

	if gIsConsoleEnabled {
		fmt.Printf(color.Red("%s panic: %v\n%s\n"), origin, p, string(stack))
	}

	if gIsSentryEnabled {
		sentry.CaptureException(fmt.Errorf("%s panic: %v\n%s\n", origin, p, string(stack)))
		defer sentry.Flush(2 * time.Second)
	}
}

func Recovery() gin.HandlerFunc {
	return gin.RecoveryWithWriter(gLogger)
}

func (this *FLogger) Write(buf []byte) (n int, err error) {
	if gIsConsoleEnabled {
		fmt.Print(string(buf))
	}

	// remove color escape sequences from buf made by gin.RecoveryWithWriter
	cleanBuf := gReColorCode.ReplaceAll(buf, nil)

	return gFileRotator.Write(cleanBuf)
}
