package zapper

import (
	"fmt"
	"fs1/common/config"
	"fs1/common/sqflake"
	"os"
	"time"

	rotatelogs "github.com/lestrrat-go/file-rotatelogs"
	"go.uber.org/zap"
	"go.uber.org/zap/zapcore"
)

var gLogger *FLogger
var gSugar *zap.SugaredLogger
var gConsoleLevel zap.AtomicLevel
var gFileLevel zap.AtomicLevel
var gInitialConsoleLevel zapcore.Level
var gInitialFileLelvel zapcore.Level
var gFileLogger *FLogger
var gIdGen *sqflake.FGen

// Init builds zap logger
func Init(cfg *config.FConfig) error {
	nodeId := cfg.GetInt("nodeId")
	gIdGen = sqflake.NewGen(nodeId)

	console, err := buildConsole(cfg.Sub("console"))
	if err != nil {
		return err
	}

	file, err := buildFile(cfg.Sub("file"))
	if err != nil {
		return err
	}

	gFileLogger = &FLogger{z: zap.New(file)}

	core := zapcore.NewTee(console, file)
	gLogger = &FLogger{z: zap.New(core)}
	gSugar = gLogger.Sugar()

	return nil
}

// Cleanup flushes pending logs
// always call it defer zapper.Cleanup() in the main after zapper.Init()
func Cleanup() {
	if gLogger != nil {
		// Ignore err from Sync(). https://github.com/uber-go/zap/issues/328
		_ = gLogger.Sync()
	}
}

// Mute mutes almost all logs
func Mute() {
	gConsoleLevel.SetLevel(zap.WarnLevel)
	gFileLevel.SetLevel(zap.WarnLevel)
}

// Unmute restores original log level
func Unmute() {
	gConsoleLevel.SetLevel(gInitialConsoleLevel)
	gFileLevel.SetLevel(gInitialFileLelvel)
}

func ConsoleLevel() string {
	return gConsoleLevel.Level().CapitalString()
}

func FileLevel() string {
	return gFileLevel.Level().CapitalString()
}

func FileLogger() *FLogger {
	return gFileLogger
}

func GlobalLogger() *FLogger {
	return gLogger
}

func buildConsole(cfg *config.FConfig) (zapcore.Core, error) {
	gConsoleLevel = zap.NewAtomicLevel()
	err := unmarshalLevel(gConsoleLevel, cfg.GetString("level"))
	if err != nil {
		return nil, fmt.Errorf("console log level: %w", err)
	}

	gInitialConsoleLevel = gConsoleLevel.Level()
	encoderCfg := zap.NewDevelopmentEncoderConfig()
	encoderCfg.EncodeTime = zapcore.TimeEncoderOfLayout("2006-01-02 15:04:05.000")
	encoder := zapcore.NewConsoleEncoder(encoderCfg)
	ws := zapcore.Lock(os.Stdout)

	return zapcore.NewCore(encoder, ws, gConsoleLevel), nil
}

func buildFile(cfg *config.FConfig) (zapcore.Core, error) {
	maxAge := time.Hour * 24 * time.Duration(cfg.GetInt("maxAgeDay"))
	rotTime := time.Hour * time.Duration(cfg.GetInt("rotationTimeHour"))
	rotator, err := rotatelogs.New(
		cfg.GetString("path"),
		rotatelogs.WithMaxAge(maxAge),
		rotatelogs.WithRotationTime(rotTime))
	if err != nil {
		return nil, fmt.Errorf("file log path: %w", err)
	}

	gFileLevel = zap.NewAtomicLevel()
	err = unmarshalLevel(gFileLevel, cfg.GetString("level"))
	if err != nil {
		return nil, fmt.Errorf("file log level: %w", err)
	}

	gInitialFileLelvel = gFileLevel.Level()

	encoderCfg := zap.NewProductionEncoderConfig()
	// override default although default is faster for readability
	encoderCfg.EncodeLevel = zapcore.CapitalLevelEncoder
	encoderCfg.TimeKey = "date"
	encoderCfg.EncodeTime = zapcore.ISO8601TimeEncoder
	encoder := zapcore.NewJSONEncoder(encoderCfg)

	ws := zapcore.AddSync(rotator)
	if ws == nil {
		return nil, fmt.Errorf("cannot create sync of log rotator")
	}

	return zapcore.NewCore(encoder, ws, gFileLevel), nil
}

func unmarshalLevel(level zap.AtomicLevel, str string) error {
	return level.UnmarshalText([]byte(str))
}
