package timeop

import (
	"testing"
	"time"
)

func TestParseCmsStr(t *testing.T) {
	now := DropSeconds(time.Now())
	nowCmsStr := now.Format(CmsLayout)
	parsedTime, err := ParseCmsStr(nowCmsStr)
	if err != nil {
		t.Errorf("Failed to parse CMS string: %v", err)
		return
	}

	t.Logf("Original time: %v", now)
	t.Logf("Parsed time: %v", parsedTime)

	if now.Before(parsedTime) {
		t.Logf("Original time is before parsed time: %v < %v", now, parsedTime)
	}
	if now.After(parsedTime) {
		t.Logf("Original time is after parsed time: %v > %v", now, parsedTime)
	}

	if !now.Equal(parsedTime) {
		t.Errorf("Parsed time does not match original time: %v != %v", now, parsedTime)
		return
	}
}

func TestTimeAt(t *testing.T) {
	now := time.Now()
	laterAtHour := TimeAtHour(now, now.Hour()+1)

	t.Logf("Current time: %v", now)
	t.Logf("Later time at next hour: %v", laterAtHour)

	if !laterAtHour.After(now) {
		t.Errorf("Expected later time to be after current time: %v !> %v", laterAtHour, now)
		return
	}
}

func TestDateDiffAsDays(t *testing.T) {
	t1 := time.Date(2023, 10, 1, 10, 30, 0, 0, time.Local)
	t2 := time.Date(2023, 10, 5, 9, 15, 0, 0, time.Local)

	diff := DateDiffAsDays(t1, t2)
	expectedDiff := 4

	if diff != expectedDiff {
		t.Errorf("Expected date difference: %d, got: %d", expectedDiff, diff)
	}

	t1 = time.Date(2023, 10, 5, 9, 15, 0, 0, time.Local)
	t2 = time.Date(2023, 10, 6, 1, 0, 0, 0, time.Local)

	diff = DateDiffAsDays(t1, t2)
	expectedDiff = 1

	if diff != expectedDiff {
		t.Errorf("Expected date difference: %d, got: %d", expectedDiff, diff)
	}
}
