//go:build integration

package integration

import (
	"context"
	"fmt"
	"testing"
	"time"

	"fs1/cms"
	"fs1/integration/harness"
	"fs1/lobbyd/gconf"

	"github.com/redis/go-redis/v9"
)

// TestI6_PushdOwnershipLazySelfHeal — sweep 제거 후의 lazy 소유권 모델을 pushd 쪽에서
// E2E 로 검증한다. realmd 의 주기 ownership cleanup(sweep)을 없앴으므로, dead pushd 를
// 가리키는 stale last_pushd_id 는 다음 둘로만 처리된다:
//   - per-user RPC(sendToUserPushd)가 resolve 실패 시 best-effort drop,
//   - 다음 registerChat 의 pickPushdForUser 가 live pushd 로 overwrite(self-heal).
//
// 시나리오:
//  1. lobbyd 1 + pushd 2. 봇 로그인 + registerChat → last_pushd_id = 살아있는 pushd.
//  2. last_pushd_id 를 *등록된 적 없는* dead 노드(997)로 강제 — sweep 없이 stale 인
//     ownership 을 결정적으로 재현.
//  3. 메일 트리거 → SendNewMailNotification → sendToUserPushd 가 997 resolve 실패 →
//     best-effort drop. cheat 메일 자체는 성공해야 한다(알림은 best-effort).
//  4. 봇 재-registerChat → pickPushdForUser 가 997 not-live 확인 → live pushd 로 fresh
//     pick → last_pushd_id self-heal.
//  5. heal 후 per-user 전달이 다시 동작(봇이 NewMail 수신).
//
// 이 테스트는 삭제된 e3(realmd backlog recovery, sweep 기반)가 보던 "dead 노드 stale
// ownership" 시나리오를, sweep 없는 lazy 모델로 대체 커버한다.
func TestI6_PushdOwnershipLazySelfHeal(t *testing.T) {
	h := harness.New(t)
	defer h.Teardown()

	cl := harness.SpawnCluster(t, h, harness.FClusterSpec{Lobbyds: 1, Pushds: 2})
	gconf.RequiredVersions[cms.ClientPlatformBot] = [3]int{1, 0, 0}

	k, err := harness.PrepareDevToPlayWithChat(cl.LobbydURL(0))
	if err != nil {
		t.Fatalf("PrepareDevToPlayWithChat: %v", err)
	}
	defer harness.RemoveKaijuFromDb(t, k)

	orig := queryLastPushdId(t, k.DevAccount())
	if orig != 10 && orig != 11 {
		t.Fatalf("after registerChat: last_pushd_id=%d, want one of spawned pushds {10,11}", orig)
	}
	t.Logf("initial owning pushd: %d", orig)

	// --- 2. stale 소유권 재현: 등록된 적 없는 dead 노드로 강제 ---
	const deadPushd = 997
	forceUserLastPushdId(t, k.DevAccount(), deadPushd)

	// --- 3. dead-node 소유자에게 per-user 알림: best-effort drop, 메일 흐름은 정상 ---
	k.ReqCheatMail(cms.FMailNo(1), "it-"+k.DevAccount()+"-1", "body", "", 0)
	if err := k.GetLastErr(); err != nil {
		t.Fatalf("ReqCheatMail with stale(dead) last_pushd_id should still succeed (notification best-effort): %v", err)
	}

	// japchae 불변식: drop 경로에서도 per-user 펍섭 채널은 생기지 않는다.
	rc := redis.NewClient(&redis.Options{Addr: "localhost:6379"})
	defer rc.Close()
	ctx, cancel := context.WithTimeout(context.Background(), 2*time.Second)
	defer cancel()
	for _, pat := range []string{"notify:user:*", "game:user:*"} {
		chs, err := rc.PubSubChannels(ctx, pat).Result()
		if err != nil {
			t.Fatalf("PUBSUB CHANNELS %s: %v", pat, err)
		}
		if len(chs) != 0 {
			t.Fatalf("per-user pubsub invariant violated — %s must be empty, got %v", pat, chs)
		}
	}

	// --- 4. lazy self-heal: 재-registerChat 이 dead id 를 live pushd 로 overwrite ---
	k.ReqRegisterChat()
	if err := k.GetLastErr(); err != nil {
		t.Fatalf("re-registerChat (self-heal): %v", err)
	}
	healed := queryLastPushdId(t, k.DevAccount())
	if healed == deadPushd {
		t.Fatalf("last_pushd_id still %d — pickPushdForUser did not self-heal off the dead node", deadPushd)
	}
	if healed != 10 && healed != 11 {
		t.Fatalf("healed last_pushd_id=%d, want a live spawned pushd {10,11}", healed)
	}
	t.Logf("self-heal OK: last_pushd_id %d(dead) → %d(live)", deadPushd, healed)

	// --- 5. heal 후 per-user 전달이 다시 동작 ---
	k.ReqPushdStatus()
	if err := k.GetLastErr(); err != nil {
		t.Fatalf("ReqPushdStatus on healed pushd: %v", err)
	}
	k.ReqCheatMail(cms.FMailNo(1), "it-"+k.DevAccount()+"-2", "body", "", 0)
	if err := k.GetLastErr(); err != nil {
		t.Fatalf("ReqCheatMail post-heal: %v", err)
	}
	assertEventually(t, 8*time.Second, "bot receives NewMail after self-heal", func() error {
		k.ReqFetchPushd(1)
		if err := k.GetLastErr(); err != nil {
			return fmt.Errorf("fetch: %w", err)
		}
		for _, ev := range k.LastPushdEvents() {
			if ev.Category == cms.PushdCategoryGame && ev.Type == int8(cms.GameEventTypeNewMail) {
				return nil
			}
		}
		return fmt.Errorf("NewMail not among %d events", len(k.LastPushdEvents()))
	})

	t.Logf("I6: stale dead-node last_pushd_id dropped notification best-effort; re-registerChat healed to live pushd %d; delivery works post-heal", healed)
}
