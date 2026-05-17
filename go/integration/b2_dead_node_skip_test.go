//go:build integration

package integration

import (
	"fmt"
	"net/http"
	"strings"
	"testing"
	"time"

	"fs1/common/wredis"
	"fs1/integration/harness"
)

// TestB2_DeadNodeSkippedByP2C — B2 시나리오.
//
// 검증 invariant:
//   - 3 lobbyd boot 후 lobbyd-2 를 **KillNow** (crash 모사, wredis unregister
//     hook 실행 못함 → entry 가 stale 상태로 잔존)
//   - `wredis.RegistryTTL` (30s) 만큼 + 여유 대기 — `ListLive` 의 cutoff 가
//     `lastHeartbeat` stale 한 lobbyd-2 entry 를 걸러내기 시작
//   - 그 후 gatewayd `/endpoint/status` 30+ 회 호출 시 ServerUrl 응답에
//     lobbyd-2 의 port 가 **단 한 번도** 나오지 않음
//
// 본 시나리오는 wredis 의 stale-blindspot 차단 + P2C 가 fresh entries 만
// 후보로 보는 contract 의 가드. B1 (균등 분포) 의 dual — B1 이 "정상 노드들이
// 균등 선택" 을 보인다면 B2 는 "비정상 노드는 절대 선택 안 함".
//
// 시간 비용: TTL 30s + 안전 마진 → 약 35s. integration 테스트 중 가장 오래
// 걸리는 시나리오. 압축할 방법은 RegistryTTL 자체를 작게 설정하는 것뿐인데
// 운영 default 와 어긋나면 의미 작아짐. 본 test 는 운영 default 그대로 검증.
func TestB2_DeadNodeSkippedByP2C(t *testing.T) {
	h := harness.New(t)
	defer h.Teardown()

	bins := h.Binaries()

	realmdPort := harness.NextPort()
	h.Spawn("realmd", bins.Realmd,
		[]string{fmt.Sprintf("RM_ADMIN_BINDADDR=:%d", realmdPort)},
		fmt.Sprintf("http://127.0.0.1:%d/readyz", realmdPort),
		15*time.Second,
	)

	lobbydNodeIds := []int{1, 2, 3}
	lobbydPorts := map[int]int{}
	procs := map[int]*harness.FProcess{}
	for _, nodeId := range lobbydNodeIds {
		port := harness.NextPort()
		lobbydPorts[nodeId] = port
		procs[nodeId] = h.Spawn(fmt.Sprintf("lobbyd-%d", nodeId), bins.Lobbyd,
			[]string{
				fmt.Sprintf("LD_USER_BINDADDR=:%d", port),
				fmt.Sprintf("LD_SQFLAKE_NODEID=%d", nodeId),
			},
			fmt.Sprintf("http://127.0.0.1:%d/health", port),
			20*time.Second,
		)
	}

	gatewaydPort := harness.NextPort()
	h.Spawn("gatewayd", bins.Gatewayd,
		[]string{
			fmt.Sprintf("GW_USER_BINDADDR=:%d", gatewaydPort),
			"GW_VERSION_USES3=false",
		},
		fmt.Sprintf("http://127.0.0.1:%d/health", gatewaydPort),
		15*time.Second,
	)

	// --- lobbyd-2 즉시 종료 (crash 모사). 자식이 wredis unregister 못 함 →
	// entry 는 잔존하지만 lastHeartbeat 갱신 끊김. ---
	const deadNodeId = 2
	procs[deadNodeId].KillNow()
	t.Logf("lobbyd-%d KillNow at port :%d — polling wredis ListLive for cutoff",
		deadNodeId, lobbydPorts[deadNodeId])

	// test process 가 wredis 에 query 해 cutoff 실제 시점 polling. hard sleep
	// 보다 빠르고, lobbyd-1/3 도 같이 끊기는 경우 (heartbeat thread stall 등)
	// 에 즉시 diagnostic 으로 fail.
	if err := wredis.Init(&wredis.FConfig{Addr: "localhost:6379"}); err != nil {
		t.Fatalf("wredis.Init: %v", err)
	}
	defer wredis.Close()

	// RegistryTTL = 30s. 안전 마진 + cutoff jitter 까지 40s 윈도우.
	assertEventually(t, 40*time.Second, "ListLive cutoff: lobbyd-2 stale + lobbyd-1,3 survive", func() error {
		nodes, err := wredis.ListLive("lobbyd")
		if err != nil {
			return fmt.Errorf("ListLive: %w", err)
		}
		surviving := map[int]bool{}
		for _, n := range nodes {
			surviving[n.NodeId] = true
		}
		if surviving[deadNodeId] {
			return fmt.Errorf("dead lobbyd-%d still in ListLive (cutoff not reached): nodes=%+v",
				deadNodeId, nodes)
		}
		if !surviving[1] || !surviving[3] {
			return fmt.Errorf("survivor heartbeat lost — nodes=%+v (expected lobbyd-1 + lobbyd-3)", nodes)
		}
		return nil
	})

	// --- 60 회 호출. 죽은 노드 port 가 단 한 번도 나오면 안 됨.
	// 60 sample: uniform 1/3 bug 면 false-pass 확률 (2/3)^60 ≈ 2.5e-11, 5%
	// partial leak 도 95% catch. ---
	const requests = 60
	deadSuffix := fmt.Sprintf(":%d", lobbydPorts[deadNodeId])
	survivorSuffixes := []string{
		fmt.Sprintf(":%d", lobbydPorts[1]),
		fmt.Sprintf(":%d", lobbydPorts[3]),
	}

	url := fmt.Sprintf("http://127.0.0.1:%d/endpoint/status", gatewaydPort)
	hc := &http.Client{Timeout: 3 * time.Second}

	survivorCount := 0
	for i := 0; i < requests; i++ {
		serverUrl, err := harness.FetchServerURLFromGateway(hc, url)
		if err != nil {
			t.Fatalf("request %d: %v", i, err)
		}
		// suffix match — 다른 binding 의 port substring 우연 일치 회피.
		// serverUrl 형식: `http://hostname:port`.
		if strings.HasSuffix(serverUrl, deadSuffix) {
			t.Fatalf("request %d: dead lobbyd-%d selected — ServerUrl=%s",
				i, deadNodeId, serverUrl)
		}
		matched := false
		for _, sf := range survivorSuffixes {
			if strings.HasSuffix(serverUrl, sf) {
				matched = true
				break
			}
		}
		if !matched {
			t.Fatalf("request %d: ServerUrl=%s matches neither survivor (suffixes %v)",
				i, serverUrl, survivorSuffixes)
		}
		survivorCount++
	}
	t.Logf("B2 dead-node skip: %d/%d picks landed on survivors (lobbyd-1 @ %d / lobbyd-3 @ %d), 0 on dead lobbyd-2 @ %d",
		survivorCount, requests, lobbydPorts[1], lobbydPorts[3], lobbydPorts[deadNodeId])
}
