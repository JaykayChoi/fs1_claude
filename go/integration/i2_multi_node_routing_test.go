//go:build integration

package integration

import (
	"context"
	"fmt"
	"slices"
	"testing"
	"time"

	"fs1/cms"
	"fs1/integration/harness"
	"fs1/lobbyd/gconf"

	"github.com/redis/go-redis/v9"
)

// TestI2_MultiNodePerUserRoutingIsolation — 멀티 lobbyd + 멀티 pushd 클러스터에서
// per-user RPC 알림이 *수신자 본인의* pushd 세션으로만 가고 다른 사용자에게는
// 새지 않는지(라우팅 격리)를 검증한다. I1 이 "옳은 pushd 로 간다"를 보였다면 본
// 테스트는 "다른 사용자에게는 안 간다"는 음성(negative) 격리를 보인다.
//
// 흐름:
//  1. lobbyd 2 + pushd 2 boot. 봇 A → lobbyd-1, 봇 B → lobbyd-2 로 각각 로그인 +
//     registerChat(각자 pushd 세션 보유).
//  2. 메일은 A 에게만 생성 → NotifyNewMail(A.userId) → A 의 last_pushd_id 로만 RPC.
//  3. A 의 /fetch 는 NewMail 수신, B 의 /fetch 는 NewMail 미수신.
//
// 격리는 두 봇이 같은 pushd 에 배정되든 다른 pushd 에 배정되든 성립해야 한다 —
// BroadcastPersonalGameEvent 가 userId 로 세션을 찾아 본인에게만 WriteMessage
// 하기 때문. 추가로 두 lobbyd 가 각자 node-id 킥 채널만 구독하는지도 확인한다.
func TestI2_MultiNodePerUserRoutingIsolation(t *testing.T) {
	h := harness.New(t)
	defer h.Teardown()

	cl := harness.SpawnCluster(t, h, harness.FClusterSpec{Lobbyds: 2, Pushds: 2})
	gconf.RequiredVersions[cms.ClientPlatformBot] = [3]int{1, 0, 0}

	// 봇 A → lobbyd-1, 봇 B → lobbyd-2. 둘 다 registerChat 까지 마쳐 pushd 세션 보유.
	kA, err := harness.PrepareDevToPlayWithChat(cl.LobbydURL(0))
	if err != nil {
		t.Fatalf("bot A PrepareDevToPlayWithChat: %v", err)
	}
	defer harness.RemoveKaijuFromDb(t, kA)
	kB, err := harness.PrepareDevToPlayWithChat(cl.LobbydURL(1))
	if err != nil {
		t.Fatalf("bot B PrepareDevToPlayWithChat: %v", err)
	}
	defer harness.RemoveKaijuFromDb(t, kB)

	if u, ok := kA.PushdUrl(); !ok || u == "" {
		t.Fatalf("bot A got no pushd assignment (PushdUrl empty)")
	}
	if u, ok := kB.PushdUrl(); !ok || u == "" {
		t.Fatalf("bot B got no pushd assignment (PushdUrl empty)")
	}

	// 두 봇의 pushd 배정은 P2C 라 같은 pushd 일 수도(intra-pushd userId 격리) 다른
	// pushd 일 수도(cross-pushd 라우팅) 있다 — 격리는 둘 다에서 성립한다. 어느
	// 케이스가 실제로 돌았는지 분포를 남겨 over-claim 을 피한다.
	t.Logf("pushd assignment: bot A last_pushd_id=%d, bot B last_pushd_id=%d",
		queryLastPushdId(t, kA.DevAccount()), queryLastPushdId(t, kB.DevAccount()))

	// 두 봇 모두 pushd 세션 open(OnConnected) — 그래야 pushd 의 WriteMessage 가 push
	// 를 드롭하지 않는다. A 는 자기 메일을 받기 위해, B 는 "받지 않음"을 정확히
	// 입증하기 위해(open 인데도 안 옴) 둘 다 필요.
	kA.ReqPushdStatus()
	if err := kA.GetLastErr(); err != nil {
		t.Fatalf("bot A ReqPushdStatus: %v", err)
	}
	kB.ReqPushdStatus()
	if err := kB.GetLastErr(); err != nil {
		t.Fatalf("bot B ReqPushdStatus: %v", err)
	}

	// 메일은 A 에게만. 라우팅은 A 의 userId → A 의 last_pushd_id 로만 향한다.
	kA.ReqCheatMail(cms.FMailNo(1), "it-mailA", "body", "", 0)
	if err := kA.GetLastErr(); err != nil {
		t.Fatalf("bot A ReqCheatMail: %v", err)
	}

	// A 는 자기 NewMail 을 수신.
	assertEventually(t, 8*time.Second, "bot A receives its own NewMail event", func() error {
		kA.ReqFetchPushd(1)
		if err := kA.GetLastErr(); err != nil {
			return fmt.Errorf("A fetch: %w", err)
		}
		for _, ev := range kA.LastPushdEvents() {
			if ev.Category == cms.PushdCategoryGame && ev.Type == int8(cms.GameEventTypeNewMail) {
				return nil
			}
		}
		return fmt.Errorf("A: NewMail not among %d events", len(kA.LastPushdEvents()))
	})

	// B 는 NewMail 을 받아선 안 된다 — per-user 라우팅 격리. A 의 수신을 이미 확인한
	// 뒤이므로 전달 타이밍은 충분히 경과했다. B 의 long-poll 은 (있다면) refresh /
	// FetchTimeout 컨트롤 이벤트만 반환하고 게임 NewMail 은 없어야 한다.
	kB.ReqFetchPushd(1)
	if err := kB.GetLastErr(); err != nil {
		t.Fatalf("bot B fetch: %v", err)
	}
	for _, ev := range kB.LastPushdEvents() {
		if ev.Category == cms.PushdCategoryGame && ev.Type == int8(cms.GameEventTypeNewMail) {
			t.Fatalf("isolation violated: bot B received a NewMail game event meant for bot A")
		}
	}
	t.Logf("isolation OK: bot A received its NewMail; bot B did not")

	// 두 lobbyd 가 각자 node-id 킥 채널만 구독. per-account ack 채널 부재.
	rc := redis.NewClient(&redis.Options{Addr: "localhost:6379"})
	defer rc.Close()
	assertEventually(t, 5*time.Second, "per-node kick channels for both lobbyds", func() error {
		ctx, cancel := context.WithTimeout(context.Background(), time.Second)
		defer cancel()
		kickCh, err := rc.PubSubChannels(ctx, "lobbyd:kick:*").Result()
		if err != nil {
			return err
		}
		for _, want := range []string{"lobbyd:kick:1", "lobbyd:kick:2"} {
			if !slices.Contains(kickCh, want) {
				return fmt.Errorf("%s not subscribed; got %v", want, kickCh)
			}
		}
		confirmed, err := rc.PubSubChannels(ctx, "kick:confirmed:*").Result()
		if err != nil {
			return err
		}
		if len(confirmed) != 0 {
			return fmt.Errorf("per-account kick channel must not exist, got %v", confirmed)
		}
		return nil
	})

	t.Logf("I2: multi-lobbyd per-node kick channels + per-user RPC isolation across 2 pushd")
}
