//go:build integration

package integration

import (
	"fmt"
	"net/http"
	"testing"
	"time"

	"fs1/integration/harness"
)

// TestB1_P2CDistribution — B1 시나리오.
//
// 검증 invariant:
//   - 3 lobbyd 가 wredis 에 동일 ccu (=0) 로 등록된 상태에서, gatewayd
//     `/endpoint/status` 60 번 호출 시 각 lobbyd 가 P2C 알고리즘으로 거의
//     균등하게 선택됨. 균등 분포 가정 σ ≈ √(60·1/3·2/3) ≈ 3.65 이라 ±8 (~2σ)
//     이면 honest P2C 는 >99% 통과, "always first sample wins" 같은 회귀는
//     확실히 catch.
//   - 모든 응답이 200 + ServerUrl 비어있지 않음
//
// 본 시나리오는 P2C 의 tie-breaking (모든 후보 ccu 동등 시 두 random sample
// 중 first 가 winner — 결과적으로 uniform) + gatewayd 의 wredis ListLive →
// P2C 선택 → static URL fallback 회피 contract 의 핵심 가드. `wredis.PickP2C`
// 단위 테스트가 알고리즘 정확성 (j<i no-shift, tie, nil intn 등) 을 검증하지만
// multi-lobbyd 실 등록 + gatewayd 실 호출 경로는 본 통합 테스트가 첫 가드.
//
// gatewayd 의 selector 가 versionInfo 의 redirect map 에 강하게 의존하므로
// dev 환경에서는 `useS3=false` + 미리 commit 된 stub `gm_version.json` 을 사용.
// production 은 useS3=true 가 S3 에서 download 해서 stub 을 덮어쓴다.
//
// 봇 round-trip 은 본 시나리오 검증 대상 아님 — `/endpoint/status` 응답
// distribution 만 본다. login 까지 진행하면 lobbyd ccu 가 바뀌어 P2C 결과가
// skew 되므로 distribution 정확 검증 불가.
func TestB1_P2CDistribution(t *testing.T) {
	h := harness.New(t)
	defer h.Teardown()

	bins := h.Binaries()

	// realmd — sanity boot, distribution 자체엔 무관.
	realmdPort := harness.NextPort()
	h.Spawn("realmd", bins.Realmd,
		[]string{fmt.Sprintf("RM_ADMIN_BINDADDR=:%d", realmdPort)},
		fmt.Sprintf("http://127.0.0.1:%d/readyz", realmdPort),
		15*time.Second,
	)

	// 3 lobbyd — 모두 ccu=0 으로 등록. distribution 비교 대상.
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

	// gatewayd — selector 가 versionInfo 의존성을 가지므로 `useS3=false` 로
	// 외부 다운로드 skip + commit 된 stub `gm_version.json` 사용. user service
	// 가 `/endpoint/status` 응답.
	gatewaydPort := harness.NextPort()
	h.Spawn("gatewayd", bins.Gatewayd,
		[]string{
			fmt.Sprintf("GW_USER_BINDADDR=:%d", gatewaydPort),
			"GW_VERSION_USES3=false",
		},
		fmt.Sprintf("http://127.0.0.1:%d/health", gatewaydPort),
		15*time.Second,
	)

	// 3 lobbyd 가 모두 wredis 에 register 될 때까지 잠시 대기 — 1 heartbeat
	// cycle (RegistryTTL 의 1/3 정도 = 약 10초 안에) 이면 충분. /endpoint/status
	// 응답이 빈 ServerUrl 을 주면 retry — eventually 로 wrap.
	const requests = 60
	wantPerNode := requests / len(lobbydNodeIds)
	const tolerance = 8 // ~2σ 의 honest envelope. 회귀는 확실히 catch.
	url := fmt.Sprintf("http://127.0.0.1:%d/endpoint/status", gatewaydPort)
	hc := &http.Client{Timeout: 3 * time.Second}

	counts := map[string]int{}
	var lastErr error
	deadline := time.Now().Add(15 * time.Second)
	for time.Now().Before(deadline) {
		counts = map[string]int{}
		lastErr = nil
		for i := 0; i < requests; i++ {
			lobbydURL, err := harness.FetchServerURLFromGateway(hc, url)
			if err != nil {
				lastErr = err
				break
			}
			counts[lobbydURL]++
		}
		if lastErr == nil && len(counts) == len(lobbydNodeIds) {
			break
		}
		time.Sleep(500 * time.Millisecond)
	}
	if lastErr != nil {
		t.Fatalf("/endpoint/status sampling failed: %v", lastErr)
	}
	if len(counts) != len(lobbydNodeIds) {
		t.Fatalf("only %d distinct lobbyd URLs observed (want %d). distribution=%v",
			len(counts), len(lobbydNodeIds), counts)
	}
	for url, n := range counts {
		spread := n - wantPerNode
		if spread < 0 {
			spread = -spread
		}
		if spread > tolerance {
			t.Errorf("lobbyd %s picked %d times (want ~%d ± %d). full distribution=%v",
				url, n, wantPerNode, tolerance, counts)
		}
	}
	t.Logf("B1 P2C distribution over %d picks: %v (expected ~%d each, tolerance ±%d)",
		requests, counts, wantPerNode, tolerance)
}

