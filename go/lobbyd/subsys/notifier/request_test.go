package notifier

import (
	"database/sql"
	"encoding/json"
	"errors"
	"fs1/common/zapper"
	"os"
	"strings"
	"sync/atomic"
	"testing"

	"fs1/cms"
	"fs1/common/wredis"
	"fs1/proto/co"
)

func TestMain(m *testing.M) {
	// UnregisterUser 의 transient err 경로 (Step 3) 가 zapper.Error 호출. 기존
	// 테스트는 zapper path 를 우회하지만 신규 테스트가 명시적으로 진입 →
	// gIdGen 미초기화 nil deref 회피용 noop init.
	zapper.InitForTest()
	os.Exit(m.Run())
}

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

func TestUnregisterUser_SqlErrNoRows_SilentReturn(t *testing.T) {
	// sql.ErrNoRows — user row 자체 없음 (account 삭제 직후 등). transient 아닌
	// expected case 라 Error log 안 찍고 silent return nil. 다른 transient err 와
	// 격리 — 운영 환경에서 false-positive alert 회피.
	var requestCalled, clearCalled bool
	swapWdbWredis(t,
		nil, nil,
		func(a cms.FAccountId, s cms.FServerId) (int, error) {
			return 0, sql.ErrNoRows
		},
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
		t.Error("request should not be called on ErrNoRows")
	}
	if clearCalled {
		t.Error("ClearUserLastPushdId should not be called on ErrNoRows (no row to clear)")
	}
}

func TestUnregisterUser_TransientDbErr_BestEffortNil(t *testing.T) {
	// non-ErrNoRows DB err (connection / timeout / deadlock) — orphan 위험 신호.
	// 함수는 항상 nil 반환 (best-effort: logout 흐름 차단 회피). 구현이 transient
	// err 경로에서 Error log 격상하지만 return value 는 여전히 nil.
	// 회귀 가드: 미래에 누가 이 err 를 caller 에 propagate 하면 logout 이 막힘 →
	// 이 테스트가 catch.
	transientErr := errors.New("connection refused")
	swapWdbWredis(t,
		nil, nil,
		func(a cms.FAccountId, s cms.FServerId) (int, error) {
			return 0, transientErr
		},
		nil,
	)
	orig := request
	requestCalled := false
	request = func(addr, path string, packet any, handler func([]byte) error) error {
		requestCalled = true
		return nil
	}
	t.Cleanup(func() { request = orig })

	err := UnregisterUser(testAccId, testServerId, testSessionId)
	if err != nil {
		t.Errorf("err=%v, want nil (best-effort — orphan bounded by pushd idle timeout)", err)
	}
	if requestCalled {
		t.Error("request should be skipped when DB lookup fails")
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

// --- SendItemBroadcasting — Pub/Sub 전환 (D2-D6) ---

// swapPublish 가 wredis.Publish seam 교체 + 마지막 캡처 반환. 단위 테스트가
// Redis 없이 (channel, payload) 검증.
type capturedPublish struct {
	calls   int
	channel string
	payload string
}

func swapPublish(t *testing.T, returnErr error) *capturedPublish {
	t.Helper()
	cap := &capturedPublish{}
	orig := fnPublish
	fnPublish = func(channel, payload string) error {
		cap.calls++
		cap.channel = channel
		cap.payload = payload
		return returnErr
	}
	t.Cleanup(func() { fnPublish = orig })
	return cap
}

func TestSendItemBroadcasting_PublishesToSystemServerChannel(t *testing.T) {
	// listLive 가 호출되면 fail — Publish 전환 후 pickFirstLivePushd 의 ListLive
	// 경로는 더 이상 사용되지 않아야 한다.
	swapWdbWredis(t,
		nil,
		func(svc string) ([]wredis.FNodeInfo, error) {
			t.Errorf("ListLive must not be called after Publish transition (svc=%s)", svc)
			return nil, nil
		},
		nil, nil,
	)
	cap := swapPublish(t, nil)

	const serverId cms.FServerId = 7
	if err := SendItemBroadcasting("Alice", cms.FItemNo(123), 5, serverId); err != nil {
		t.Fatalf("unexpected err: %v", err)
	}
	if cap.calls != 1 {
		t.Errorf("fnPublish calls=%d, want 1", cap.calls)
	}
	if cap.channel != "system:server:7" {
		t.Errorf("channel=%q, want system:server:7", cap.channel)
	}
}

func TestSendItemBroadcasting_PayloadHasItemPrefixAndJsonBody(t *testing.T) {
	cap := swapPublish(t, nil)

	if err := SendItemBroadcasting("Bob", cms.FItemNo(42), 9, cms.FServerId(1)); err != nil {
		t.Fatalf("unexpected err: %v", err)
	}
	// payload format: "{SystemMsgType}:{json}" — RPC path 와 동일해야 pushd 가
	// onSystemMsg 와 dispatcher.routeSystem (BroadcastSystemMsg) 양쪽 해석 가능.
	prefix := cms.SystemMsgTypeItem.String() + ":"
	if !strings.HasPrefix(cap.payload, prefix) {
		t.Errorf("payload=%q does not start with prefix %q", cap.payload, prefix)
	}
	body := strings.TrimPrefix(cap.payload, prefix)
	var msg co.FSystemItemMsg
	if err := json.Unmarshal([]byte(body), &msg); err != nil {
		t.Fatalf("payload body not valid FSystemItemMsg JSON: %v\nbody=%q", err, body)
	}
	if msg.UserName != "Bob" || msg.ItemNo != cms.FItemNo(42) ||
		msg.ItemAmount != cms.FI64Id(9) || msg.ServerId != cms.FServerId(1) {
		t.Errorf("decoded msg = %+v, want UserName=Bob ItemNo=42 ItemAmount=9 ServerId=1", msg)
	}
}

func TestSendItemBroadcasting_PropagatesPublishError(t *testing.T) {
	sentinel := errors.New("redis offline")
	swapPublish(t, sentinel)

	err := SendItemBroadcasting("x", cms.FItemNo(1), 1, cms.FServerId(1))
	if !errors.Is(err, sentinel) {
		t.Errorf("err = %v, want sentinel %v", err, sentinel)
	}
}

func TestSendAssumeGuildMaster_PublishesToNotifyUserChannel(t *testing.T) {
	// D3 land 후 SendAssumeGuildMaster 가 RPC → Publish 전환됐는지 검증.
	// 채널 = `notify:user:{userId}` — pushd 의 routePersonal (BroadcastPersonalSystemMsg)
	// 가 받아서 해당 userId session 으로 fanout.
	swapWdbWredis(t,
		nil,
		func(svc string) ([]wredis.FNodeInfo, error) {
			t.Errorf("ListLive must not be called after Publish transition (svc=%s)", svc)
			return nil, nil
		},
		nil, nil,
	)
	cap := swapPublish(t, nil)

	const targetUserId cms.FUserId = 555
	if err := SendAssumeGuildMaster(targetUserId, cms.FUserId(100), "OldMaster"); err != nil {
		t.Fatalf("unexpected err: %v", err)
	}
	if cap.calls != 1 || cap.channel != "notify:user:555" {
		t.Errorf("fnPublish call = (calls=%d, channel=%q), want (1, notify:user:555)",
			cap.calls, cap.channel)
	}
	// payload prefix 검증 — pushd 의 onSystemMsg 와 동일 형식.
	prefix := cms.SystemMsgTypeAssumeGuildMaster.String() + ":"
	if !strings.HasPrefix(cap.payload, prefix) {
		t.Errorf("payload = %q, want prefix %q", cap.payload, prefix)
	}
}

func TestSendAssumeGuildMaster_PropagatesPublishError(t *testing.T) {
	sentinel := errors.New("redis offline")
	swapPublish(t, sentinel)

	err := SendAssumeGuildMaster(cms.FUserId(1), cms.FUserId(2), "x")
	if !errors.Is(err, sentinel) {
		t.Errorf("err = %v, want sentinel %v", err, sentinel)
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
