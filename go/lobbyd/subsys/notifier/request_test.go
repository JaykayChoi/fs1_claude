package notifier

import (
	"errors"
	"strings"
	"sync/atomic"
	"testing"

	"fs1/cms"
	"fs1/common/wredis"
	"fs1/proto/co"
)

// Phase G 의 notifier 라우팅 동작 단위 테스트.
//
// HTTP layer (request → doRequest) 는 var 로 swap 가능 — 실제 pushd 없이도
// "어느 addr 에 어떤 path/packet 으로 RPC 가 갔는지" 만 검증.
// wredis/wdb 호출은 fnXxx package var 로 swap.
//
// Phase J 통합 테스트는 실제 miniredis + 실 DB + 실 pushd 로 end-to-end 검증.

type capturedRequest struct {
	addr   string
	path   string
	packet any
}

// swapRequest replaces the package-level `request` and returns last-captured.
// t.Cleanup 으로 원본 복원 — 테스트 간 누설 방지.
func swapRequest(t *testing.T, returnErr error) *capturedRequest {
	t.Helper()
	captured := &capturedRequest{}
	orig := request
	request = func(addr, path string, packet any, handler func([]byte) error) error {
		captured.addr = addr
		captured.path = path
		captured.packet = packet
		return returnErr
	}
	t.Cleanup(func() { request = orig })
	return captured
}

// swapRequestSequence replaces request with a sequence of return values —
// CheckForbiddenName 의 retry 동작 검증용.
func swapRequestSequence(t *testing.T, errs []error) (*atomic.Int32, *[]capturedRequest) {
	t.Helper()
	var calls atomic.Int32
	all := make([]capturedRequest, 0, len(errs))
	orig := request
	request = func(addr, path string, packet any, handler func([]byte) error) error {
		n := calls.Add(1)
		all = append(all, capturedRequest{addr: addr, path: path, packet: packet})
		if int(n) > len(errs) {
			return nil
		}
		return errs[n-1]
	}
	t.Cleanup(func() { request = orig })
	return &calls, &all
}

func swapWdbWredis(t *testing.T,
	getNodeInfo func(string, int) (wredis.FNodeInfo, bool, error),
	listLive func(string) ([]wredis.FNodeInfo, error),
	getUserLastPushdId func(cms.FAccountId, cms.FServerId) (int, error),
	clearUserLastPushdIdIfOwner func(cms.FAccountId, cms.FServerId, int) (bool, error),
) {
	t.Helper()
	origGni := fnGetNodeInfo
	origLl := fnListLive
	origGet := fnGetUserLastPushdId
	origClear := fnClearUserLastPushdIdIfOwner
	if getNodeInfo != nil {
		fnGetNodeInfo = getNodeInfo
	}
	if listLive != nil {
		fnListLive = listLive
	}
	if getUserLastPushdId != nil {
		fnGetUserLastPushdId = getUserLastPushdId
	}
	if clearUserLastPushdIdIfOwner != nil {
		fnClearUserLastPushdIdIfOwner = clearUserLastPushdIdIfOwner
	}
	t.Cleanup(func() {
		fnGetNodeInfo = origGni
		fnListLive = origLl
		fnGetUserLastPushdId = origGet
		fnClearUserLastPushdIdIfOwner = origClear
	})
}

const (
	testUserId      cms.FUserId    = 100
	testAccId       cms.FAccountId = 200
	testServerId    cms.FServerId  = 1
	testSessionId   uint64         = 555
	testPushdNodeId                = 9
)

var testRegServer = co.FRegServer{ServerId: testServerId}

func TestRegisterUser_ResolvesAddrAndPostsRegisterPath(t *testing.T) {
	swapWdbWredis(t,
		func(svc string, nodeId int) (wredis.FNodeInfo, bool, error) {
			if svc != wredis.ServiceTypePushdNotify || nodeId != testPushdNodeId {
				t.Errorf("GetNodeInfo(%q,%d), want (%s,%d)", svc, nodeId,
					wredis.ServiceTypePushdNotify, testPushdNodeId)
			}
			return wredis.FNodeInfo{NodeId: nodeId, Addr: "10.0.1.5:9022"}, true, nil
		},
		nil, nil, nil,
	)
	cap := swapRequest(t, nil)

	err := RegisterUser(testUserId, "Alice", testSessionId, &testRegServer, cms.GuildIdInvalid, testPushdNodeId)
	if err != nil {
		t.Fatalf("unexpected err: %v", err)
	}
	if cap.addr != "10.0.1.5:9022" {
		t.Errorf("addr=%q, want 10.0.1.5:9022", cap.addr)
	}
	if cap.path != "/register" {
		t.Errorf("path=%q, want /register", cap.path)
	}
}

func TestRegisterUser_ErrPushdUnavailable_WhenNodeIdUnknown(t *testing.T) {
	swapWdbWredis(t,
		func(svc string, nodeId int) (wredis.FNodeInfo, bool, error) {
			return wredis.FNodeInfo{}, false, nil
		},
		nil, nil, nil,
	)
	var requestCalled bool
	orig := request
	request = func(addr, path string, packet any, handler func([]byte) error) error {
		requestCalled = true
		return nil
	}
	t.Cleanup(func() { request = orig })

	err := RegisterUser(testUserId, "x", testSessionId, &testRegServer, cms.GuildIdInvalid, testPushdNodeId)
	if err == nil {
		t.Fatal("expected ErrPushdUnavailable, got nil")
	}
	if !errors.Is(err, ErrPushdUnavailable) {
		t.Errorf("err = %v, want wrapping ErrPushdUnavailable", err)
	}
	if requestCalled {
		t.Error("request should not be called when addr unresolvable")
	}
}

func TestUnregisterUser_NoOpWhenLastPushdIdZero(t *testing.T) {
	var requestCalled, clearCalled bool
	swapWdbWredis(t,
		nil, nil,
		func(a cms.FAccountId, s cms.FServerId) (int, error) { return 0, nil },
		func(a cms.FAccountId, s cms.FServerId, expected int) (bool, error) {
			clearCalled = true
			return false, nil
		},
	)
	orig := request
	request = func(addr, path string, packet any, handler func([]byte) error) error {
		requestCalled = true
		return nil
	}
	t.Cleanup(func() { request = orig })

	if err := UnregisterUser(testAccId, testServerId, testSessionId); err != nil {
		t.Fatalf("unexpected err: %v", err)
	}
	if requestCalled {
		t.Error("request should not be called when pushdNodeId=0")
	}
	if clearCalled {
		t.Error("ClearUserLastPushdId should not be called when nothing to clear")
	}
}

func TestUnregisterUser_ClearsDBWhenAddrUnresolvable(t *testing.T) {
	var clearCalled bool
	var clearExpected int
	swapWdbWredis(t,
		func(svc string, nodeId int) (wredis.FNodeInfo, bool, error) {
			return wredis.FNodeInfo{}, false, nil // dead node
		},
		nil,
		func(a cms.FAccountId, s cms.FServerId) (int, error) { return testPushdNodeId, nil },
		func(a cms.FAccountId, s cms.FServerId, expected int) (bool, error) {
			clearCalled = true
			clearExpected = expected
			return true, nil
		},
	)
	var requestCalled bool
	orig := request
	request = func(addr, path string, packet any, handler func([]byte) error) error {
		requestCalled = true
		return nil
	}
	t.Cleanup(func() { request = orig })

	if err := UnregisterUser(testAccId, testServerId, testSessionId); err != nil {
		t.Errorf("err=%v, want nil (best-effort)", err)
	}
	if requestCalled {
		t.Error("request should be skipped when addr unresolvable")
	}
	if !clearCalled {
		t.Error("ClearUserLastPushdIdIfOwner should be best-effort called to release stale DB row")
	}
	if clearExpected != testPushdNodeId {
		t.Errorf("clear expected nodeId=%d, want %d (CAS WHERE-self)", clearExpected, testPushdNodeId)
	}
}

func TestUnregisterUser_HappyPath_RPCThenDBClear(t *testing.T) {
	var clearCalls int
	var clearExpected int
	swapWdbWredis(t,
		func(svc string, nodeId int) (wredis.FNodeInfo, bool, error) {
			return wredis.FNodeInfo{NodeId: nodeId, Addr: "10.0.2.3:9022"}, true, nil
		},
		nil,
		func(a cms.FAccountId, s cms.FServerId) (int, error) { return testPushdNodeId, nil },
		func(a cms.FAccountId, s cms.FServerId, expected int) (bool, error) {
			clearCalls++
			clearExpected = expected
			return true, nil
		},
	)
	cap := swapRequest(t, nil)

	if err := UnregisterUser(testAccId, testServerId, testSessionId); err != nil {
		t.Fatalf("unexpected err: %v", err)
	}
	if cap.path != "/unregister" {
		t.Errorf("path=%q, want /unregister", cap.path)
	}
	if cap.addr != "10.0.2.3:9022" {
		t.Errorf("addr=%q, want 10.0.2.3:9022", cap.addr)
	}
	if clearCalls != 1 {
		t.Errorf("ClearUserLastPushdIdIfOwner calls=%d, want 1", clearCalls)
	}
	if clearExpected != testPushdNodeId {
		t.Errorf("clear expected nodeId=%d, want %d (CAS WHERE-self)", clearExpected, testPushdNodeId)
	}
}

func TestUnregisterUser_DoesNotClearDB_WhenRPCFails(t *testing.T) {
	// RPC 실패 → DB 는 그대로 두고 caller 가 retry / 운영 모니터링.
	// realmd 가 노드 evict 시 일괄 정리하므로 안전.
	var clearCalls int
	swapWdbWredis(t,
		func(svc string, nodeId int) (wredis.FNodeInfo, bool, error) {
			return wredis.FNodeInfo{NodeId: nodeId, Addr: "10.0.2.3:9022"}, true, nil
		},
		nil,
		func(a cms.FAccountId, s cms.FServerId) (int, error) { return testPushdNodeId, nil },
		func(a cms.FAccountId, s cms.FServerId, expected int) (bool, error) {
			clearCalls++
			return true, nil
		},
	)
	swapRequest(t, errors.New("pushd down"))

	err := UnregisterUser(testAccId, testServerId, testSessionId)
	if err == nil {
		t.Fatal("expected error, got nil")
	}
	if clearCalls != 0 {
		t.Errorf("ClearUserLastPushdId calls=%d, want 0 (preserve DB for retry)", clearCalls)
	}
}

func TestUnregisterUserDirect_CallsRequestWithoutDBLookup(t *testing.T) {
	// Direct 는 DB lookup 우회 — fnGetUserLastPushdId 호출되면 fail.
	var dbLookupCalled bool
	swapWdbWredis(t,
		func(svc string, nodeId int) (wredis.FNodeInfo, bool, error) {
			return wredis.FNodeInfo{NodeId: nodeId, Addr: "10.0.3.4:9022"}, true, nil
		},
		nil,
		func(a cms.FAccountId, s cms.FServerId) (int, error) {
			dbLookupCalled = true
			return 0, nil
		},
		nil,
	)
	cap := swapRequest(t, nil)

	if err := UnregisterUserDirect(testPushdNodeId, testSessionId); err != nil {
		t.Fatalf("unexpected err: %v", err)
	}
	if dbLookupCalled {
		t.Error("UnregisterUserDirect must NOT touch DB (caller=G2 compensation)")
	}
	if cap.addr != "10.0.3.4:9022" {
		t.Errorf("addr=%q, want 10.0.3.4:9022", cap.addr)
	}
	if cap.path != "/unregister" {
		t.Errorf("path=%q, want /unregister", cap.path)
	}
}

func TestUnregisterUserDirect_ErrPushdUnavailable(t *testing.T) {
	swapWdbWredis(t,
		func(svc string, nodeId int) (wredis.FNodeInfo, bool, error) {
			return wredis.FNodeInfo{}, false, nil
		},
		nil, nil, nil,
	)

	err := UnregisterUserDirect(testPushdNodeId, testSessionId)
	if !errors.Is(err, ErrPushdUnavailable) {
		t.Errorf("err = %v, want wrapping ErrPushdUnavailable", err)
	}
}

func TestCheckForbiddenName_EmptyRegistry(t *testing.T) {
	swapWdbWredis(t,
		nil,
		func(svc string) ([]wredis.FNodeInfo, error) { return nil, nil },
		nil, nil,
	)
	err := CheckForbiddenName("any")
	if !errors.Is(err, ErrNoPushdAvailable) {
		t.Errorf("err = %v, want ErrNoPushdAvailable", err)
	}
}

func TestCheckForbiddenName_RetriesOnFirstFailure(t *testing.T) {
	// 두 개 live pushd. 첫 시도는 fail → 두 번째로 retry → 성공.
	swapWdbWredis(t,
		nil,
		func(svc string) ([]wredis.FNodeInfo, error) {
			return []wredis.FNodeInfo{
				{NodeId: 1, Addr: "host1:9022"},
				{NodeId: 2, Addr: "host2:9022"},
			}, nil
		},
		nil, nil,
	)
	calls, all := swapRequestSequence(t, []error{errors.New("pushd1 down"), nil})

	if err := CheckForbiddenName("bad"); err != nil {
		t.Fatalf("unexpected err after retry: %v", err)
	}
	if got := calls.Load(); got != 2 {
		t.Errorf("request calls=%d, want 2 (one retry)", got)
	}
	// 두 호출의 addr 이 각각 host1, host2.
	if (*all)[0].addr != "host1:9022" || (*all)[1].addr != "host2:9022" {
		t.Errorf("retry order = [%s, %s], want [host1, host2]", (*all)[0].addr, (*all)[1].addr)
	}
}

func TestCheckForbiddenName_DoesNotRetryOnForbiddenError(t *testing.T) {
	// GErrForbiddenName 은 "검증이 정상적으로 실패" 의미라 retry 하면 안 됨.
	swapWdbWredis(t,
		nil,
		func(svc string) ([]wredis.FNodeInfo, error) {
			return []wredis.FNodeInfo{
				{NodeId: 1, Addr: "host1:9022"},
				{NodeId: 2, Addr: "host2:9022"},
			}, nil
		},
		nil, nil,
	)
	calls, _ := swapRequestSequence(t, []error{GErrForbiddenName})

	err := CheckForbiddenName("forbidden")
	if !errors.Is(err, GErrForbiddenName) {
		t.Errorf("err = %v, want GErrForbiddenName", err)
	}
	if got := calls.Load(); got != 1 {
		t.Errorf("request calls=%d, want 1 (no retry on forbidden)", got)
	}
}

func TestPickFirstLivePushd_ReturnsErrNoPushdAvailable_OnEmpty(t *testing.T) {
	swapWdbWredis(t,
		nil,
		func(svc string) ([]wredis.FNodeInfo, error) { return nil, nil },
		nil, nil,
	)
	_, _, err := pickFirstLivePushd()
	if !errors.Is(err, ErrNoPushdAvailable) {
		t.Errorf("err = %v, want ErrNoPushdAvailable", err)
	}
}

func TestPickFirstLivePushd_WrapsListLiveError(t *testing.T) {
	sentinel := errors.New("redis offline")
	swapWdbWredis(t,
		nil,
		func(svc string) ([]wredis.FNodeInfo, error) { return nil, sentinel },
		nil, nil,
	)
	_, _, err := pickFirstLivePushd()
	if !errors.Is(err, sentinel) {
		t.Errorf("err = %v, want wrapping sentinel", err)
	}
	if !strings.Contains(err.Error(), "ListLive pushd") {
		t.Errorf("err = %q, want 'ListLive pushd' context", err.Error())
	}
}
