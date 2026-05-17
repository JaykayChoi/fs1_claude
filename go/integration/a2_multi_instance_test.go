//go:build integration

package integration

import (
	"fmt"
	"sort"
	"testing"
	"time"

	"fs1/common/wredis"
	"fs1/integration/harness"
)

// TestA2_MultiInstanceRegistration — A2 시나리오.
//
// 검증 invariant:
//   - 3 lobbyd 가 서로 다른 sqflake.nodeId (1/2/3) 로 boot 후 각자 wredis 에
//     `live:lobbyd:{N}` entry 등록
//   - 2 pushd 가 sqflake.nodeId (10/11) 로 boot 후 각자 `live:pushd:{N}` +
//     `live:pushd-notify:{N}` 양쪽 service type 으로 등록 (dual registration)
//   - `wredis.ListLive("lobbyd")` 가 3 entries 반환, `ListLive("pushd")` /
//     `ListLive("pushd-notify")` 가 각 2 entries
//   - 모든 entry 의 `LastHeartbeat` 이 RegistryTTL 안 (= 모두 alive)
//   - 노드 nodeId 가 spawn 시 부여한 값과 일치 (등록 자체가 올바르게 nodeId
//     scoped — 한 process 가 다른 process 의 슬롯을 덮어쓰지 않음)
//
// gateawayd 는 본 시나리오에서도 제외 (A1 와 동일 사유). 본 검증은 등록 layer
// 만 — P2C selection / 봇 routing 은 후속 B1.
//
// pushd nodeId 는 lobbyd 와 다른 영역 (10/11) 사용 — sqflake nodeId 가 service
// type 무관하게 같은 공간을 공유한다고 가정하지 말 것. 운영에서는 lobbyd 가
// 1..9, pushd 가 10..19 식으로 분리 운영 가능 — 본 test 가 그 분리를 가정.
func TestA2_MultiInstanceRegistration(t *testing.T) {
	h := harness.New(t)
	defer h.Teardown()

	bins := h.Binaries()

	// realmd 는 본 시나리오 직접 검증 대상 아니지만 sanity 차원으로 boot —
	// 미래 cleanup 동작 확인 시 재사용.
	realmdPort := harness.NextPort()
	h.Spawn("realmd", bins.Realmd,
		[]string{fmt.Sprintf("RM_ADMIN_BINDADDR=:%d", realmdPort)},
		fmt.Sprintf("http://127.0.0.1:%d/readyz", realmdPort),
		15*time.Second,
	)

	// 3 lobbyd. 각 sqflake.nodeId 다름 → wredis key (live:lobbyd:{N}) 도 다름.
	lobbydNodeIds := []int{1, 2, 3}
	for _, nodeId := range lobbydNodeIds {
		port := harness.NextPort()
		h.Spawn(fmt.Sprintf("lobbyd-%d", nodeId), bins.Lobbyd,
			[]string{
				fmt.Sprintf("LD_USER_BINDADDR=:%d", port),
				fmt.Sprintf("LD_SQFLAKE_NODEID=%d", nodeId),
			},
			fmt.Sprintf("http://127.0.0.1:%d/health", port),
			20*time.Second,
		)
	}

	// 2 pushd. nodeId 10/11 (lobbyd 의 1/2/3 와 충돌 회피).
	pushdNodeIds := []int{10, 11}
	for _, nodeId := range pushdNodeIds {
		chatPort := harness.NextPort()
		notiPort := harness.NextPort()
		prefPort := harness.NextPort()
		h.Spawn(fmt.Sprintf("pushd-%d", nodeId), bins.Pushd,
			[]string{
				fmt.Sprintf("PD_CHAT_BINDADDR=:%d", chatPort),
				fmt.Sprintf("PD_NOTIFY_BINDADDR=:%d", notiPort),
				fmt.Sprintf("PD_PREFERENCE_BINDADDR=:%d", prefPort),
				fmt.Sprintf("PD_SQFLAKE_NODEID=%d", nodeId),
			},
			fmt.Sprintf("http://127.0.0.1:%d/health", chatPort),
			15*time.Second,
		)
	}

	// test process 가 wredis 에 직접 query 해 자식들의 등록을 확인. config 는
	// harness prereq 가 검증한 dev Redis (localhost:6379).
	if err := wredis.Init(&wredis.FConfig{Addr: "localhost:6379"}); err != nil {
		t.Fatalf("wredis.Init: %v", err)
	}
	defer wredis.Close()

	// 자식들이 boot 직후 register 하지만 heartbeat 1 cycle 정도 여유 — registry
	// 에 reflect 되는 데 약간의 지연 가능. polling 으로 안정성 확보.
	assertEventually(t, 5*time.Second, "lobbyd nodes register", func() error {
		return assertServiceNodes("lobbyd", lobbydNodeIds)
	})
	assertEventually(t, 5*time.Second, "pushd nodes register", func() error {
		return assertServiceNodes("pushd", pushdNodeIds)
	})
	assertEventually(t, 5*time.Second, "pushd-notify nodes register", func() error {
		return assertServiceNodes("pushd-notify", pushdNodeIds)
	})

	t.Logf("A2: 3 lobbyd + 2 pushd dual-registered (pushd + pushd-notify) — all fresh")
}

// assertServiceNodes 는 wredis.ListLive 가 정확히 want nodeId 집합을 반환하고
// 모두 fresh (LastHeartbeat 가 RegistryTTL 안) 임을 검증.
func assertServiceNodes(serviceType string, wantNodeIds []int) error {
	nodes, err := wredis.ListLive(serviceType)
	if err != nil {
		return fmt.Errorf("ListLive(%s): %w", serviceType, err)
	}
	if len(nodes) != len(wantNodeIds) {
		return fmt.Errorf("ListLive(%s) count = %d, want %d (entries: %+v)",
			serviceType, len(nodes), len(wantNodeIds), nodeIdsOf(nodes))
	}
	gotIds := nodeIdsOf(nodes)
	want := append([]int(nil), wantNodeIds...)
	sort.Ints(gotIds)
	sort.Ints(want)
	for i := range want {
		if gotIds[i] != want[i] {
			return fmt.Errorf("ListLive(%s) nodeIds = %v, want %v", serviceType, gotIds, want)
		}
	}
	now := time.Now().Unix()
	for _, n := range nodes {
		age := now - n.LastHeartbeat
		if age > int64(wredis.RegistryTTL.Seconds()) {
			return fmt.Errorf("ListLive(%s) nodeId=%d stale: heartbeat age=%ds > TTL=%v",
				serviceType, n.NodeId, age, wredis.RegistryTTL)
		}
	}
	return nil
}

func nodeIdsOf(nodes []wredis.FNodeInfo) []int {
	out := make([]int, len(nodes))
	for i, n := range nodes {
		out[i] = n.NodeId
	}
	return out
}

// assertEventually 는 check 가 nil 을 반환할 때까지 timeout 내 polling. 마지막
// 에러 메시지를 t.Fatalf 로 노출.
//
// 시작 즉시 deadline 을 지나간 edge case (GC stall 등) 에서도 정확한 메시지가
// 나오도록 첫 check 는 항상 실행 — lastErr=nil 인 채로 fatal 떨어지는 일 없음.
func assertEventually(t *testing.T, timeout time.Duration, label string, check func() error) {
	t.Helper()
	deadline := time.Now().Add(timeout)
	lastErr := check()
	if lastErr == nil {
		return
	}
	for time.Now().Before(deadline) {
		time.Sleep(200 * time.Millisecond)
		if err := check(); err == nil {
			return
		} else {
			lastErr = err
		}
	}
	t.Fatalf("[%s] not satisfied within %v: %v", label, timeout, lastErr)
}
