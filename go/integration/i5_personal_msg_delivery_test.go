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

	"fs1/cms"
	"fs1/integration/harness"
	"fs1/lobbyd/gconf"
	"fs1/proto/l2p"
)

// TestI5_PerUserPersonalMsgDelivery — pushd `/personalMsg` per-user 시스템 메시지
// 전달 경로를 멀티-pushd 클러스터에서 봇 수신 측까지 E2E 로 검증한다.
//
// 이 경로는 lobbyd 의 SendAssumeGuildMaster(길드 마스터 위임 알림)가 쓰는 전달
// 메커니즘이다 — lobbyd 측 caller 는 현재 dormant 이지만 pushd 측 전달(notify
// `/personalMsg` → BroadcastPersonalSystemMsg → 해당 유저 세션)은 live 이며 운영
// 아키텍처가 의존한다. lobbyd caller 를 거치지 않고 owning pushd 의 notify 서비스
// 로 직접 RPC 해 그 전달 + per-user 타게팅을 검증한다.
//
// I1(게임이벤트 /gameEvent) 과 같은 per-user RPC 패밀리지만 다른 엔드포인트
// (/personalMsg → 시스템 채팅 메시지)다. 검증:
//   - 라우팅: A 의 last_pushd_id 가 가리키는 owning pushd 로 보낸 personalMsg 를
//     A 가 수신.
//   - 격리: 같은 클러스터의 다른 봇 B 는 그 메시지를 받지 않음(userId 타게팅).
func TestI5_PerUserPersonalMsgDelivery(t *testing.T) {
	h := harness.New(t)
	defer h.Teardown()

	cl := harness.SpawnCluster(t, h, harness.FClusterSpec{Lobbyds: 1, Pushds: 2})
	gconf.RequiredVersions[cms.ClientPlatformBot] = [3]int{1, 0, 0}

	kA, err := harness.PrepareDevToPlayWithChat(cl.LobbydURL(0))
	if err != nil {
		t.Fatalf("bot A: %v", err)
	}
	defer harness.RemoveKaijuFromDb(t, kA)
	kB, err := harness.PrepareDevToPlayWithChat(cl.LobbydURL(0))
	if err != nil {
		t.Fatalf("bot B: %v", err)
	}
	defer harness.RemoveKaijuFromDb(t, kB)

	kA.ReqPushdStatus()
	if err := kA.GetLastErr(); err != nil {
		t.Fatalf("bot A ReqPushdStatus: %v", err)
	}
	kB.ReqPushdStatus()
	if err := kB.GetLastErr(); err != nil {
		t.Fatalf("bot B ReqPushdStatus: %v", err)
	}

	// A 의 owning pushd(last_pushd_id)의 notify 포트 해석 — lobbyd 의 sendToUserPushd
	// 가 하는 것과 동일한 라우팅. 그 notify 서비스로 personalMsg 를 직접 RPC.
	pushdNodeId := queryLastPushdId(t, kA.DevAccount())
	notiPort := 0
	for _, pi := range cl.PushdInfo {
		if pi.NodeId == pushdNodeId {
			notiPort = pi.NotiPort
		}
	}
	if notiPort == 0 {
		t.Fatalf("bot A last_pushd_id=%d matches no spawned pushd %+v", pushdNodeId, cl.PushdInfo)
	}
	t.Logf("bot A owning pushd nodeId=%d notiPort=%d", pushdNodeId, notiPort)

	payload := "it-personalmsg-" + kA.DevAccount()
	postPushdPersonalMsg(t, notiPort, kA.UserId(), payload)

	// A 는 그 personalMsg(시스템 채팅 메시지)를 fetch 로 수신.
	assertEventually(t, 8*time.Second, "bot A receives its personalMsg", func() error {
		kA.ReqFetchPushd(1)
		if err := kA.GetLastErr(); err != nil {
			return fmt.Errorf("A fetch: %w", err)
		}
		for _, ev := range kA.LastPushdEvents() {
			if ev.Category == cms.PushdCategoryChat && ev.Msg.Payload == payload {
				return nil
			}
		}
		return fmt.Errorf("A: personalMsg payload not among %d events", len(kA.LastPushdEvents()))
	})
	t.Logf("bot A received its personalMsg via owning pushd %d", pushdNodeId)

	// B 는 그 personalMsg 를 받아선 안 된다 — userId 타게팅(per-user 격리). A 의
	// 수신을 확인한 뒤이므로 전달 타이밍은 충분히 경과.
	kB.ReqFetchPushd(1)
	if err := kB.GetLastErr(); err != nil {
		t.Fatalf("bot B fetch: %v", err)
	}
	for _, ev := range kB.LastPushdEvents() {
		if ev.Category == cms.PushdCategoryChat && ev.Msg.Payload == payload {
			t.Fatalf("isolation violated: bot B received a personalMsg targeted at bot A")
		}
	}
	t.Logf("I5: per-user personalMsg delivered to targeted bot A only; bot B not affected")
}

// postPushdPersonalMsg 는 pushd notify 서비스의 `/personalMsg` 로 l2p.FPersonalMsg
// 를 직접 POST 한다(lobbyd notifier.sendToUserPushd 가 owning pushd 로 보내는 RPC
// 를 테스트가 대신 수행). 200 이 아니면 t.Fatalf.
func postPushdPersonalMsg(t *testing.T, notiPort int, userId cms.FUserId, msg string) {
	t.Helper()
	body, err := json.Marshal(&l2p.FPersonalMsg{UserId: userId, Msg: msg})
	if err != nil {
		t.Fatalf("marshal FPersonalMsg: %v", err)
	}
	url := fmt.Sprintf("http://127.0.0.1:%d/personalMsg", notiPort)
	resp, err := http.Post(url, "application/json", bytes.NewReader(body))
	if err != nil {
		t.Fatalf("POST %s: %v", url, err)
	}
	defer resp.Body.Close()
	_, _ = io.Copy(io.Discard, resp.Body)
	if resp.StatusCode != http.StatusOK {
		t.Fatalf("POST %s: status %d", url, resp.StatusCode)
	}
}
