package user

import (
	"errors"
	"os"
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
