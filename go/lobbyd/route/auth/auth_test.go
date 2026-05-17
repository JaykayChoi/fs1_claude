package auth

import (
	"errors"
	"strings"
	"sync/atomic"
	"testing"

	"fs1/cms"
)

// claimUserLobbydOwnership 의 retry/error 경로 단위 테스트.
//
// 실제 DB 의 CAS 원자성은 Phase J 통합 테스트에서 검증. 여기서는 wdb 함수를
// 패키지-레벨 var (fnGetUserLoginState, fnCompareAndSwapUserLastLobbydId) 로
// stub 해서 retry 횟수, 에러 wrapping, prevNodeId 반환을 가드한다.
//
// 각 테스트는 swapClaimFns 로 swap 후 t.Cleanup 에서 복원 — 테스트 간 누설 방지.

const (
	testAccountId cms.FAccountId = 100
	testServerId  cms.FServerId  = 1
	testMyNodeId                 = 7
)

// swapClaimFns replaces both wdb stubs and returns a restorer registered via t.Cleanup.
func swapClaimFns(t *testing.T,
	get func(cms.FAccountId, cms.FServerId) (cms.FUserId, int, error),
	cas func(cms.FAccountId, cms.FServerId, int, int) (bool, error),
) {
	t.Helper()
	origGet := fnGetUserLoginState
	origCas := fnCompareAndSwapUserLastLobbydId
	fnGetUserLoginState = get
	fnCompareAndSwapUserLastLobbydId = cas
	t.Cleanup(func() {
		fnGetUserLoginState = origGet
		fnCompareAndSwapUserLastLobbydId = origCas
	})
}

func TestClaim_FirstTryWin_NoPrevOwner(t *testing.T) {
	// 첫 호출: prev=0 (이전 owner 없음) + CAS won=true → 0번 retry 로 즉시 성공.
	var getCalls, casCalls atomic.Int32
	swapClaimFns(t,
		func(a cms.FAccountId, s cms.FServerId) (cms.FUserId, int, error) {
			getCalls.Add(1)
			return cms.FUserId(42), 0, nil
		},
		func(a cms.FAccountId, s cms.FServerId, expected, newId int) (bool, error) {
			casCalls.Add(1)
			if expected != 0 {
				t.Errorf("expected prev=0 on first try, got %d", expected)
			}
			if newId != testMyNodeId {
				t.Errorf("newId=%d, want %d", newId, testMyNodeId)
			}
			return true, nil
		},
	)

	prev, err := claimUserLobbydOwnership(testAccountId, testServerId, testMyNodeId)
	if err != nil {
		t.Fatalf("unexpected err: %v", err)
	}
	if prev != 0 {
		t.Errorf("prev=%d, want 0", prev)
	}
	if got := getCalls.Load(); got != 1 {
		t.Errorf("GetUserLoginState calls=%d, want 1", got)
	}
	if got := casCalls.Load(); got != 1 {
		t.Errorf("CAS calls=%d, want 1", got)
	}
}

func TestClaim_FirstTryWin_WithPrevOwner(t *testing.T) {
	// 첫 호출에 prev=42 (다른 lobbyd 가 stale claim 보유) + CAS won=true →
	// claim 성공 + prev=42 반환 (caller 가 dup-kick 결정 가능).
	swapClaimFns(t,
		func(a cms.FAccountId, s cms.FServerId) (cms.FUserId, int, error) {
			return cms.FUserId(1), 42, nil
		},
		func(a cms.FAccountId, s cms.FServerId, expected, newId int) (bool, error) {
			if expected != 42 {
				t.Errorf("expected=%d, want 42", expected)
			}
			return true, nil
		},
	)

	prev, err := claimUserLobbydOwnership(testAccountId, testServerId, testMyNodeId)
	if err != nil {
		t.Fatalf("unexpected err: %v", err)
	}
	if prev != 42 {
		t.Errorf("prev=%d, want 42 (caller signals dup-kick)", prev)
	}
}

func TestClaim_RetryThenWin(t *testing.T) {
	// 1st CAS won=false (concurrent writer 가 변경), 2nd CAS won=true.
	// GetState 도 두 번 호출 (각 retry 의 시작에서 prev 재read).
	var attempt atomic.Int32
	getCalls := atomic.Int32{}
	casCalls := atomic.Int32{}
	swapClaimFns(t,
		func(a cms.FAccountId, s cms.FServerId) (cms.FUserId, int, error) {
			n := getCalls.Add(1)
			// 1st read: prev=10 (concurrent CAS 직전), 2nd read: prev=20 (concurrent 가 변경됨)
			if n == 1 {
				return 1, 10, nil
			}
			return 1, 20, nil
		},
		func(a cms.FAccountId, s cms.FServerId, expected, newId int) (bool, error) {
			n := casCalls.Add(1)
			attempt.Store(n)
			if n == 1 {
				// 1st CAS 는 WHERE last_lobbyd_id=10 으로 시도하지만 row 가 이미
				// 20으로 바뀌어 0-row → won=false.
				if expected != 10 {
					t.Errorf("attempt 1 expected=%d, want 10", expected)
				}
				return false, nil
			}
			// 2nd CAS: WHERE last_lobbyd_id=20 → match → won=true.
			if expected != 20 {
				t.Errorf("attempt 2 expected=%d, want 20", expected)
			}
			return true, nil
		},
	)

	prev, err := claimUserLobbydOwnership(testAccountId, testServerId, testMyNodeId)
	if err != nil {
		t.Fatalf("unexpected err: %v", err)
	}
	if prev != 20 {
		t.Errorf("prev=%d, want 20 (final successful CAS expected value)", prev)
	}
	if attempt.Load() != 2 {
		t.Errorf("total CAS attempts=%d, want 2", attempt.Load())
	}
}

func TestClaim_RetriesExhausted(t *testing.T) {
	// 모든 3 retry 가 won=false → claim 실패 + 명시적 에러 메시지.
	var casCalls atomic.Int32
	swapClaimFns(t,
		func(a cms.FAccountId, s cms.FServerId) (cms.FUserId, int, error) {
			return 1, 99, nil
		},
		func(a cms.FAccountId, s cms.FServerId, expected, newId int) (bool, error) {
			casCalls.Add(1)
			return false, nil
		},
	)

	_, err := claimUserLobbydOwnership(testAccountId, testServerId, testMyNodeId)
	if err == nil {
		t.Fatal("expected error after exhausting retries, got nil")
	}
	if !strings.Contains(err.Error(), "claim ownership failed") {
		t.Errorf("error message = %q, want substring 'claim ownership failed'", err.Error())
	}
	// maxClaimRetries=3 인 것을 hard-code 하지 않고 동작만 검증.
	if got := casCalls.Load(); got != 3 {
		t.Errorf("CAS calls=%d, want 3 (maxClaimRetries)", got)
	}
}

func TestClaim_GetStateError(t *testing.T) {
	// 첫 GetUserLoginState 가 에러 → 즉시 wrap 해서 반환 (CAS 호출 안 함).
	sentinel := errors.New("db connection lost")
	var casCalled bool
	swapClaimFns(t,
		func(a cms.FAccountId, s cms.FServerId) (cms.FUserId, int, error) {
			return 0, 0, sentinel
		},
		func(a cms.FAccountId, s cms.FServerId, expected, newId int) (bool, error) {
			casCalled = true
			return false, nil
		},
	)

	_, err := claimUserLobbydOwnership(testAccountId, testServerId, testMyNodeId)
	if err == nil {
		t.Fatal("expected error, got nil")
	}
	if !errors.Is(err, sentinel) {
		t.Errorf("err = %v, want it to wrap sentinel via %%w", err)
	}
	if !strings.Contains(err.Error(), "get user login state") {
		t.Errorf("error message = %q, want 'get user login state' context", err.Error())
	}
	if casCalled {
		t.Error("CAS should not have been called after GetState error")
	}
}

func TestClaim_CASError(t *testing.T) {
	// CAS 자체가 에러 (SQL 문제) → 즉시 wrap 해서 반환. retry 안 함 — 일시적
	// 경합 (won=false) 와 시스템 오류 (err != nil) 의 의미가 다르다.
	sentinel := errors.New("deadlock detected")
	var casCalls atomic.Int32
	swapClaimFns(t,
		func(a cms.FAccountId, s cms.FServerId) (cms.FUserId, int, error) {
			return 1, 0, nil
		},
		func(a cms.FAccountId, s cms.FServerId, expected, newId int) (bool, error) {
			casCalls.Add(1)
			return false, sentinel
		},
	)

	_, err := claimUserLobbydOwnership(testAccountId, testServerId, testMyNodeId)
	if err == nil {
		t.Fatal("expected error, got nil")
	}
	if !errors.Is(err, sentinel) {
		t.Errorf("err = %v, want it to wrap sentinel via %%w", err)
	}
	if !strings.Contains(err.Error(), "CAS claim") {
		t.Errorf("error message = %q, want 'CAS claim' context", err.Error())
	}
	if got := casCalls.Load(); got != 1 {
		t.Errorf("CAS calls=%d, want 1 (no retry on hard error)", got)
	}
}

// rollbackLobbydClaim — claimUserLobbydOwnership 의 대응 rollback (Codex #3
// follow-up). CAS WHERE-self predicate 가 concurrent reclaim 으로부터 새 owner
// 를 보호.

func TestRollbackLobbydClaim_StillOwner_ResetsToPrev(t *testing.T) {
	// 우리가 아직 owner (DB 의 last_lobbyd_id == myNodeId) → CAS 가 1-row UPDATE
	// → rolledBack=true. prev 가 0 이면 ownership 해제.
	var casCalls int
	var capExpected, capNew int
	swapClaimFns(t,
		nil,
		func(a cms.FAccountId, s cms.FServerId, expected, newId int) (bool, error) {
			casCalls++
			capExpected = expected
			capNew = newId
			return true, nil
		},
	)

	rolledBack, err := rollbackLobbydClaim(testAccountId, testServerId, testMyNodeId, 0)
	if err != nil {
		t.Fatalf("unexpected err: %v", err)
	}
	if !rolledBack {
		t.Error("rolledBack=false, want true (still owner)")
	}
	if casCalls != 1 {
		t.Errorf("CAS calls=%d, want 1", casCalls)
	}
	if capExpected != testMyNodeId {
		t.Errorf("CAS expected=%d, want myNodeId=%d (WHERE-self)", capExpected, testMyNodeId)
	}
	if capNew != 0 {
		t.Errorf("CAS new=%d, want 0 (prev was 0)", capNew)
	}
}

func TestRollbackLobbydClaim_ConcurrentReclaim_NoOp(t *testing.T) {
	// 다른 lobbyd 가 take-over → last_lobbyd_id != myNodeId → 0-row UPDATE → no-op.
	// 새 owner 의 ownership 안전.
	swapClaimFns(t,
		nil,
		func(a cms.FAccountId, s cms.FServerId, expected, newId int) (bool, error) {
			// 명시 검증: rollback CAS 의 expected 가 myNodeId 인지 — WHERE-self
			// predicate 가 잘못 prev 로 설정되면 다른 owner 의 row 를 덮어쓰는
			// 회귀가 가능.
			if expected != testMyNodeId {
				t.Errorf("CAS expected=%d, want myNodeId=%d", expected, testMyNodeId)
			}
			return false, nil
		},
	)

	rolledBack, err := rollbackLobbydClaim(testAccountId, testServerId, testMyNodeId, 42)
	if err != nil {
		t.Fatalf("unexpected err: %v", err)
	}
	if rolledBack {
		t.Error("rolledBack=true, want false (concurrent reclaim should no-op)")
	}
}

func TestRollbackLobbydClaim_CASError_Propagates(t *testing.T) {
	sentinel := errors.New("deadlock detected")
	swapClaimFns(t,
		nil,
		func(a cms.FAccountId, s cms.FServerId, expected, newId int) (bool, error) {
			return false, sentinel
		},
	)

	rolledBack, err := rollbackLobbydClaim(testAccountId, testServerId, testMyNodeId, 0)
	if !errors.Is(err, sentinel) {
		t.Errorf("err = %v, want sentinel", err)
	}
	if rolledBack {
		t.Error("rolledBack=true on err, want false")
	}
}

func TestRollbackLobbydClaim_MyNodeIdZero_Rejects(t *testing.T) {
	// myNodeId=0 호출은 부팅 안 된 노드 의미 — 명시 reject. CAS 호출되면 안 됨
	// (DB 의 last_lobbyd_id=0 인 row 를 잘못 매치할 수 있음).
	var casCalled bool
	swapClaimFns(t,
		nil,
		func(a cms.FAccountId, s cms.FServerId, expected, newId int) (bool, error) {
			casCalled = true
			return false, nil
		},
	)

	rolledBack, err := rollbackLobbydClaim(testAccountId, testServerId, 0, 5)
	if err == nil {
		t.Fatal("expected error for myNodeId=0, got nil")
	}
	if rolledBack {
		t.Error("rolledBack=true on reject, want false")
	}
	if casCalled {
		t.Error("CAS should not be called when myNodeId=0")
	}
}

func TestClaim_PassesAccountServerIdToWdb(t *testing.T) {
	// account/server id 가 caller → fnGetUserLoginState → fnCompareAndSwap 까지
	// 정확히 전달되는지 가드. row mismatch (다른 user 의 last_lobbyd_id 를 CAS)
	// 회귀를 방지.
	const wantAcc cms.FAccountId = 9999
	const wantSrv cms.FServerId = 77
	swapClaimFns(t,
		func(a cms.FAccountId, s cms.FServerId) (cms.FUserId, int, error) {
			if a != wantAcc {
				t.Errorf("GetState account=%d, want %d", a, wantAcc)
			}
			if s != wantSrv {
				t.Errorf("GetState server=%d, want %d", s, wantSrv)
			}
			return 1, 0, nil
		},
		func(a cms.FAccountId, s cms.FServerId, expected, newId int) (bool, error) {
			if a != wantAcc {
				t.Errorf("CAS account=%d, want %d", a, wantAcc)
			}
			if s != wantSrv {
				t.Errorf("CAS server=%d, want %d", s, wantSrv)
			}
			return true, nil
		},
	)

	if _, err := claimUserLobbydOwnership(wantAcc, wantSrv, testMyNodeId); err != nil {
		t.Fatalf("unexpected err: %v", err)
	}
}
