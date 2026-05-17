// realmd 의 cleanup 로직 — lobbyd/pushd 노드 evict 시 users 테이블의 stale
// ownership (last_lobbyd_id, last_pushd_id) 정리.
//
// realmd binary 와 같은 package main 에 위치. 단위 테스트는 cleanup_test.go.
//
// Walking-skeleton 범위:
//   - DB 에서 DISTINCT non-zero nodeId 수집
//   - 각 nodeId 가 wredis registry 에 fresh entry 인지 검사
//   - 부재 (evict) 면 ClearLastXxxForNode 일괄 UPDATE
//
// Phase H 전체 범위에서 deferred (.claude/memory/TODO.md 의 Server Scalability
// 항목):
//   - Redis Lua atomic scan + DEL
//   - allKick / GM 강제 정리 실 구현
//   - scheduler (cron-style 작업 framework)
//   - keyspace notification subscriber (__keyevent@*__:expired)
package main

import (
	"fmt"
	"time"
)

// FCleanerDeps 가 cleanup 로직이 의존하는 외부 함수들 — 단위 테스트가 fake 주입
// 가능. 운영에서는 wdb/wredis 의 실제 함수에 binding.
type FCleanerDeps struct {
	DistinctLastLobbydIds func() ([]int, error)
	DistinctLastPushdIds  func() ([]int, error)
	IsLobbydLive          func(nodeId int) bool
	IsPushdLive           func(nodeId int) bool
	ClearLobbydForNode    func(nodeId int) (int64, error)
	ClearPushdForNode     func(nodeId int) (int64, error)
}

// FCleanupResult 가 한 cycle 의 통계.
type FCleanupResult struct {
	LobbydCandidates  int
	LobbydEvicted     int
	LobbydRowsCleared int64
	PushdCandidates   int
	PushdEvicted      int
	PushdRowsCleared  int64
	Errors            []error
}

// RunCleanupOnce 가 단일 cycle 을 실행하고 결과 반환. 운영 daemon 은 이 함수를
// ticker 로 주기 호출 (e.g. 30s).
//
// 정책:
//   - DistinctLastXxxIds 가 에러면 그 영역 (lobbyd/pushd) 만 skip — 다른 영역은
//     계속 시도.
//   - IsXxxLive 가 false 인 nodeId 만 evict.
//   - ClearXxxForNode err 는 errors 에 누적; 다음 nodeId 로 진행.
//   - rows-affected 가 0 이어도 정상 (race 로 다른 lobbyd 가 이미 갱신).
func RunCleanupOnce(d *FCleanerDeps) FCleanupResult {
	res := FCleanupResult{}

	if d.DistinctLastLobbydIds != nil {
		ids, err := d.DistinctLastLobbydIds()
		if err != nil {
			res.Errors = append(res.Errors, fmt.Errorf("DistinctLastLobbydIds: %w", err))
		} else {
			res.LobbydCandidates = len(ids)
			for _, id := range ids {
				if d.IsLobbydLive(id) {
					continue
				}
				cleared, cerr := d.ClearLobbydForNode(id)
				if cerr != nil {
					res.Errors = append(res.Errors,
						fmt.Errorf("ClearLobbydForNode(%d): %w", id, cerr))
					continue
				}
				res.LobbydEvicted++
				res.LobbydRowsCleared += cleared
			}
		}
	}

	if d.DistinctLastPushdIds != nil {
		ids, err := d.DistinctLastPushdIds()
		if err != nil {
			res.Errors = append(res.Errors, fmt.Errorf("DistinctLastPushdIds: %w", err))
		} else {
			res.PushdCandidates = len(ids)
			for _, id := range ids {
				if d.IsPushdLive(id) {
					continue
				}
				cleared, cerr := d.ClearPushdForNode(id)
				if cerr != nil {
					res.Errors = append(res.Errors,
						fmt.Errorf("ClearPushdForNode(%d): %w", id, cerr))
					continue
				}
				res.PushdEvicted++
				res.PushdRowsCleared += cleared
			}
		}
	}

	return res
}

// RunCleanupLoop 가 ticker 로 주기 cleanup 실행. onResult 가 nil 이 아니면 매
// cycle 의 결과를 callback — 운영에서는 metric/log 로 hook.
//
// 종료 조건: stop 채널 close.
func RunCleanupLoop(d *FCleanerDeps, period time.Duration, stop <-chan struct{},
	onResult func(FCleanupResult)) {
	t := time.NewTicker(period)
	defer t.Stop()
	for {
		select {
		case <-stop:
			return
		case <-t.C:
			r := RunCleanupOnce(d)
			if onResult != nil {
				onResult(r)
			}
		}
	}
}
