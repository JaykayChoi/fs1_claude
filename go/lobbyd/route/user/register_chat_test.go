package user

import (
	"errors"
	"os"
	"sync/atomic"
	"testing"

	"fs1/cms"
	"fs1/common/wredis"
	"fs1/common/zapper"
	"fs1/lobbyd/subsys/notifier"
)

func TestMain(m *testing.M) {
	// resolveChatUrl 의 err path 가 zapper.Warn 호출 — globals 안 깨지게 noop init.
	zapper.InitForTest()
	os.Exit(m.Run())
}

// pickPushdForUser 의 선택 로직 단위 테스트.
//
//	정책:
//	  1. existing last_pushd_id 가 fresh live → 재사용
//	  2. existing 가 0/dead → ListLive 의 첫 entry
//	  3. ListLive 가 비어있음 → ErrNoPushdAvailable
//
// 통합 테스트 (Phase J) 는 실제 wredis/wdb 로 sticky 동작 + dead-node fallback
// 시나리오를 end-to-end 검증.

func swapPickFns(t *testing.T,
	getLast func(cms.FAccountId, cms.FServerId) (int, error),
	getNodeInfo func(string, int) (wredis.FNodeInfo, bool, error),
	listLive func(string) ([]wredis.FNodeInfo, error),
) {
	t.Helper()
	origGet := fnGetUserLastPushdIdForPick
	origGni := fnGetNodeInfoForPick
	origLl := fnListLiveForPick
	if getLast != nil {
		fnGetUserLastPushdIdForPick = getLast
	}
	if getNodeInfo != nil {
		fnGetNodeInfoForPick = getNodeInfo
	}
	if listLive != nil {
		fnListLiveForPick = listLive
	}
	t.Cleanup(func() {
		fnGetUserLastPushdIdForPick = origGet
		fnGetNodeInfoForPick = origGni
		fnListLiveForPick = origLl
	})
}

const (
	testPickAcc      cms.FAccountId = 100
	testPickServerId cms.FServerId  = 1
)

func TestPickPushdForUser_StickyReuseFreshExisting(t *testing.T) {
	// existing=3 + GetNodeInfo(pushd,3)=ok → 3 반환 (sticky).
	var listLiveCalled bool
	swapPickFns(t,
		func(a cms.FAccountId, s cms.FServerId) (int, error) { return 3, nil },
		func(svc string, nodeId int) (wredis.FNodeInfo, bool, error) {
			if svc != "pushd" || nodeId != 3 {
				t.Errorf("GetNodeInfo(%q,%d), want (pushd,3)", svc, nodeId)
			}
			return wredis.FNodeInfo{NodeId: 3, Addr: "h:1"}, true, nil
		},
		func(svc string) ([]wredis.FNodeInfo, error) {
			listLiveCalled = true
			return nil, nil
		},
	)

	got, err := pickPushdForUser(testPickAcc, testPickServerId)
	if err != nil {
		t.Fatalf("unexpected err: %v", err)
	}
	if got != 3 {
		t.Errorf("got=%d, want 3 (sticky)", got)
	}
	if listLiveCalled {
		t.Error("ListLive should be skipped when sticky reuse hits")
	}
}

func TestPickPushdForUser_FallbackWhenExistingIsDead(t *testing.T) {
	// existing=3 + GetNodeInfo(pushd,3)=ok=false (dead) → live list 에서 P2C.
	// 두 노드의 Ccu 가 다르고 intn deterministic 이므로 lower-ccu (NodeId 8) 선택.
	swapPickFns(t,
		func(a cms.FAccountId, s cms.FServerId) (int, error) { return 3, nil },
		func(svc string, nodeId int) (wredis.FNodeInfo, bool, error) {
			return wredis.FNodeInfo{}, false, nil
		},
		func(svc string) ([]wredis.FNodeInfo, error) {
			return []wredis.FNodeInfo{
				{NodeId: 7, Addr: "alt:1", Ccu: 100},
				{NodeId: 8, Addr: "alt2:1", Ccu: 30},
			}, nil
		},
	)
	origIntn := fnP2CIntnForPick
	fnP2CIntnForPick = func(n int) int { return 0 } // i=0, j 보정→1 — 둘 다 sample
	t.Cleanup(func() { fnP2CIntnForPick = origIntn })

	got, err := pickPushdForUser(testPickAcc, testPickServerId)
	if err != nil {
		t.Fatalf("unexpected err: %v", err)
	}
	if got != 8 {
		t.Errorf("got=%d, want 8 (P2C must pick lower-ccu=30 node)", got)
	}
}

func TestPickPushdForUser_FreshPickWhenNoExisting(t *testing.T) {
	// existing=0 → 바로 ListLive 의 첫 entry.
	var getNodeInfoCalls int
	swapPickFns(t,
		func(a cms.FAccountId, s cms.FServerId) (int, error) { return 0, nil },
		func(svc string, nodeId int) (wredis.FNodeInfo, bool, error) {
			getNodeInfoCalls++
			return wredis.FNodeInfo{}, false, nil
		},
		func(svc string) ([]wredis.FNodeInfo, error) {
			return []wredis.FNodeInfo{{NodeId: 5, Addr: "fresh:1"}}, nil
		},
	)

	got, err := pickPushdForUser(testPickAcc, testPickServerId)
	if err != nil {
		t.Fatalf("unexpected err: %v", err)
	}
	if got != 5 {
		t.Errorf("got=%d, want 5", got)
	}
	if getNodeInfoCalls != 0 {
		t.Errorf("GetNodeInfo calls=%d, want 0 (existing=0 skips check)", getNodeInfoCalls)
	}
}

func TestPickPushdForUser_NoPushdAvailable(t *testing.T) {
	// existing=0 + ListLive 빈 결과 → ErrNoPushdAvailable.
	swapPickFns(t,
		func(a cms.FAccountId, s cms.FServerId) (int, error) { return 0, nil },
		nil,
		func(svc string) ([]wredis.FNodeInfo, error) { return nil, nil },
	)

	_, err := pickPushdForUser(testPickAcc, testPickServerId)
	if !errors.Is(err, notifier.ErrNoPushdAvailable) {
		t.Errorf("err = %v, want ErrNoPushdAvailable", err)
	}
}

// resolveChatUrl (AC #25 step 6) — pushdNodeId → client-facing chat URL.
//
// 정책:
//   - nodeId == 0 → 빈 문자열 (pickPushdForUser 자체가 0 반환 안 하지만 방어)
//   - GetNodeInfo ok=false (dead/missing) → 빈 문자열
//   - 정상 → "http://" + info.Addr
//
// service type 은 "pushd" (chat addr). notifier 의 "pushd-notify" 와 분리됨.

func TestResolveChatUrl_NodeIdZero_ReturnsEmpty(t *testing.T) {
	var called bool
	swapPickFns(t, nil,
		func(svc string, nodeId int) (wredis.FNodeInfo, bool, error) {
			called = true
			return wredis.FNodeInfo{}, true, nil
		},
		nil,
	)
	if got := resolveChatUrl(0); got != "" {
		t.Errorf("got %q, want \"\" for nodeId=0", got)
	}
	if called {
		t.Error("GetNodeInfo should be skipped for nodeId=0")
	}
}

func TestResolveChatUrl_LiveNode_ReturnsHttpUrl(t *testing.T) {
	swapPickFns(t, nil,
		func(svc string, nodeId int) (wredis.FNodeInfo, bool, error) {
			if svc != wredis.ServiceTypePushd {
				t.Errorf("svc=%q, want %q (chat service type, not pushd-notify)",
					svc, wredis.ServiceTypePushd)
			}
			if nodeId != 7 {
				t.Errorf("nodeId=%d, want 7", nodeId)
			}
			return wredis.FNodeInfo{NodeId: 7, Addr: "chat-host:9022"}, true, nil
		},
		nil,
	)
	got := resolveChatUrl(7)
	want := "http://chat-host:9022"
	if got != want {
		t.Errorf("got %q, want %q", got, want)
	}
}

func TestResolveChatUrl_DeadNode_ReturnsEmpty(t *testing.T) {
	swapPickFns(t, nil,
		func(svc string, nodeId int) (wredis.FNodeInfo, bool, error) {
			return wredis.FNodeInfo{}, false, nil
		},
		nil,
	)
	if got := resolveChatUrl(7); got != "" {
		t.Errorf("got %q, want \"\" for dead node", got)
	}
}

func TestResolveChatUrl_GetNodeInfoError_ReturnsEmpty(t *testing.T) {
	swapPickFns(t, nil,
		func(svc string, nodeId int) (wredis.FNodeInfo, bool, error) {
			return wredis.FNodeInfo{}, false, errors.New("redis offline")
		},
		nil,
	)
	if got := resolveChatUrl(7); got != "" {
		t.Errorf("got %q, want \"\" on GetNodeInfo error", got)
	}
}

func TestPickPushdForUser_DBErrorFallsThroughToListLive(t *testing.T) {
	// GetUserLastPushdId err 는 "등록 없음" 으로 대접 (sql.ErrNoRows 등 expected
	// case). 그 다음 단계 ListLive 가 정상이면 pick 성공.
	swapPickFns(t,
		func(a cms.FAccountId, s cms.FServerId) (int, error) {
			return 0, errors.New("no row")
		},
		nil,
		func(svc string) ([]wredis.FNodeInfo, error) {
			return []wredis.FNodeInfo{{NodeId: 11, Addr: "fallback:1"}}, nil
		},
	)

	got, err := pickPushdForUser(testPickAcc, testPickServerId)
	if err != nil {
		t.Fatalf("unexpected err: %v", err)
	}
	if got != 11 {
		t.Errorf("got=%d, want 11 (fallback to ListLive)", got)
	}
}

func TestRollbackPushdWithRetry_FirstFailSecondSuccess(t *testing.T) {
	// 첫 호출 fail, 두 번째 호출 success → 정확히 2회 호출됐는지 + backoff 작동.
	// backoff 를 0 으로 단축해 테스트 latency 회피.
	var calls atomic.Int32
	origFn := fnUnregisterUserDirect
	fnUnregisterUserDirect = func(pushdNodeId int, sessionId uint64) error {
		n := calls.Add(1)
		if n == 1 {
			return errors.New("transient blip")
		}
		return nil
	}
	t.Cleanup(func() { fnUnregisterUserDirect = origFn })

	origBackoff := fnRollbackBackoff
	fnRollbackBackoff = 0
	t.Cleanup(func() { fnRollbackBackoff = origBackoff })

	rollbackPushdWithRetry(7, 1234)

	if got := calls.Load(); got != 2 {
		t.Errorf("UnregisterUserDirect calls=%d, want 2 (retry once after first fail)", got)
	}
}

func TestRollbackPushdWithRetry_BothFail_BoundedAttempts(t *testing.T) {
	// 두 번 다 fail → 정확히 2회 호출 (무한 retry 회피). caller 가 orphan 을 idle
	// timeout 으로 정리.
	var calls atomic.Int32
	origFn := fnUnregisterUserDirect
	fnUnregisterUserDirect = func(pushdNodeId int, sessionId uint64) error {
		calls.Add(1)
		return errors.New("persistent failure")
	}
	t.Cleanup(func() { fnUnregisterUserDirect = origFn })

	origBackoff := fnRollbackBackoff
	fnRollbackBackoff = 0
	t.Cleanup(func() { fnRollbackBackoff = origBackoff })

	rollbackPushdWithRetry(7, 1234)

	if got := calls.Load(); got != 2 {
		t.Errorf("UnregisterUserDirect calls=%d, want exactly 2 (no infinite retry)", got)
	}
}

func TestRollbackPushdWithRetry_FirstSuccess_NoRetry(t *testing.T) {
	// 첫 호출이 성공하면 더 이상 호출 안 함.
	var calls atomic.Int32
	origFn := fnUnregisterUserDirect
	fnUnregisterUserDirect = func(pushdNodeId int, sessionId uint64) error {
		calls.Add(1)
		return nil
	}
	t.Cleanup(func() { fnUnregisterUserDirect = origFn })

	rollbackPushdWithRetry(7, 1234)

	if got := calls.Load(); got != 1 {
		t.Errorf("UnregisterUserDirect calls=%d, want 1 (first success — no retry)", got)
	}
}

func TestPickPushdForUser_GetNodeInfoTransientErr_StickyFailSafeAsAlive(t *testing.T) {
	// existing=42, GetNodeInfo 가 transient err (Redis blip). fail-safe-as-alive
	// 정책 — sticky 노드 유지 (existingId 반환). err 무시 + ok=false 경로로 빠지면
	// healthy node 에서 의도치 않게 migrate 되는 회귀 (consistency w/ wredis.IsLive).
	var listLiveCalled bool
	swapPickFns(t,
		func(a cms.FAccountId, s cms.FServerId) (int, error) { return 42, nil },
		func(svc string, nodeId int) (wredis.FNodeInfo, bool, error) {
			return wredis.FNodeInfo{}, false, errors.New("redis transient")
		},
		func(svc string) ([]wredis.FNodeInfo, error) {
			listLiveCalled = true
			return []wredis.FNodeInfo{{NodeId: 99, Addr: "other:1"}}, nil
		},
	)

	got, err := pickPushdForUser(testPickAcc, testPickServerId)
	if err != nil {
		t.Fatalf("unexpected err: %v", err)
	}
	if got != 42 {
		t.Errorf("got=%d, want 42 (sticky on transient — fail-safe-as-alive)", got)
	}
	if listLiveCalled {
		t.Error("ListLive should NOT be called when sticky-on-transient — would migrate from healthy")
	}
}
