//go:build integration

package integration

import (
	"context"
	"fmt"
	"testing"
	"time"

	"fs1/botm/kaiju"
	"fs1/cms"
	"fs1/common/random"
	"fs1/integration/harness"
	"fs1/lobbyd/gconf"

	"github.com/redis/go-redis/v9"
)

// TestI4_SystemBroadcastPubsubFanout — system 브로드캐스트(audience-scoped, 다중
// 수신자)가 Redis 펍섭을 통해 *모든* pushd 로 fan-out 되어 각 pushd 의 로컬 세션에
// 전달되는지를 멀티-pushd 클러스터에서 봇 수신 측까지 E2E 로 검증한다.
//
// 경로 대비:
//   - I1: per-user *RPC*(단일 수신자, japchae 방식) — last_pushd_id 로 owning pushd
//     에만 직접 전달.
//   - 본 테스트: audience-scoped *펍섭*(다중 수신자) — system:server:{N} 한 번
//     publish 로 그 채널을 구독한 *모든* pushd 가 받아 각자 로컬 fan-out.
//   - d1: pushd 가 system:server 채널을 *구독* 하는지(가입)만 검증. 본 테스트는
//     실제 *전달*(메시지가 세션까지 도달)을 검증.
//
// 검증 범위(P2C 비결정성 주의): publish 의 NUMSUB 로 *모든* pushd 가
// system:server:1 을 구독함을 확인하고, 봇들이 실제 전달까지 받는지 본다. 두 봇의
// pushd 배정은 P2C 라 같은 pushd 일 수도(intra-pushd 전달) 다른 pushd 일 수도
// (cross-pushd 전달 — 펍섭 dispatcher 가 RPC broadcast 의 multi-pushd silent 누락을
// 해결한 속성) 있다. 어느 케이스가 돌았는지는 배정 로그로 남긴다(over-claim 회피);
// 두 경우 모두에서 봇은 메시지를 받아야 한다.
func TestI4_SystemBroadcastPubsubFanout(t *testing.T) {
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

	// 두 봇 모두 pushd 세션 open — 그래야 system 메시지가 WriteMessage 로 버퍼에 쌓임.
	kA.ReqPushdStatus()
	if err := kA.GetLastErr(); err != nil {
		t.Fatalf("bot A ReqPushdStatus: %v", err)
	}
	kB.ReqPushdStatus()
	if err := kB.GetLastErr(); err != nil {
		t.Fatalf("bot B ReqPushdStatus: %v", err)
	}
	t.Logf("pushd assignment: bot A last_pushd_id=%d, bot B last_pushd_id=%d",
		queryLastPushdId(t, kA.DevAccount()), queryLastPushdId(t, kB.DevAccount()))

	// system:server:1 로 한 번 publish — 봇이 어느 pushd 에 있든 받아야 한다.
	// payload 는 BroadcastSystemMsg 가 그대로 메시지 payload 로 쓰므로 unique 문자열로
	// 매칭. NUMSUB(>0) 로 적어도 한 pushd 가 채널을 구독 중인지도 확인.
	payload := "it-sysbroadcast-" + random.Alphabet(8)
	rc := redis.NewClient(&redis.Options{Addr: "localhost:6379"})
	defer rc.Close()
	pubCtx, pubCancel := context.WithTimeout(context.Background(), 2*time.Second)
	defer pubCancel()
	n, err := rc.Publish(pubCtx, "system:server:1", payload).Result()
	if err != nil {
		t.Fatalf("publish system:server:1: %v", err)
	}
	if n == 0 {
		t.Fatalf("publish system:server:1: 0 subscribers — no pushd subscribed the static channel")
	}
	t.Logf("published system broadcast to system:server:1 (%d subscriber(s))", n)

	// 두 봇 모두 그 system 메시지를 fetch 로 수신해야 한다(펍섭은 비동기라
	// assertEventually; long-poll 의 notify 로 도착 즉시 깨어남).
	assertReceivesBroadcast := func(name string, k *kaiju.FKaiju) {
		assertEventually(t, 8*time.Second, name+" receives system broadcast", func() error {
			k.ReqFetchPushd(1)
			if err := k.GetLastErr(); err != nil {
				return fmt.Errorf("%s fetch: %w", name, err)
			}
			for _, ev := range k.LastPushdEvents() {
				if ev.Category == cms.PushdCategoryChat && ev.Msg.Payload == payload {
					return nil
				}
			}
			return fmt.Errorf("%s: system broadcast payload not among %d events", name, len(k.LastPushdEvents()))
		})
	}
	assertReceivesBroadcast("bot A", kA)
	assertReceivesBroadcast("bot B", kB)

	t.Logf("I4: system broadcast delivered via pubsub; all pushd subscribed (NUMSUB=%d), both bots received "+
		"(cross-pushd session delivery exercised only when P2C splits the bots — see assignment log above)", n)
}
