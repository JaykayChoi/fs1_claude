//go:build integration

package integration

import (
	"fmt"
	"os"
	"testing"
	"time"

	"fs1/common/wredis"
	"fs1/integration/harness"
)

// TestH1_RealmdAtomicEviction — H1 시나리오.
//
// 검증 invariant:
//   - lobbyd 1대 + realmd (cleanup period 짧게 — 2s) 가 동시 운영
//   - lobbyd 의 heartbeat 가 매 HeartbeatPeriod (10s) 마다 wredis entry 갱신
//   - realmd 의 `wredis.ProcessTimeout` Lua atomic eviction 이 매 cycle 마다
//     SCAN+HGET+DEL 을 atomic 으로 수행하지만 **fresh entry 는 절대 evict 하지
//     않음**
//   - 60s 동안 realmd 가 여러 cycle 돌리는 동안 lobbyd-1 의 wredis entry 가
//     계속 살아있음 (cutoff 사건 0회)
//
// 본 시나리오는 realmd 의 atomic eviction 이 race-free 한지 (HGET 으로 freshness
// 확인 후 DEL 사이에 lobbyd 가 heartbeat 갱신 — 그 사이에 evict 안 됨) 통합
// 검증. 단위 테스트가 Lua 스크립트 자체를 검증하지만 실 운영에서 heartbeat
// 와 cleanup 가 concurrently 도는 경로는 본 통합 테스트가 첫 가드.
//
// 본 test 가 실패하면 realmd 가 살아있는 노드를 잘못 evict — silent
// multi-user corruption (ownership wipe).
func TestH1_RealmdAtomicEviction(t *testing.T) {
	h := harness.New(t)
	defer h.Teardown()

	bins := h.Binaries()

	realmdPort := harness.NextPort()
	h.Spawn("realmd", bins.Realmd,
		[]string{
			fmt.Sprintf("RM_ADMIN_BINDADDR=:%d", realmdPort),
			// cleanup cycle 매우 짧게 (2s) — 60s 안에 30+ cycle 도는 부하 상황 모사.
			"RM_CLEANUP_PERIODSEC=2",
		},
		fmt.Sprintf("http://127.0.0.1:%d/readyz", realmdPort),
		15*time.Second,
	)

	const nodeIdA = 1
	portA := harness.NextPort()
	h.Spawn("lobbyd-1", bins.Lobbyd,
		[]string{
			fmt.Sprintf("LD_USER_BINDADDR=:%d", portA),
			fmt.Sprintf("LD_SQFLAKE_NODEID=%d", nodeIdA),
		},
		fmt.Sprintf("http://127.0.0.1:%d/health", portA),
		20*time.Second,
	)

	if err := wredis.Init(&wredis.FConfig{Addr: "localhost:6379"}); err != nil {
		t.Fatalf("wredis.Init: %v", err)
	}
	defer wredis.Close()

	// boot 후 lobbyd-1 등록 확인.
	assertEventually(t, 15*time.Second, "lobbyd-1 registered", func() error {
		nodes, err := wredis.ListLive("lobbyd")
		if err != nil {
			return err
		}
		for _, n := range nodes {
			if n.NodeId == nodeIdA {
				return nil
			}
		}
		return fmt.Errorf("lobbyd-%d not in registry: %+v", nodeIdA, nodes)
	})

	// 60s 동안 매 2s 마다 lobbyd-1 entry 가 정상 ListLive 에 보이는지 확인.
	// realmd 가 한 번이라도 잘못 evict 하면 그 시점에 ListLive 에서 사라짐.
	deadline := time.Now().Add(60 * time.Second)
	probeCount := 0
	for time.Now().Before(deadline) {
		nodes, err := wredis.ListLive("lobbyd")
		if err != nil {
			t.Fatalf("ListLive at probe %d: %v", probeCount, err)
		}
		found := false
		for _, n := range nodes {
			if n.NodeId == nodeIdA {
				found = true
				// freshness 도 확인 — RegistryTTL 안.
				now := time.Now().Unix()
				// 정수 second 변환 — float64 → int64 cast 가 RegistryTTL 의
				// 분수 second (e.g. 30.5s) 를 silently truncate 하는 위험 회피.
				if now-n.LastHeartbeat > int64(wredis.RegistryTTL/time.Second) {
					t.Fatalf("probe %d: lobbyd-%d heartbeat age=%ds > TTL %v",
						probeCount, nodeIdA, now-n.LastHeartbeat, wredis.RegistryTTL)
				}
				break
			}
		}
		if !found {
			t.Fatalf("probe %d: lobbyd-%d EVICTED by realmd despite being alive — atomic eviction broken",
				probeCount, nodeIdA)
		}
		probeCount++
		time.Sleep(2 * time.Second)
	}
	t.Logf("H1 atomic eviction: lobbyd-%d survived %d probes over 60s (realmd cycle every 2s) — never evicted",
		nodeIdA, probeCount)
}

// TestH1Nightly_RealmdAtomicEvictionLongRun — H1 의 nightly variant.
//
// 본 시나리오는 RegistryTTL=30s 와 realmd cleanup cycle=2s 가 우연 정렬하는
// rare micro-race 를 통계적으로 검출. default `go test` lane 에서는 skip — 환경
// 변수 `INTEGRATION_NIGHTLY=1` 일 때만 활성. 운영 nightly CI lane 이 도입되면
// 거기 등록.
//
// 차이점:
//   - 본 test 는 10 분 (600s) 동안 매 1.7s 마다 polling (운영 cleanup 주기 2s 와
//     unaligned cadence — race window 가 우연 동기로 인해 가려지는 효과 회피)
//   - 약 350 probes — `(2/3)^350 ≈ 6e-62` 미만의 false-positive 확률
//
// 같은 invariant (live lobbyd 가 evict 안 됨), 더 강한 통계적 가드.
func TestH1Nightly_RealmdAtomicEvictionLongRun(t *testing.T) {
	if os.Getenv("INTEGRATION_NIGHTLY") != "1" {
		t.Skip("nightly-only — set INTEGRATION_NIGHTLY=1 to enable")
	}

	h := harness.New(t)
	defer h.Teardown()

	bins := h.Binaries()

	realmdPort := harness.NextPort()
	h.Spawn("realmd", bins.Realmd,
		[]string{
			fmt.Sprintf("RM_ADMIN_BINDADDR=:%d", realmdPort),
			"RM_CLEANUP_PERIODSEC=2",
		},
		fmt.Sprintf("http://127.0.0.1:%d/readyz", realmdPort),
		15*time.Second,
	)

	const nodeIdA = 1
	portA := harness.NextPort()
	h.Spawn("lobbyd-1", bins.Lobbyd,
		[]string{
			fmt.Sprintf("LD_USER_BINDADDR=:%d", portA),
			fmt.Sprintf("LD_SQFLAKE_NODEID=%d", nodeIdA),
		},
		fmt.Sprintf("http://127.0.0.1:%d/health", portA),
		20*time.Second,
	)

	if err := wredis.Init(&wredis.FConfig{Addr: "localhost:6379"}); err != nil {
		t.Fatalf("wredis.Init: %v", err)
	}
	defer wredis.Close()

	assertEventually(t, 15*time.Second, "lobbyd-1 registered", func() error {
		nodes, _ := wredis.ListLive("lobbyd")
		for _, n := range nodes {
			if n.NodeId == nodeIdA {
				return nil
			}
		}
		return fmt.Errorf("not yet")
	})

	deadline := time.Now().Add(10 * time.Minute)
	probeCount := 0
	for time.Now().Before(deadline) {
		nodes, err := wredis.ListLive("lobbyd")
		if err != nil {
			t.Fatalf("probe %d ListLive: %v", probeCount, err)
		}
		found := false
		for _, n := range nodes {
			if n.NodeId == nodeIdA {
				found = true
				break
			}
		}
		if !found {
			t.Fatalf("probe %d: lobbyd-%d EVICTED — atomic eviction broken at minute %.1f",
				probeCount, nodeIdA, time.Since(deadline.Add(-10*time.Minute)).Minutes())
		}
		probeCount++
		// 1.7s — cleanup 주기 (2s) 와 unaligned, race window 가려짐 회피.
		time.Sleep(1700 * time.Millisecond)
	}
	t.Logf("H1 nightly: lobbyd-%d survived %d probes over 10 minutes (unaligned cadence) — never evicted",
		nodeIdA, probeCount)
}
