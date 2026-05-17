//go:build integration

package integration

import (
	"fmt"
	"testing"
	"time"

	"fs1/common/wredis"
	"fs1/integration/harness"
)

// TestE2_PushdCrashRemoval — E2 시나리오 (축약).
//
// 검증 invariant:
//   - pushd-10 boot 후 wredis 의 `live:pushd:10` + `live:pushd-notify:10`
//     entry 양쪽 존재
//   - pushd KillNow (crash 모사) → heartbeat 끊김 → RegistryTTL 후 양쪽
//     entry 모두 stale 로 cutoff 되어 ListLive 에서 사라짐
//
// 봇 long-poll migration 흐름 (catalog 의 E2 full) 은 봇 chat fetch 구현이
// 필요해 본 시나리오 범위 밖. 본 test 는 pushd crash 후 cluster view 가
// 정확히 update 되는지 (dual-service-type 모두) 의 contract 만 검증.
func TestE2_PushdCrashRemoval(t *testing.T) {
	h := harness.New(t)
	defer h.Teardown()

	bins := h.Binaries()

	realmdPort := harness.NextPort()
	h.Spawn("realmd", bins.Realmd,
		[]string{fmt.Sprintf("RM_ADMIN_BINDADDR=:%d", realmdPort)},
		fmt.Sprintf("http://127.0.0.1:%d/readyz", realmdPort),
		15*time.Second,
	)

	const pushdNodeId = 10
	pushdChat := harness.NextPort()
	pushdNoti := harness.NextPort()
	pushdPref := harness.NextPort()
	pushd := h.Spawn("pushd-10", bins.Pushd,
		[]string{
			fmt.Sprintf("PD_CHAT_BINDADDR=:%d", pushdChat),
			fmt.Sprintf("PD_NOTIFY_BINDADDR=:%d", pushdNoti),
			fmt.Sprintf("PD_PREFERENCE_BINDADDR=:%d", pushdPref),
			fmt.Sprintf("PD_SQFLAKE_NODEID=%d", pushdNodeId),
		},
		fmt.Sprintf("http://127.0.0.1:%d/health", pushdChat),
		15*time.Second,
	)

	if err := wredis.Init(&wredis.FConfig{Addr: "localhost:6379"}); err != nil {
		t.Fatalf("wredis.Init: %v", err)
	}
	defer wredis.Close()

	// boot 직후 dual registration 확인.
	assertEventually(t, 5*time.Second, "pushd dual-registered", func() error {
		for _, svc := range []string{"pushd", "pushd-notify"} {
			nodes, err := wredis.ListLive(svc)
			if err != nil {
				return fmt.Errorf("ListLive(%s): %w", svc, err)
			}
			found := false
			for _, n := range nodes {
				if n.NodeId == pushdNodeId {
					found = true
					break
				}
			}
			if !found {
				return fmt.Errorf("%s nodeId=%d not in registry yet", svc, pushdNodeId)
			}
		}
		return nil
	})

	pushd.KillNow()
	t.Logf("pushd-%d KillNow — waiting RegistryTTL for both service-type cutoffs", pushdNodeId)

	// RegistryTTL 후 양쪽 service type 의 entry 모두 stale.
	// timeout 50s — RegistryTTL=30s + heartbeat 마지막 갱신 후 잔여 (~10s) +
	// CI VM jitter 마진.
	assertEventually(t, 50*time.Second, "pushd both service-types cutoff", func() error {
		for _, svc := range []string{"pushd", "pushd-notify"} {
			nodes, err := wredis.ListLive(svc)
			if err != nil {
				return fmt.Errorf("ListLive(%s): %w", svc, err)
			}
			for _, n := range nodes {
				if n.NodeId == pushdNodeId {
					return fmt.Errorf("%s nodeId=%d still in ListLive (not cutoff)", svc, pushdNodeId)
				}
			}
		}
		return nil
	})
	t.Logf("E2 crash removal: pushd-%d entries cutoff from both pushd + pushd-notify", pushdNodeId)
}
