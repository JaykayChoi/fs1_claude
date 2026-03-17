package color

import (
	"fmt"
	"runtime"
	"testing"
)

const (
	ColorReset  = "\033[0m"
	ColorRed    = "\033[31m"
	ColorGreen  = "\033[32m"
	ColorYellow = "\033[33m"
	ColorBlue   = "\033[34m"
	ColorPurple = "\033[35m"
	ColorCyan   = "\033[36m"
	ColorWhite  = "\033[37m"
)

// this Fatalf can colorize the message but t.Logf always print color.go:30 in message
func Fatalf(t *testing.T, format string, args ...interface{}) {
	_, file, line, ok := runtime.Caller(1)
	if !ok {
		t.Fatalf("Failed to get caller information")
	}

	message := fmt.Sprintf(format, args...)
	coloredMessage := fmt.Sprintf("%s%s%s", ColorRed, message, ColorReset)

	t.Logf("%s:%d: %s\n", file, line, coloredMessage)
	t.FailNow()
}

func Red(Str string) string {
	return ColorRed + Str + ColorReset
}

func Green(Str string) string {
	return ColorGreen + Str + ColorReset
}

func Yellow(Str string) string {
	return ColorYellow + Str + ColorReset
}

func Blue(Str string) string {
	return ColorBlue + Str + ColorReset
}

func Purple(Str string) string {
	return ColorPurple + Str + ColorReset
}

func Cyan(Str string) string {
	return ColorCyan + Str + ColorReset
}

func White(Str string) string {
	return ColorWhite + Str + ColorReset
}
