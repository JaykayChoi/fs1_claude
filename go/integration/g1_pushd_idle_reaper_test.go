//go:build integration

package integration

import (
	"bytes"
	"encoding/json"
	"fmt"
	"io"
	"net/http"
	"testing"
	"time"

	"fs1/common/wredis"
	"fs1/integration/harness"
)

// TestG1_PushdIdleReaper — G1 시나리오.
//
// 검증 invariant:
//   - pushd 가 `PD_IDLE_TIMEOUTSEC=5` + `PD_IDLE_REAPERPERIODSEC=2` 로 boot
//   - test 가 pushd `/register` 를 직접 POST 해 session 1개 등록 (실 운영에서는
//     lobbyd 의 notifier 가 같은 RPC 호출 — 본 test 는 봇 round-trip 없이
//     pushd 의 reaper 동작만 격리해 검증)
//   - register 직후: wredis `ListLive("pushd")` 의 Ccu 가 1 까지 올라옴
//     (heartbeat 1 cycle = HeartbeatPeriod 안에 wredis 에 반영)
//   - 봇 활동 없이 약 10초 대기 — `idle.timeoutSec=5` + `reaperPeriodSec=2`
//     라 reaper 가 stale session 을 unregister 했어야 함
//   - 그 후: wredis Ccu 가 0 까지 떨어짐
//
// 본 시나리오는 pushd 의 idle reaper 가 "활동 없는 FPushSession 을 메모리에서
// 무한히 들고 있지 않음" 의 contract 가드. 단위 테스트가 reaper 의 cleanup
// loop 자체를 검증하지만 wredis ccu 까지 반영되는 end-to-end 흐름은 본 통합
// 테스트가 첫 가드.
//
// 봇/lobbyd 생략 이유: 검증 surface 가 pushd 의 reaper 만이고, lobbyd 의 chat
// register 흐름은 별도 시나리오 (D2 ref-count 등) 에서 검증. 본 test 는 reaper
// 가 register 의 출처 (lobbyd 라이브 vs test process) 와 무관하게 동작함을
// 활용.
func TestG1_PushdIdleReaper(t *testing.T) {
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
	h.Spawn(fmt.Sprintf("pushd-%d", pushdNodeId), bins.Pushd,
		[]string{
			fmt.Sprintf("PD_CHAT_BINDADDR=:%d", pushdChat),
			fmt.Sprintf("PD_NOTIFY_BINDADDR=:%d", pushdNoti),
			fmt.Sprintf("PD_PREFERENCE_BINDADDR=:%d", pushdPref),
			fmt.Sprintf("PD_SQFLAKE_NODEID=%d", pushdNodeId),
			// reaper invariant 의 핵심 두 파라미터를 운영 default (300/60) 대비
			// 짧게 override — 본 test 가 분 단위가 아닌 초 단위로 완료.
			//
			// timeoutSec 은 HeartbeatPeriod (10s) 보다 커야 함 — register 후 첫
			// heartbeat 가 ccu=1 을 wredis 에 반영하기 전에 reaper 가 unregister
			// 하면 ccu=1 단계를 관측 못함. 20s = HeartbeatPeriod*2 안전 마진.
			"PD_IDLE_TIMEOUTSEC=20",
			"PD_IDLE_REAPERPERIODSEC=2",
		},
		fmt.Sprintf("http://127.0.0.1:%d/health", pushdChat),
		15*time.Second,
	)

	// --- test 가 pushd /register 직접 호출 (lobbyd notifier RPC 흉내). ---
	// cms.F*Id 타입들은 MarshalJSON 으로 string 으로 wrap 됨 (JavaScript Number
	// precision 회피 패턴). raw uint64 인 SessionId 만 number, 나머지 ID 는 string.
	registerURL := fmt.Sprintf("http://127.0.0.1:%d/register", pushdNoti)
	regPayload, _ := json.Marshal(map[string]any{
		"UserId":    "123456789",
		"SessionId": uint64(987654321),
		"UserName":  "G1TestUser",
		"GuildId":   "0", // invalid — pushd 가 guild 채널 등록 skip
		"RegServer": map[string]any{
			"ServerId":   "0", // invalid — server/cluster 채널 등록 skip
			"ClusterId":  "0",
			"ServerFlag": int8(0),
			"ServerAge":  int32(0),
		},
	})
	hc := &http.Client{Timeout: 5 * time.Second}
	resp, err := hc.Post(registerURL, "application/json", bytes.NewReader(regPayload))
	if err != nil {
		t.Fatalf("POST /register: %v", err)
	}
	body, _ := io.ReadAll(resp.Body)
	_ = resp.Body.Close()
	if resp.StatusCode != http.StatusOK {
		t.Fatalf("POST /register status=%d body=%s", resp.StatusCode, string(body))
	}
	t.Logf("registered session — pushd response: %s", string(body))

	// test 가 wredis 직접 query — ccu 변화 polling.
	if err := wredis.Init(&wredis.FConfig{Addr: "localhost:6379"}); err != nil {
		t.Fatalf("wredis.Init: %v", err)
	}
	defer wredis.Close()

	// --- register 후 ccu==1 까지 polling (heartbeat 1 cycle = HeartbeatPeriod=10s). ---
	assertEventually(t, 15*time.Second, "pushd ccu reaches 1 after register", func() error {
		nodes, err := wredis.ListLive("pushd")
		if err != nil {
			return fmt.Errorf("ListLive: %w", err)
		}
		var found *wredis.FNodeInfo
		for i, n := range nodes {
			if n.NodeId == pushdNodeId {
				found = &nodes[i]
				break
			}
		}
		if found == nil {
			return fmt.Errorf("pushd-%d not in ListLive yet: %+v", pushdNodeId, nodes)
		}
		if found.Ccu != 1 {
			return fmt.Errorf("pushd-%d Ccu=%d, want 1", pushdNodeId, found.Ccu)
		}
		return nil
	})
	t.Logf("after register: pushd-%d ccu=1 (heartbeat reflected)", pushdNodeId)

	// --- 활동 없이 대기 → idle reaper 가 session 정리해야 함. ---
	//   idleTimeoutSec=20, reaperPeriodSec=2, HeartbeatPeriod=10s.
	//   reaper 가 unregister 한 후 다음 heartbeat 까지 최대 10s 추가. 35s 윈도우면 충분.
	assertEventually(t, 35*time.Second, "pushd ccu drops to 0 after idle reap", func() error {
		nodes, err := wredis.ListLive("pushd")
		if err != nil {
			return fmt.Errorf("ListLive: %w", err)
		}
		var found *wredis.FNodeInfo
		for i, n := range nodes {
			if n.NodeId == pushdNodeId {
				found = &nodes[i]
				break
			}
		}
		if found == nil {
			return fmt.Errorf("pushd-%d disappeared from ListLive entirely (process exit?): %+v",
				pushdNodeId, nodes)
		}
		if found.Ccu != 0 {
			return fmt.Errorf("pushd-%d Ccu=%d, want 0 (reaper未動?)", pushdNodeId, found.Ccu)
		}
		return nil
	})
	t.Logf("G1 idle reaper: session unregistered, pushd-%d ccu=0", pushdNodeId)
}
