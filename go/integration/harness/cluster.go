//go:build integration

package harness

import (
	"fmt"
	"net/http"
	"testing"
	"time"
)

// FClusterSpec — 풀세트 cluster spawn 요청 (gatewayd × Gateways + lobbyd ×
// Lobbyds + pushd × Pushds + realmd × 1). 봇 fleet load test 또는 multi-instance
// 시나리오의 기본 인프라.
type FClusterSpec struct {
	Gateways int
	Lobbyds  int
	Pushds   int
}

// FCluster — SpawnCluster 결과. test 가 endpoint URL 들에 직접 접근.
type FCluster struct {
	RealmdPort    int
	GatewaydPorts []int
	LobbydPorts   []int
	LobbydNodeIds []int
	PushdInfo     []FPushdInfo // chat / noti / pref port per pushd
}

type FPushdInfo struct {
	NodeId    int
	ChatPort  int
	NotiPort  int
	PrefPort  int
}

// SpawnCluster 는 spec 대로 모든 binary 를 boot 한다. 각 binary 의 ready 까지
// blocking. 실패 시 t.Fatalf.
//
// nodeId 할당 컨벤션:
//   - lobbyd: 1, 2, 3, ...
//   - pushd:  10, 11, 12, ... (lobbyd 범위와 분리)
//
// gatewayd 는 selector 의 S3 의존성 회피 위해 `GW_VERSION_USES3=false` + commit
// 된 stub `gm_version.json` 사용.
func SpawnCluster(t *testing.T, h *FHarness, spec FClusterSpec) *FCluster {
	t.Helper()
	if spec.Lobbyds < 1 {
		t.Fatalf("SpawnCluster: Lobbyds must be >= 1")
	}
	bins := h.Binaries()
	cl := &FCluster{}

	// realmd — 1개. cleanup 데몬 + admin endpoint.
	cl.RealmdPort = NextPort()
	h.Spawn("realmd", bins.Realmd,
		[]string{fmt.Sprintf("RM_ADMIN_BINDADDR=:%d", cl.RealmdPort)},
		fmt.Sprintf("http://127.0.0.1:%d/readyz", cl.RealmdPort),
		15*time.Second,
	)

	// lobbyds — N 개.
	for i := 0; i < spec.Lobbyds; i++ {
		nodeId := i + 1
		port := NextPort()
		h.Spawn(fmt.Sprintf("lobbyd-%d", nodeId), bins.Lobbyd,
			[]string{
				fmt.Sprintf("LD_USER_BINDADDR=:%d", port),
				fmt.Sprintf("LD_SQFLAKE_NODEID=%d", nodeId),
			},
			fmt.Sprintf("http://127.0.0.1:%d/health", port),
			20*time.Second,
		)
		cl.LobbydPorts = append(cl.LobbydPorts, port)
		cl.LobbydNodeIds = append(cl.LobbydNodeIds, nodeId)
	}

	// pushds — M 개.
	for i := 0; i < spec.Pushds; i++ {
		nodeId := 10 + i
		info := FPushdInfo{
			NodeId:   nodeId,
			ChatPort: NextPort(),
			NotiPort: NextPort(),
			PrefPort: NextPort(),
		}
		h.Spawn(fmt.Sprintf("pushd-%d", nodeId), bins.Pushd,
			[]string{
				fmt.Sprintf("PD_CHAT_BINDADDR=:%d", info.ChatPort),
				fmt.Sprintf("PD_NOTIFY_BINDADDR=:%d", info.NotiPort),
				fmt.Sprintf("PD_PREFERENCE_BINDADDR=:%d", info.PrefPort),
				fmt.Sprintf("PD_SQFLAKE_NODEID=%d", nodeId),
			},
			fmt.Sprintf("http://127.0.0.1:%d/health", info.ChatPort),
			15*time.Second,
		)
		cl.PushdInfo = append(cl.PushdInfo, info)
	}

	// gatewayds — K 개. user service (`/endpoint/status`) + gm service 두 binding.
	// default.yml 의 `gmService.bindAddr: :9010` 가 hardcoded — multi-gatewayd
	// 또는 외부 점유 시 충돌. GW_GMSERVICE_BINDADDR 로 override.
	for i := 0; i < spec.Gateways; i++ {
		port := NextPort()
		gmPort := NextPort()
		h.Spawn(fmt.Sprintf("gatewayd-%d", i+1), bins.Gatewayd,
			[]string{
				fmt.Sprintf("GW_USER_BINDADDR=:%d", port),
				fmt.Sprintf("GW_GMSERVICE_BINDADDR=:%d", gmPort),
				"GW_VERSION_USES3=false",
			},
			fmt.Sprintf("http://127.0.0.1:%d/health", port),
			15*time.Second,
		)
		cl.GatewaydPorts = append(cl.GatewaydPorts, port)
	}

	return cl
}

// LobbydURL 은 i 번째 lobbyd 의 base URL (`http://127.0.0.1:port`). 봇이 직접
// 접속할 때.
func (c *FCluster) LobbydURL(i int) string {
	return fmt.Sprintf("http://127.0.0.1:%d", c.LobbydPorts[i])
}

// GatewaydURL 은 i 번째 gatewayd 의 user service base URL. /endpoint/status 등.
func (c *FCluster) GatewaydURL(i int) string {
	return fmt.Sprintf("http://127.0.0.1:%d", c.GatewaydPorts[i])
}

// PickLobbydViaGateway — 봇이 gatewayd `/endpoint/status` 로 lobbyd URL 받는
// 운영 흐름. botIdx 로 gatewayd round-robin — K > 1 시 분산 검증.
//
// botIdx 는 음수면 0 (첫 gatewayd) 사용. 호출자가 0..nBots-1 같은 monotonic
// index 를 주면 자연 round-robin.
func (c *FCluster) PickLobbydViaGateway(hc *http.Client, botIdx int) (string, error) {
	if len(c.GatewaydPorts) == 0 {
		return "", fmt.Errorf("no gatewayd in cluster — use LobbydURL(i) instead")
	}
	gwIdx := 0
	if botIdx > 0 {
		gwIdx = botIdx % len(c.GatewaydPorts)
	}
	url := fmt.Sprintf("%s/endpoint/status", c.GatewaydURL(gwIdx))
	return FetchServerURLFromGateway(hc, url)
}
