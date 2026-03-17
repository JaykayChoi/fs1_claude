package timeop

import (
	"time"
)

const DayInSeconds = 24 * 60 * 60
const WeekInSeconds = 7 * DayInSeconds
const MonthInSeconds = 30 * DayInSeconds
const CmsLayout = "0601021504"
const UnrealLayout = "2006.01.02-15.04.05"

var ReasonableEndDate time.Time = time.Date(9999, 12, 31, 23, 59, 59, 0, time.Local)

// UnixSecNow returns the current time with second precision.
func UnixSecNow() time.Time {
	return time.Unix(time.Now().Unix(), 0)
}

// UnixSecInterval calculates the interval in seconds between the current time and a given time.
func UnixSecInterval(after time.Time, before time.Time) int64 {
	return after.Unix() - before.Unix()
}

// UnixSecElapsed calculates the elapsed time in seconds since a given time.
func UnixSecElapsed(before time.Time) int64 {
	return UnixSecNow().Unix() - before.Unix()
}

func IsSameDate(t1, t2 time.Time) bool {
	return t1.Year() == t2.Year() && t1.Month() == t2.Month() && t1.Day() == t2.Day()
}

func IsClose(t1, t2 time.Time, interval time.Duration) bool {
	diff := t1.Sub(t2)
	return diff >= -interval && diff <= interval
}

func TimeAtHour(t time.Time, hour int) time.Time {
	return time.Date(t.Year(), t.Month(), t.Day(), hour, 0, 0, 0, time.Local)
}

func TimeAtDay(t time.Time, day int, hour int) time.Time {
	return time.Date(t.Year(), t.Month(), day, hour, 0, 0, 0, time.Local)
}

func DropSeconds(t time.Time) time.Time {
	return time.Date(t.Year(), t.Month(), t.Day(), t.Hour(), t.Minute(), 0, 0, time.Local)
}

// always returns non-negative value
func DateDiffAsDays(t1, t2 time.Time) int {
	// Ensure t2 is after t1
	if t2.Before(t1) {
		t1, t2 = t2, t1
	}

	date1 := TimeAtHour(t1, 0)
	date2 := TimeAtHour(t2, 0)

	diff := date2.Sub(date1)

	return int(diff.Hours() / 24)
}

func GetZeroEpoch() int64 {
	return time.Unix(0, 0).Unix()
}

func IsZeroEpoch(epoch int64) bool {
	return GetZeroEpoch() == epoch
}

func ParseCmsStr(str string) (time.Time, error) {
	// 문자열을 로컬 타임존으로 파싱
	parsedTime, err := time.ParseInLocation(CmsLayout, str, time.Local)
	if err != nil {
		return time.Time{}, err
	}

	return parsedTime, nil
}

func ParseCmsStrInGmt(str string) (time.Time, error) {
	// 문자열을 GMT 타임존으로 파싱해 로컬 타임존으로 변환
	parsedTime, err := time.ParseInLocation(CmsLayout, str, time.UTC)
	if err != nil {
		return time.Time{}, err
	}

	return parsedTime.In(time.Local), nil
}

func FormatCms(t time.Time) string {
	// 원하는 포맷: "0601021504" (yyMMddHHmm)
	return t.Format(CmsLayout)
}

func ParseUnrealStr(str string) (time.Time, error) {
	parsedTime, err := time.ParseInLocation(UnrealLayout, str, time.Local)
	if err != nil {
		return time.Time{}, err
	}

	return parsedTime, nil
}

func FormatUnreal(t time.Time) string {
	return t.Format(UnrealLayout)
}
func ParseUnityStr(str string) (time.Time, error) {
	return ParseUnrealStr(str)
}

func FormatUnity(t time.Time) string {
	return FormatUnreal(t)
}
