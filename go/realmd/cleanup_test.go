package realmd

import (
	"errors"
	"slices"
	"strings"
	"sync/atomic"
	"testing"
	"time"
)

// cleanup.go 의 RunCleanupOnce / RunCleanupLoop 단위 테스트.
//
// 실제 DB / Redis 없이 FCleanerDeps 의 모든 함수를 fake 로 주입 — DistinctXxx →
// IsXxxLive → ClearXxxForNode 의 결정/연산이 정확히 의도대로 작동하는지 검증.

func TestRunCleanupOnce_EvictsOnlyDeadNodes(t *testing.T) {
	// DB 에 nodeId [1,2,3] 등록. 그 중 1,3 만 live. 2 가 evict 대상.
	deps := &FCleanerDeps{
		DistinctLastLobbydIds: func() ([]int, error) { return []int{1, 2, 3}, nil },
		DistinctLastPushdIds:  func() ([]int, error) { return nil, nil },
		IsLobbydLive: func(id int) bool {
			return id == 1 || id == 3
		},
		IsPushdLive: func(int) bool { return true },
		ClearLobbydForNode: func(id int) (int64, error) {
			if id != 2 {
				t.Errorf("ClearLobbydForNode called for live nodeId %d", id)
			}
			return 5, nil
		},
		ClearPushdForNode: func(int) (int64, error) { return 0, nil },
	}

	res := RunCleanupOnce(deps)
	if res.LobbydCandidates != 3 {
		t.Errorf("LobbydCandidates=%d, want 3", res.LobbydCandidates)
	}
	if res.LobbydEvicted != 1 {
		t.Errorf("LobbydEvicted=%d, want 1 (only nodeId 2)", res.LobbydEvicted)
	}
	if res.LobbydRowsCleared != 5 {
		t.Errorf("LobbydRowsCleared=%d, want 5", res.LobbydRowsCleared)
	}
	if len(res.Errors) != 0 {
		t.Errorf("Errors=%v, want empty", res.Errors)
	}
}

func TestRunCleanupOnce_BothDomains(t *testing.T) {
	// lobbyd: [1,2] / pushd: [10,11] 등록. lobbyd 1, pushd 11 만 dead.
	deps := &FCleanerDeps{
		DistinctLastLobbydIds: func() ([]int, error) { return []int{1, 2}, nil },
		DistinctLastPushdIds:  func() ([]int, error) { return []int{10, 11}, nil },
		IsLobbydLive:          func(id int) bool { return id == 2 },
		IsPushdLive:           func(id int) bool { return id == 10 },
		ClearLobbydForNode:    func(id int) (int64, error) { return 3, nil },
		ClearPushdForNode:     func(id int) (int64, error) { return 7, nil },
	}

	res := RunCleanupOnce(deps)
	if res.LobbydEvicted != 1 || res.LobbydRowsCleared != 3 {
		t.Errorf("lobbyd: evicted=%d rows=%d, want 1/3", res.LobbydEvicted, res.LobbydRowsCleared)
	}
	if res.PushdEvicted != 1 || res.PushdRowsCleared != 7 {
		t.Errorf("pushd: evicted=%d rows=%d, want 1/7", res.PushdEvicted, res.PushdRowsCleared)
	}
}

func TestRunCleanupOnce_NoOpWhenAllLive(t *testing.T) {
	var clearCalls atomic.Int32
	deps := &FCleanerDeps{
		DistinctLastLobbydIds: func() ([]int, error) { return []int{1, 2, 3}, nil },
		DistinctLastPushdIds:  func() ([]int, error) { return []int{10}, nil },
		IsLobbydLive:          func(int) bool { return true },
		IsPushdLive:           func(int) bool { return true },
		ClearLobbydForNode: func(int) (int64, error) {
			clearCalls.Add(1)
			return 0, nil
		},
		ClearPushdForNode: func(int) (int64, error) {
			clearCalls.Add(1)
			return 0, nil
		},
	}

	res := RunCleanupOnce(deps)
	if clearCalls.Load() != 0 {
		t.Errorf("Clear* called %d times when all live, want 0", clearCalls.Load())
	}
	if res.LobbydCandidates != 3 || res.PushdCandidates != 1 {
		t.Errorf("candidates: lobbyd=%d pushd=%d, want 3/1", res.LobbydCandidates, res.PushdCandidates)
	}
}

func TestRunCleanupOnce_DistinctErrorIsolatesDomain(t *testing.T) {
	// lobbyd Distinct err → lobbyd 부분만 error. pushd 는 정상 진행.
	deps := &FCleanerDeps{
		DistinctLastLobbydIds: func() ([]int, error) { return nil, errors.New("db down") },
		DistinctLastPushdIds:  func() ([]int, error) { return []int{10}, nil },
		IsPushdLive:           func(int) bool { return false },
		ClearPushdForNode:     func(int) (int64, error) { return 2, nil },
	}

	res := RunCleanupOnce(deps)
	if res.PushdEvicted != 1 {
		t.Errorf("PushdEvicted=%d, want 1 (pushd not blocked by lobbyd err)", res.PushdEvicted)
	}
	if len(res.Errors) != 1 {
		t.Fatalf("Errors len=%d, want 1", len(res.Errors))
	}
	if !strings.Contains(res.Errors[0].Error(), "DistinctLastLobbydIds") {
		t.Errorf("err = %q, want context", res.Errors[0].Error())
	}
}

func TestRunCleanupOnce_ClearErrorContinuesToNextNode(t *testing.T) {
	// node 1 evict 실패 → error 누적. node 2 evict 는 계속 진행.
	var clearedIds []int
	deps := &FCleanerDeps{
		DistinctLastLobbydIds: func() ([]int, error) { return []int{1, 2}, nil },
		DistinctLastPushdIds:  func() ([]int, error) { return nil, nil },
		IsLobbydLive:          func(int) bool { return false },
		ClearLobbydForNode: func(id int) (int64, error) {
			clearedIds = append(clearedIds, id)
			if id == 1 {
				return 0, errors.New("update failed")
			}
			return 4, nil
		},
	}

	res := RunCleanupOnce(deps)
	if !slices.Equal(clearedIds, []int{1, 2}) {
		t.Errorf("clearedIds=%v, want [1,2] (continue past err)", clearedIds)
	}
	if res.LobbydEvicted != 1 {
		t.Errorf("LobbydEvicted=%d, want 1 (node 2 succeeded)", res.LobbydEvicted)
	}
	if len(res.Errors) != 1 {
		t.Errorf("Errors len=%d, want 1", len(res.Errors))
	}
}

func TestRunCleanupOnce_RowsAffectedZeroIsNotError(t *testing.T) {
	// dead node 가 clear 시 0 row UPDATE — race 로 다른 lobbyd 가 이미 갱신.
	// 정상 동작 (idempotent CAS) 으로 evict count 는 ++.
	deps := &FCleanerDeps{
		DistinctLastLobbydIds: func() ([]int, error) { return []int{5}, nil },
		DistinctLastPushdIds:  func() ([]int, error) { return nil, nil },
		IsLobbydLive:          func(int) bool { return false },
		ClearLobbydForNode:    func(int) (int64, error) { return 0, nil }, // rows=0
	}

	res := RunCleanupOnce(deps)
	if res.LobbydEvicted != 1 {
		t.Errorf("LobbydEvicted=%d, want 1 (zero-rows is not an error)", res.LobbydEvicted)
	}
	if res.LobbydRowsCleared != 0 {
		t.Errorf("rows=%d, want 0", res.LobbydRowsCleared)
	}
}

func TestRunCleanupLoop_StopsOnSignal(t *testing.T) {
	var calls atomic.Int32
	deps := &FCleanerDeps{
		DistinctLastLobbydIds: func() ([]int, error) {
			calls.Add(1)
			return nil, nil
		},
		DistinctLastPushdIds: func() ([]int, error) { return nil, nil },
		IsLobbydLive:         func(int) bool { return true },
		IsPushdLive:          func(int) bool { return true },
		ClearLobbydForNode:   func(int) (int64, error) { return 0, nil },
		ClearPushdForNode:    func(int) (int64, error) { return 0, nil },
	}
	stop := make(chan struct{})

	// 30ms period → 100ms 윈도우에 최소 2 cycles, 6 미만 (3 cycles 정도 예상).
	done := make(chan struct{})
	go func() {
		RunCleanupLoop(deps, 30*time.Millisecond, stop, nil)
		close(done)
	}()
	time.Sleep(100 * time.Millisecond)
	close(stop)

	select {
	case <-done:
		// good
	case <-time.After(500 * time.Millisecond):
		t.Fatal("RunCleanupLoop did not exit within 500ms after stop")
	}
	n := calls.Load()
	if n < 1 || n > 10 {
		t.Errorf("calls=%d, want roughly 2-5 (allowing scheduling jitter)", n)
	}
}

func TestRunCleanupLoop_InvokesCallback(t *testing.T) {
	var cbCalls atomic.Int32
	deps := &FCleanerDeps{
		DistinctLastLobbydIds: func() ([]int, error) { return []int{42}, nil },
		DistinctLastPushdIds:  func() ([]int, error) { return nil, nil },
		IsLobbydLive:          func(int) bool { return false },
		ClearLobbydForNode:    func(int) (int64, error) { return 1, nil },
	}
	stop := make(chan struct{})

	go RunCleanupLoop(deps, 30*time.Millisecond, stop, func(r FCleanupResult) {
		if r.LobbydEvicted == 1 {
			cbCalls.Add(1)
		}
	})
	time.Sleep(100 * time.Millisecond)
	close(stop)

	if got := cbCalls.Load(); got < 1 {
		t.Errorf("callback fires=%d, want ≥1", got)
	}
}

