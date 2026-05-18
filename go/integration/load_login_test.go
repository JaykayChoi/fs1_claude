//go:build integration

package integration

import (
	"fmt"
	"math"
	"net/http"
	"os"
	"sort"
	"sync"
	"sync/atomic"
	"testing"
	"time"

	"fs1/cms"
	"fs1/integration/harness"
	"fs1/lobbyd/gconf"
)

// TestLoad_LoginSequence — walking-skeleton 의 로그인 시퀀스 (DevLogin +
// Item/Facility/Crew/Fleet status 4개) 를 N 봇이 동시에 수행하는 부하 테스트.
//
// 검증 invariant:
//   - 모든 봇이 cluster 의 lobbyd 들에 P2C 로 분산 등록되어 single round-trip
//     성공
//   - 봇 수: ENV `LOAD_BOTS` (default 100)
//   - cluster spec: gatewayd × 1 + lobbyd × 3 + pushd × 1 + realmd × 1
//   - 측정: 성공/실패 카운트, latency p50/p99, lobbyd 별 분포 (ccu balance)
//
// nightly / on-demand 만 실행 — ENV `LOAD_TEST=1` 또는 `INTEGRATION_NIGHTLY=1`
// 일 때 활성. default `go test -tags integration` 에서 skip.
//
// 정책 참조: `.claude/rules/GO_TEST_POLICY.md` 의 "Load test 작성" 영역.
func TestLoad_LoginSequence(t *testing.T) {
	if os.Getenv("LOAD_TEST") != "1" && os.Getenv("INTEGRATION_NIGHTLY") != "1" {
		t.Skip("load test — set LOAD_TEST=1 or INTEGRATION_NIGHTLY=1 to enable")
	}

	nBots := 100
	if v := os.Getenv("LOAD_BOTS"); v != "" {
		var n int
		fmt.Sscanf(v, "%d", &n)
		if n > 0 {
			nBots = n
		}
	}

	h := harness.New(t)
	defer h.Teardown()

	cluster := harness.SpawnCluster(t, h, harness.FClusterSpec{
		Gateways: 2,
		Lobbyds:  3,
		Pushds:   2,
	})

	// kaiju AppVersion 통일 — A1 과 동일 사유 (gconf 미초기화 회피).
	gconf.RequiredVersions[cms.ClientPlatformBot] = [3]int{1, 0, 0}

	t.Logf("cluster up: %d gatewayd / %d lobbyd / %d pushd / 1 realmd. spawning %d bots",
		len(cluster.GatewaydPorts), len(cluster.LobbydPorts), len(cluster.PushdInfo), nBots)

	// 분산 측정 — 봇 별 latency + gateway/lobbyd/pushd 카운트.
	var (
		successCount  int32
		failCount     int32
		latenciesMu   sync.Mutex
		latencies     []time.Duration
		lobbydPicks   = make(map[string]int)
		gatewayPicks  = make(map[int]int)
		pushdPicks    = make(map[string]int)
		picksMu       sync.Mutex
	)

	hcShared := &http.Client{Timeout: 8 * time.Second}

	var wg sync.WaitGroup
	wg.Add(nBots)
	startGate := make(chan struct{})
	for i := 0; i < nBots; i++ {
		go func(idx int) {
			defer wg.Done()
			<-startGate

			// gateway 선택 — `cluster.PickLobbydViaGateway(hc, botIdx)` 가 봇 별
			// round-robin 으로 gatewayd 분산. 함수 자체가 trap-safe (gateway 0
			// pinned 패턴 회피).
			gwIdx := idx % len(cluster.GatewaydPorts)
			picksMu.Lock()
			gatewayPicks[gwIdx]++
			picksMu.Unlock()

			lobbydURL, err := cluster.PickLobbydViaGateway(hcShared, idx)
			if err != nil {
				atomic.AddInt32(&failCount, 1)
				t.Logf("bot %d: pick lobbyd via gateway-%d failed: %v", idx, gwIdx, err)
				return
			}
			picksMu.Lock()
			lobbydPicks[lobbydURL]++
			picksMu.Unlock()

			start := time.Now()
			k, err := harness.PrepareDevToPlayWithChat(lobbydURL)
			elapsed := time.Since(start)
			if err != nil {
				atomic.AddInt32(&failCount, 1)
				t.Logf("bot %d: PrepareDevToPlayWithChat(%s) failed in %v: %v",
					idx, lobbydURL, elapsed, err)
				return
			}
			defer harness.RemoveKaijuFromDb(t, k)

			// PushdUrl 분포 측정. PushdUrl() 의 (string, bool) 로 호출됐는지 +
			// 정상 URL 인지 구분 — 운영 시 silent 분류 방지.
			pURL, pushdSet := k.PushdUrl()
			switch {
			case !pushdSet:
				pURL = "(register-not-called)"
			case pURL == "":
				pURL = "(register-empty-from-lobbyd)"
			}
			picksMu.Lock()
			pushdPicks[pURL]++
			picksMu.Unlock()

			atomic.AddInt32(&successCount, 1)
			latenciesMu.Lock()
			latencies = append(latencies, elapsed)
			latenciesMu.Unlock()
		}(i)
	}
	close(startGate)
	runStart := time.Now()
	wg.Wait()
	totalElapsed := time.Since(runStart)

	// 측정 요약. nearest-rank percentile — `ceil(p*N)-1` 로 정확. 단순 truncation
	// (`N*99/100`) 은 N=100 일 때 99 → 사실상 max, p99 의 의미 약화.
	sort.Slice(latencies, func(i, j int) bool { return latencies[i] < latencies[j] })
	var p50, p99 time.Duration
	if len(latencies) > 0 {
		p50 = latencies[percentileIdx(len(latencies), 0.50)]
		p99 = latencies[percentileIdx(len(latencies), 0.99)]
	}

	t.Logf("\n=== Load Test Summary ===")
	t.Logf("Bots: %d (success=%d, fail=%d)", nBots, successCount, failCount)
	t.Logf("Total time: %v", totalElapsed)
	t.Logf("Latency p50=%v p99=%v", p50, p99)
	t.Logf("Per-gatewayd distribution (idx → picks):")
	for idx, n := range gatewayPicks {
		t.Logf("  gateway-%d (port %d): %d picks", idx, cluster.GatewaydPorts[idx], n)
	}
	t.Logf("Per-lobbyd distribution (P2C via gateway):")
	for url, n := range lobbydPicks {
		t.Logf("  %s: %d picks", url, n)
	}
	t.Logf("Per-pushd distribution (sticky via lobbyd registerChat):")
	for url, n := range pushdPicks {
		t.Logf("  %s: %d picks", url, n)
	}

	if failCount > 0 {
		t.Fatalf("load test: %d failures out of %d bots", failCount, nBots)
	}
}

// percentileIdx — sorted slice 의 p-percentile index (nearest-rank). N=100 + p=0.99
// → 99 (max, 단 N≥200 부터 max-2 로 떨어져 의미 있는 p99 가 됨).
func percentileIdx(n int, p float64) int {
	if n <= 0 {
		return 0
	}
	i := int(math.Ceil(p*float64(n))) - 1
	if i < 0 {
		i = 0
	}
	if i >= n {
		i = n - 1
	}
	return i
}
