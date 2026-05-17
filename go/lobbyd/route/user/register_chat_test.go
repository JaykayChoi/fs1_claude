package user

import (
	"errors"
	"testing"

	"fs1/cms"
	"fs1/common/wredis"
	"fs1/lobbyd/subsys/notifier"
)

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
	// existing=3 + GetNodeInfo(pushd,3)=ok=false (dead) → ListLive 의 첫 entry.
	swapPickFns(t,
		func(a cms.FAccountId, s cms.FServerId) (int, error) { return 3, nil },
		func(svc string, nodeId int) (wredis.FNodeInfo, bool, error) {
			return wredis.FNodeInfo{}, false, nil
		},
		func(svc string) ([]wredis.FNodeInfo, error) {
			return []wredis.FNodeInfo{
				{NodeId: 7, Addr: "alt:1"},
				{NodeId: 8, Addr: "alt2:1"},
			}, nil
		},
	)

	got, err := pickPushdForUser(testPickAcc, testPickServerId)
	if err != nil {
		t.Fatalf("unexpected err: %v", err)
	}
	if got != 7 {
		t.Errorf("got=%d, want 7 (first live)", got)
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
