package maintenance

import (
	"encoding/json"
	"fmt"
	"fs1/gatewayd/gconf"
	"fs1/gatewayd/s3con"
	"sync"
	"time"

	"github.com/robfig/cron/v3"
)

type FGmMaintenanceInfo struct {
	ScheduledOn    bool  `json:"scheduled_on"`
	TemporaryStart int64 `json:"temporary_start"`
	TemporaryEnd   int64 `json:"temporary_end"`
}

var (
	gGmMaintenanceInfo FGmMaintenanceInfo
	mu                 sync.RWMutex
)

func RefreshMaintenance() (*FGmMaintenanceInfo, error) {
	mu.Lock()
	defer mu.Unlock()

	s3Client := s3con.GetS3Connection()
	if s3Client == nil {
		return nil, fmt.Errorf("s3 client is null.")
	}

	data, _, err := s3Client.DownloadJSON(gconf.S3Config.MObjectKey)
	if err != nil {
		return nil, fmt.Errorf("s3 download failed: %v", err)
	}

	if len(data) == 0 {
		return nil, fmt.Errorf("empty maintenance")
	}

	var info FGmMaintenanceInfo
	if err = json.Unmarshal(data, &info); err != nil {
		return nil, fmt.Errorf("unmarshall failed: %v", err)
	}

	gGmMaintenanceInfo = info

	return &info, nil
}

func GetCurMaintanenceInfo() (bool, int64, int64) {
	mu.RLock()
	defer mu.RUnlock()

	now := time.Now()

	// 정기 점검에 해당하는지 검사
	if gGmMaintenanceInfo.ScheduledOn {
		if on, start, end := GetOverlappedOrNextMaintenance(now); on {
			return true, start.Unix(), end.Unix()
		}
	}

	// 임시 점검에 해당하는지 검사
	if gGmMaintenanceInfo.TemporaryStart == int64(0) || gGmMaintenanceInfo.TemporaryEnd == int64(0) {
		return false, 0, 0
	}
	epoch := now.Unix()
	if epoch < gGmMaintenanceInfo.TemporaryStart || epoch > gGmMaintenanceInfo.TemporaryEnd {
		return false, 0, 0
	}
	return true, gGmMaintenanceInfo.TemporaryStart, gGmMaintenanceInfo.TemporaryEnd
}

// 현재 시간에 걸쳐있거나 다음 점검 시간을 계산
func GetOverlappedOrNextMaintenance(now time.Time) (bool, time.Time, time.Time) {
	m := gconf.MaintenanceSchedule

	// Cron 표현식을 파싱하여 스케줄 객체 생성
	schedule, err := cron.ParseStandard(m.StartCron)
	if err != nil {
		return false, time.Time{}, time.Time{}
	}

	// 현재 시간 기준 가장 가까운 점검 시작 시간 계산
	startTime := schedule.Next(now.Add(-24 * time.Hour))

	// 종료 시간은 시작 시간 + 지속 시간
	endTime := startTime.Add(time.Duration(m.DurationInMin) * time.Minute)

	// 현재 시간이 점검 기간에 포함되어 있는지 확인
	if now.After(startTime) && now.Before(endTime) {
		// 현재 점검 기간 내에 있으면 현재 점검 시작/종료 시간을 반환
		return true, startTime, endTime
	} else if now.Before(startTime) {
		// 현재 시간이 다음 점검 시작 시간 이전이라면, 다음 점검 반환
		return false, startTime, endTime
	} else {
		// 현재 시간이 종료 시간 이후인 경우, 다음 점검을 반환
		nextStartTime := schedule.Next(now)
		nextEndTime := nextStartTime.Add(time.Duration(m.DurationInMin) * time.Minute)
		return false, nextStartTime, nextEndTime
	}
}
