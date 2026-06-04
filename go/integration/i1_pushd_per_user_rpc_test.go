//go:build integration

package integration

import (
	"context"
	"fmt"
	"slices"
	"strings"
	"testing"
	"time"

	"fs1/cms"
	"fs1/integration/harness"
	"fs1/lobbyd/gconf"

	"github.com/redis/go-redis/v9"
)

// TestI1_PushdPerUserRpcRouting — per-user pushd 알림이 Redis 펍섭이 아니라 owning
// pushd 로의 직접 RPC(japchae 방식)로 전달되는지를 실제 멀티-pushd 클러스터에서
// 봇 수신 측까지 E2E 로 검증한다.
//
// 흐름:
//  1. lobbyd 1 + pushd 2 boot. 봇 로그인 + registerChat → 2개 중 하나의 pushd 에
//     sticky 등록되고 users.last_pushd_id 에 owner nodeId 가 기록된다.
//  2. cheat 메일 생성 → 서버가 wmail.NotifyNewMail → SendNewMailNotification →
//     sendToUserPushd 가 last_pushd_id 로 owning pushd 의 /gameEvent 를 RPC.
//  3. 봇이 owning pushd 의 /fetch long-poll 로 그 NewMail 게임이벤트를 실제 수신.
//
// 검증 invariant:
//   - selectivity: DB 의 last_pushd_id 와 registerChat 응답의 PushdUrl 이 *같은*
//     pushd(2개 중 하나)를 가리킨다 — 알림이 옳은 노드로 라우팅됐다는 증거.
//   - 봇이 그 pushd 에서 Category=Game / Type=NewMail 이벤트를 수신 — 잘못된
//     pushd 로 갔다면 이 fetch 에는 없다.
//   - japchae 불변식: 메일을 보낸 뒤에도 per-user 펍섭 채널(notify:user:* /
//     game:user:*)이 0개 — per-user 전달은 펍섭이 아니라 RPC 이기 때문.
//   - 킥 불변식: kick 채널은 node-id 키(lobbyd:kick:{nodeId})만, 옛 per-account
//     ack 채널(kick:confirmed:{accountId})은 부재.
//
// gatewayd 는 불필요 — 봇이 lobbyd 에 직접 접속(cl.LobbydURL).
func TestI1_PushdPerUserRpcRouting(t *testing.T) {
	h := harness.New(t)
	defer h.Teardown()

	// pushd 2대 — per-user 라우팅의 selectivity(2개 중 옳은 pushd 선택)를 보이기 위함.
	cl := harness.SpawnCluster(t, h, harness.FClusterSpec{Lobbyds: 1, Pushds: 2})
	gconf.RequiredVersions[cms.ClientPlatformBot] = [3]int{1, 0, 0}

	k, err := harness.PrepareDevToPlayWithChat(cl.LobbydURL(0))
	if err != nil {
		t.Fatalf("PrepareDevToPlayWithChat: %v", err)
	}
	defer harness.RemoveKaijuFromDb(t, k)

	// --- owning pushd 결정 + selectivity 단언 ---
	// registerChat 이 SetUserLastPushdId 로 DB 에 기록한 owner nodeId. 2개 중 하나여야
	// 하고, 응답으로 받은 PushdUrl(chat 서비스 주소)과 같은 노드를 가리켜야 한다.
	pushdNodeId := queryLastPushdId(t, k.DevAccount())
	owningChatPort := 0
	for _, pi := range cl.PushdInfo {
		if pi.NodeId == pushdNodeId {
			owningChatPort = pi.ChatPort
		}
	}
	if owningChatPort == 0 {
		t.Fatalf("last_pushd_id=%d matches none of spawned pushds %+v", pushdNodeId, cl.PushdInfo)
	}
	pushdUrl, ok := k.PushdUrl()
	if !ok || !strings.Contains(pushdUrl, fmt.Sprintf(":%d", owningChatPort)) {
		t.Fatalf("PushdUrl %q does not point at owning pushd (nodeId=%d chatPort=%d) — DB and registerChat response disagree on owner",
			pushdUrl, pushdNodeId, owningChatPort)
	}
	t.Logf("owning pushd resolved: nodeId=%d chatPort=%d PushdUrl=%s", pushdNodeId, owningChatPort, pushdUrl)

	// pushd 세션 open — /status(OnConnected) 전에는 pushd 의 WriteMessage 가 Closed
	// 세션으로의 push 를 드롭한다. 실제 클라이언트도 register 후 fetch loop 진입 전에
	// /status 를 한 번 부른다. 메일 트리거보다 *먼저* 해야 NewMail 이 버퍼에 쌓인다.
	k.ReqPushdStatus()
	if err := k.GetLastErr(); err != nil {
		t.Fatalf("ReqPushdStatus: %v", err)
	}

	// --- 새 메일 트리거 → SendNewMailNotification → owning pushd /gameEvent RPC ---
	k.ReqCheatMail(cms.FMailNo(1), "it-"+k.DevAccount(), "body", "", 0)
	if err := k.GetLastErr(); err != nil {
		t.Fatalf("ReqCheatMail: %v", err)
	}

	// --- 봇이 owning pushd 의 /fetch long-poll 로 NewMail 게임이벤트 수신 ---
	// handleGameEvent 가 200 응답을 먼저 보내고 WriteMessage 를 그 직후에 하므로 약간의
	// 전달 지연이 있을 수 있다 → assertEventually 로 재시도. 메일이 잘못된 pushd 로
	// 갔다면 이 봇의 fetch 에는 영원히 NewMail 이 없다.
	assertEventually(t, 8*time.Second, "bot receives NewMail game event from owning pushd", func() error {
		k.ReqFetchPushd(1)
		if err := k.GetLastErr(); err != nil {
			return fmt.Errorf("ReqFetchPushd: %w", err)
		}
		for _, ev := range k.LastPushdEvents() {
			if ev.Category == cms.PushdCategoryGame && ev.Type == int8(cms.GameEventTypeNewMail) {
				return nil
			}
		}
		return fmt.Errorf("NewMail game event not among %d fetched events", len(k.LastPushdEvents()))
	})
	t.Logf("bot received NewMail game event via owning pushd %d", pushdNodeId)

	// --- 채널 키 불변식(Redis 직접 조회) ---
	rc := redis.NewClient(&redis.Options{Addr: "localhost:6379"})
	defer rc.Close()

	// (1) japchae 불변식: per-user 전달은 RPC 라 메일을 보낸 뒤에도 per-user 펍섭
	//     채널이 존재해선 안 된다.
	ctx, cancel := context.WithTimeout(context.Background(), 2*time.Second)
	defer cancel()
	for _, pat := range []string{"notify:user:*", "game:user:*"} {
		chs, err := rc.PubSubChannels(ctx, pat).Result()
		if err != nil {
			t.Fatalf("PUBSUB CHANNELS %s: %v", pat, err)
		}
		if len(chs) != 0 {
			t.Fatalf("per-user pubsub invariant violated — %s must be empty (per-user is RPC), got %v", pat, chs)
		}
	}

	// (2) 킥 불변식: node-id 키만(lobbyd:kick:{nodeId}). per-account ack 채널 부재.
	assertEventually(t, 5*time.Second, "kick uses node-id-only channel key", func() error {
		ctx, cancel := context.WithTimeout(context.Background(), time.Second)
		defer cancel()
		kickCh, err := rc.PubSubChannels(ctx, "lobbyd:kick:*").Result()
		if err != nil {
			return err
		}
		if !slices.Contains(kickCh, "lobbyd:kick:1") {
			return fmt.Errorf("lobbyd:kick:1 not subscribed; got %v", kickCh)
		}
		confirmed, err := rc.PubSubChannels(ctx, "kick:confirmed:*").Result()
		if err != nil {
			return err
		}
		if len(confirmed) != 0 {
			return fmt.Errorf("per-account kick channel kick:confirmed:* must not exist, got %v", confirmed)
		}
		return nil
	})

	t.Logf("I1: per-user RPC delivered to owning pushd; no per-user pubsub; kick node-id-only key")
}
