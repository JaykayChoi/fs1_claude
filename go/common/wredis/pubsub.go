package wredis

import (
	"context"
	"fmt"
	"strconv"
	"time"

	"github.com/redis/go-redis/v9"
)

// SubscribeConfirmationTimeout — Subscribe 의 첫 confirmation drain 에 적용되는
// 한도. Redis 가 wedged / half-open / failover-중일 때 ps.Receive 가 영구 블록
// 되는 것을 막는다. 1s 는 정상 Redis 의 라운드트립 (보통 <1ms) 대비 충분히 길고,
// 장애 상황에서는 caller 에게 빠르게 에러를 돌려준다 (login latency 보호).
var SubscribeConfirmationTimeout = 1 * time.Second

// Phase A-full walking-skeleton — Pub/Sub helpers + channel naming.
//
// 적용 시나리오:
//   1. lobbyd 가 cross-node dup-login 감지 시 대상 노드의 ChannelLobbydKickNode
//      로 req publish → 그 lobbyd 가 자기 채널을 subscribe + Kickout 후 요청자
//      노드의 ChannelLobbydKickNode 로 ack publish (req/ack 는 payload type 으로 구분).
//   2. 길드 chat 은 ChannelChatGuild(guildId), 글로벌 chat 은 ChannelChatGlobalServer.
//   3. 시스템 broadcast 는 ChannelSystem(serverId).
//
// per-user push (개인 메시지 / 게임 이벤트) 는 펍섭이 아니라 owning pushd 로 직접
// RPC 한다 (japchae 방식) — 채널 키에 userId 를 넣지 않는다. GO_RULE.md 참고.
//
// 가벼운 wrapper 만 제공 — caller 가 JSON marshal/unmarshal 및 retry 정책을 결정.
//
// Sentinel/Cluster 지원은 단일-mode 의 NewClient 가 UniversalClient 반환 — 향후
// FConfig 에 SentinelAddrs 가 추가되면 Pub/Sub 코드 변경 없이 동작.

// Channel name builders — magic string 일관성 유지를 위해 helper 로 노출.
// 형식: "<scope>:<key>:<id>" — Redis 모니터링 시 패턴 매칭이 쉽도록.
// ChannelLobbydKickNode — per-node dup-login kick channel. 각 lobbyd 는 자기 노드
// 채널만 subscribe 하고, kick 요청은 TARGET 노드의 채널로 publish 한다. 따라서 그
// 대상 노드만 메시지를 받는다 (broadcast 아님, point-to-point). 죽은 대상은 구독자
// 0 명 — publisher 가 PublishCount 로 감지해 ack 대기 없이 즉시 단락한다.
func ChannelLobbydKickNode(nodeId int) string {
	return "lobbyd:kick:" + strconv.Itoa(nodeId)
}

func ChannelChatGuild(guildId int64) string {
	return "chat:guild:" + strconv.FormatInt(guildId, 10)
}

func ChannelChatGlobalServer(serverId int) string {
	return "chat:global:server:" + strconv.Itoa(serverId)
}

func ChannelSystem(serverId int) string {
	return "system:server:" + strconv.Itoa(serverId)
}

// Publish 가 channel 에 payload 를 publish. Subscriber 가 0명일 수 있으나 (caller
// 가 의미상 알아야 함) Publish 자체는 0 반환으로 정상 처리. SubscriberCount 가
// 필요하면 PublishCount 사용.
func Publish(channel, payload string) error {
	if gClient == nil {
		return fmt.Errorf("wredis: Init not called")
	}
	return gClient.Publish(context.Background(), channel, payload).Err()
}

// PublishCount 가 publish 후 수신자 수 반환 (Redis PUBLISH 의 return 값).
// caller 가 "정말로 누군가 구독 중이었는지" 를 알아야 할 때 사용 (e.g. kick
// 대상 lobbyd 가 사라진 경우 0).
func PublishCount(channel, payload string) (int64, error) {
	if gClient == nil {
		return 0, fmt.Errorf("wredis: Init not called")
	}
	return gClient.Publish(context.Background(), channel, payload).Result()
}

// Subscribe 가 채널들에 구독 — 반환된 *redis.PubSub.Channel() 로 메시지 수신.
// caller 는 defer pubsub.Close() 로 cleanup 필요.
//
// 사용:
//
//	pubsub := wredis.Subscribe("lobbyd:kick")
//	defer pubsub.Close()
//	for msg := range pubsub.Channel() {
//	    handle(msg.Payload)
//	}
func Subscribe(channels ...string) (*redis.PubSub, error) {
	if gClient == nil {
		return nil, fmt.Errorf("wredis: Init not called")
	}
	ps := gClient.Subscribe(context.Background(), channels...)
	// 첫 Receive 는 subscribe-confirmation message (e.g. *Subscription).
	// 호출자가 신경쓰지 않도록 미리 drain — 이후 Channel() 에 들어오는 건
	// 데이터 메시지뿐. SubscribeConfirmationTimeout 으로 가드 — Redis 가
	// 끊긴 상태에서 lobbyd 부팅이나 KickPrevLobbydAndWait 가 영구 블록되는
	// 것을 막는다.
	ctx, cancel := context.WithTimeout(context.Background(), SubscribeConfirmationTimeout)
	defer cancel()
	if _, err := ps.Receive(ctx); err != nil {
		_ = ps.Close()
		return nil, fmt.Errorf("wredis Subscribe receive confirmation: %w", err)
	}
	return ps, nil
}
