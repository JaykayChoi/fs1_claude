package zapper

import (
	"strconv"
	"time"

	"go.uber.org/zap"
	"go.uber.org/zap/zapcore"
)

type FLogger struct {
	z *zap.Logger
}

// IObjectEncoder is interface needed for the object to be logged
type IObjectEncoder = zapcore.ObjectEncoder

// FObjectMarshalerFunc adapts function to ObjectEncoder
type FObjectMarshalerFunc = zapcore.ObjectMarshalerFunc

// A Field is a marshaling operation used to add a key-value pair to a logger's
// context. Most fields are lazily marshaled, so it's inexpensive to add fields
// to disabled debug-level log statements.
type Field = zapcore.Field

// Debug logs a message with some additional context. The variadic key-value
// pairs are treated as they are in With.
//
// When debug-level logging is disabled, this is much faster than
//
//	s.With(keysAndValues).Debug(msg)
func Debug(msg string, keysAndValues ...interface{}) {
	gSugar.Debugw(msg, embedLogIdAndValue(keysAndValues)...)
}

// Info logs a message with some additional context. The variadic key-value
// pairs are treated as they are in With.
func Info(msg string, keysAndValues ...interface{}) {
	gSugar.Infow(msg, embedLogIdAndValue(keysAndValues)...)
}

// Warn logs a message with some additional context. The variadic key-value
// pairs are treated as they are in With.
func Warn(msg string, keysAndValues ...interface{}) {
	gSugar.Warnw(msg, embedLogIdAndValue(keysAndValues)...)
}

// Error logs a message with some additional context. The variadic key-value
// pairs are treated as they are in With.
func Error(msg string, keysAndValues ...interface{}) {
	gSugar.Errorw(msg, embedLogIdAndValue(keysAndValues)...)
}

// DPanic logs a message with some additional context. In development, the
// logger then panics. (See DPanicLevel for details.) The variadic key-value
// pairs are treated as they are in With.
func DPanic(msg string, keysAndValues ...interface{}) {
	gSugar.DPanicw(msg, embedLogIdAndValue(keysAndValues)...)
}

// Panic logs a message with some additional context, then panics. The
// variadic key-value pairs are treated as they are in With.
func Panic(msg string, keysAndValues ...interface{}) {
	gSugar.Panicw(msg, embedLogIdAndValue(keysAndValues)...)
}

// Fatal logs a message with some additional context, then calls os.Exit. The
// variadic key-value pairs are treated as they are in With.
func Fatal(msg string, keysAndValues ...interface{}) {
	gSugar.Fatalw(msg, embedLogIdAndValue(keysAndValues)...)
}

// Sync flushes any buffered log entries.
func Sync() error {
	return gLogger.Sync()
}

// Strings constructs a field that carries a slice of strings.
func Strings(key string, ss []string) Field {
	return zap.Strings(key, ss)
}

// String constructs a field with the given key and value.
func String(key string, val string) Field {
	return zap.String(key, val)
}

// Ints constructs a field that carries a slice of integers.
func Ints(key string, nums []int) Field {
	return zap.Ints(key, nums)
}

// Int constructs a field with the given key and value.
func Int(key string, val int) Field {
	return zap.Int64(key, int64(val))
}

func Float64(key string, val float64) Field {
	return zap.Float64(key, val)
}

func Bool(key string, val bool) Field {
	return zap.Bool(key, val)
}

// Duration constructs a field with the given key and value. The encoder
// controls how the duration is serialized.
func Duration(key string, val time.Duration) Field {
	return zap.Duration(key, val)
}

func Any(key string, val any) Field {
	return zap.Any(key, val)
}

// Time constructs a Field with the given key and value. The encoder
// controls how the time is serialized.
func Time(key string, val time.Time) Field {
	return zap.Time(key, val)
}

func (this *FLogger) Sugar() *zap.SugaredLogger {
	return this.z.Sugar()
}

func (this *FLogger) Debug(msg string, fields ...Field) {
	this.z.Debug(msg, embedLogIdField(fields)...)
}

func (this *FLogger) Info(msg string, fields ...Field) {
	this.z.Info(msg, embedLogIdField(fields)...)
}

func (this *FLogger) Warn(msg string, fields ...Field) {
	this.z.Warn(msg, embedLogIdField(fields)...)
}

func (this *FLogger) Error(msg string, fields ...Field) {
	this.z.Error(msg, embedLogIdField(fields)...)
}

func (this *FLogger) DPanic(msg string, fields ...Field) {
	this.z.DPanic(msg, embedLogIdField(fields)...)
}

func (this *FLogger) Panic(msg string, fields ...Field) {
	this.z.Panic(msg, embedLogIdField(fields)...)
}

func (this *FLogger) Fatal(msg string, fields ...Field) {
	this.z.Fatal(msg, embedLogIdField(fields)...)
}

func (this *FLogger) Sync() error {
	return this.z.Sync()
}

func embedLogIdAndValue(keysAndValues []interface{}) []interface{} {
	logId := nextLogId()
	keysAndValues = append(keysAndValues, "logid", logId)
	return keysAndValues
}

func embedLogIdField(fields []Field) []Field {
	logId := nextLogId()
	fields = append(fields, zap.String("logid", logId))
	return fields
}

func nextLogId() string {
	logId := gIdGen.Next()
	return strconv.FormatInt(int64(logId), 10)
}
