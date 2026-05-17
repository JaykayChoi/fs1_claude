//go:build integration

package integration

import (
	"context"
	"fmt"
	"testing"
	"time"

	"fs1/integration/harness"

	"github.com/redis/go-redis/v9"
)

// TestD1_PushdStaticChannelSubscription — D1 시나리오.
//
// 검증 invariant:
//   - pushd 가 default `serverIds=[1]` 로 boot 시 `chat:global:server:1`,
//     `system:server:1` 2 채널 정적 구독
//   - Redis 의 `PUBSUB NUMSUB` 명령으로 각 채널의 구독자 수 직접 query —
//     구독 채널은 >=1, 미구독 (`system:server:99`, `chat:global:server:99`) 은 0
//
// 본 시나리오는 pushd boot-time 정적 채널 구독 contract (Phase D4) 의 가드.
// 단위 테스트 (`pubsub_dispatcher_test.go`) 가 dispatcher 의 4-way fanout 을
// 검증하지만 실 wredis subscribe 가 boot path 에서 호출되는지는 본 통합 테스트가
// 첫 가드.
//
// multi-serverIds (e.g. [1,2,3]) 검증은 viper 의 env var → string-slice override
// 가 walking-skeleton 의 config loader 에서 동작 안 함. 운영 환경에선 env yml
// 또는 local.yml 로 override 하지만 test 가 cwd config 를 mutate 할 수 없음.
// 본 시나리오는 default 단일-server 케이스만 검증 — multi-server 확장은
// harness 의 config-override 기능 추가 후 후속 시나리오로.
func TestD1_PushdStaticChannelSubscription(t *testing.T) {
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
	h.Spawn("pushd-10", bins.Pushd,
		[]string{
			fmt.Sprintf("PD_CHAT_BINDADDR=:%d", pushdChat),
			fmt.Sprintf("PD_NOTIFY_BINDADDR=:%d", pushdNoti),
			fmt.Sprintf("PD_PREFERENCE_BINDADDR=:%d", pushdPref),
			fmt.Sprintf("PD_SQFLAKE_NODEID=%d", pushdNodeId),
			// PD_SERVERIDS env override 는 viper string-slice 에서 동작 X.
			// default.yml 의 `serverIds: [1]` 그대로.
		},
		fmt.Sprintf("http://127.0.0.1:%d/health", pushdChat),
		15*time.Second,
	)

	rc := redis.NewClient(&redis.Options{Addr: "localhost:6379"})
	defer rc.Close()

	// exact-set assertion — `PUBSUB CHANNELS` 로 dev Redis 전체의 system:* 와
	// chat:global:server:* 채널 list 를 받아 정확 매칭. lower-bound (>=1) 만
	// 검증하면 다른 subscriber (또 다른 test, 또는 ad-hoc tooling) 가 채널
	// 잡고 있어도 false positive — 본 test 가 pushd 의 **selective subscription**
	// invariant 를 정확히 검증하려면 exact-set.
	wantChannels := map[string]bool{
		"system:server:1":      true,
		"chat:global:server:1": true,
	}

	assertEventually(t, 10*time.Second, "pushd subscribes exact channel set", func() error {
		// fresh ctx per poll — outer ctx 가 expire 하면 후속 query 모두 fail.
		ctx, cancel := context.WithTimeout(context.Background(), 1*time.Second)
		defer cancel()
		// 두 prefix 의 채널 union — pushd 가 register 하는 정확한 영역만 검사.
		// guild/notify 채널은 dynamic subscription 이라 register 안 한 상태에선
		// 0 개여야 함.
		sysCh, err := rc.PubSubChannels(ctx, "system:server:*").Result()
		if err != nil {
			return fmt.Errorf("PUBSUB CHANNELS system: %w", err)
		}
		chatCh, err := rc.PubSubChannels(ctx, "chat:global:server:*").Result()
		if err != nil {
			return fmt.Errorf("PUBSUB CHANNELS chat:global: %w", err)
		}
		got := map[string]bool{}
		for _, c := range sysCh {
			got[c] = true
		}
		for _, c := range chatCh {
			got[c] = true
		}
		// exact set 비교.
		for c := range wantChannels {
			if !got[c] {
				return fmt.Errorf("expected channel %q not subscribed; got %v", c, got)
			}
		}
		for c := range got {
			if !wantChannels[c] {
				return fmt.Errorf("unexpected channel %q subscribed (not in pushd serverIds); want exactly %v", c, wantChannels)
			}
		}
		return nil
	})

	t.Logf("D1 static channel subscription: pushd subscribed exact set %v", wantChannels)
}
