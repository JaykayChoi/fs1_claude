package hub

import (
	"context"
	"encoding/json"
	"errors"
	"fs1/cms"
	"fs1/common/wredis"
	"fs1/common/zapper"
	"strconv"
	"strings"
	"sync"

	"github.com/redis/go-redis/v9"
)

// ErrDispatcherNotStarted — Start 가 호출되기 전 dispatcher 의 ref-count subscribe
// API 사용 시 반환. 단위 테스트는 fnDoSubscribe/fnDoUnsubscribe seam 으로 우회.
var ErrDispatcherNotStarted = errors.New("FPubSubDispatcher: not started")

// Phase D2-D6 — pushd 의 Pub/Sub 메시지 수신과 local fanout.
//
// notifier (lobbyd 측) 가 wredis.Publish 로 보낸 메시지를 pushd 가 받아 적절한
// local broadcast 함수로 라우팅. RPC 기반 broadcast 가 multi-pushd 에서 silent
// fan-out 누락 되던 문제 (`pickFirstLivePushd` walking-skeleton 한계) 를 해결.
//
// 채널 종류:
//   system:server:{N}          → BroadcastSystemMsg   (boot 정적 구독)
//   chat:global:server:{N}     → BroadcastChatMsg     (boot 정적 구독)
//   notify:user:{U}            → BroadcastPersonalSystemMsg  (Phase 후속 — 동적)
//   game:user:{U}              → BroadcastPersonalGameEvent (동적)
//   chat:guild:{G}             → BroadcastChatMsg     (Phase 후속 — ref-count 동적)
//
// 현재 walking-skeleton 은 정적 (system + global chat) 만 구독. 동적 구독
// (notify:user, chat:guild) 은 후속 sub-work 에서 추가.
//
// payload format:
//   system / notify:user — 그냥 string (BroadcastSystemMsg 의 payload 그대로)
//   chat:global / chat:guild — FMessage JSON
//
// 라우팅 함수 (BroadcastSystemMsg 등) 은 field 로 inject — 단위 테스트가 fake
// 주입 가능. NewFPubSubDispatcher 의 default 는 real hub 함수.

// Channel name prefix — handleMessage 가 dispatch 분기.
const (
	channelPrefixSystem    = "system:server:"
	channelPrefixChatGlbl  = "chat:global:server:"
	channelPrefixNotifyUsr  = "notify:user:"
	channelPrefixGameUser   = "game:user:"
	channelPrefixChatGuild  = "chat:guild:"
)

type FPubSubDispatcher struct {
	pubsub *redis.PubSub
	stop   chan struct{}
	done   chan struct{}

	// 동적 구독 ref-count (notify:user, chat:guild 채널).
	// 정적 채널 (system, chat:global) 은 Start 시 카운트 1 로 초기화 후 변경되지
	// 않는다 — naming prefix 가 분리돼있어 동적 API 와 충돌 없음.
	mu            sync.Mutex
	subscribedSet map[string]int

	// 라우팅 함수 (DI seam — 단위 테스트가 fake 로 swap 가능).
	routeSystem    func(payload string)
	routeChat      func(m *FMessage)
	routePersonal  func(userId cms.FUserId, payload string)
	routeGameEvent func(userId cms.FUserId, payload string)

	// 실제 Redis subscribe/unsubscribe 의 DI seam — 단위 테스트가 wredis 의존
	// 없이 ref-count 로직만 검증할 수 있게 한다. nil 이면 d.pubsub 의 실제 호출
	// 로 fallback (운영 경로). 테스트는 NewFPubSubDispatcher 후 직접 swap.
	fnDoSubscribe   func(channels ...string) error
	fnDoUnsubscribe func(channels ...string) error
}

// NewFPubSubDispatcher 가 default real-hub routing 으로 인스턴스 생성. 테스트는
// 생성 후 route* field 를 직접 fake 로 교체.
func NewFPubSubDispatcher() *FPubSubDispatcher {
	return &FPubSubDispatcher{
		stop:          make(chan struct{}),
		done:          make(chan struct{}),
		subscribedSet: make(map[string]int),
		routeSystem:    BroadcastSystemMsg,
		routeChat:      BroadcastChatMsg,
		routePersonal:  BroadcastPersonalSystemMsg,
		routeGameEvent: BroadcastPersonalGameEvent,
	}
}

// Start 가 정적 채널 (system + global chat per server) 구독 + dispatcher
// goroutine 시작. serverIds 가 비어있으면 noop (test 환경).
func (d *FPubSubDispatcher) Start(serverIds []int) error {
	if len(serverIds) == 0 {
		zapper.Warn("FPubSubDispatcher.Start: no serverIds — no static channels subscribed")
		close(d.done)
		return nil
	}
	channels := make([]string, 0, 2*len(serverIds))
	for _, sid := range serverIds {
		channels = append(channels,
			wredis.ChannelSystem(sid),
			wredis.ChannelChatGlobalServer(sid))
	}
	ps, err := wredis.Subscribe(channels...)
	if err != nil {
		close(d.done)
		return err
	}
	d.pubsub = ps
	d.mu.Lock()
	for _, ch := range channels {
		d.subscribedSet[ch]++
	}
	d.mu.Unlock()
	go d.dispatchLoop()
	zapper.Info("FPubSubDispatcher started", "Channels", channels)
	return nil
}

// Stop 이 dispatcher goroutine 종료 신호 + drain.
//
// 동시성: subscribeRef/unsubscribeRef 가 d.mu 를 잡고 d.pubsub 의 Subscribe/
// Unsubscribe 를 호출하는 동안 Stop 이 d.pubsub.Close 를 부르면 go-redis 의 내부
// state 와 race. Close 호출도 d.mu 아래 두어 직렬화 — in-flight subscribe 가
// 끝난 뒤 close. close(d.stop) 은 mu 밖에서 먼저 — dispatchLoop 의 select
// 가 즉시 종료 신호를 받도록.
func (d *FPubSubDispatcher) Stop() {
	select {
	case <-d.stop:
		// already stopped
		return
	default:
		close(d.stop)
	}
	d.mu.Lock()
	if d.pubsub != nil {
		_ = d.pubsub.Close()
	}
	d.mu.Unlock()
	<-d.done
}

func (d *FPubSubDispatcher) dispatchLoop() {
	defer close(d.done)
	if d.pubsub == nil {
		return
	}
	ch := d.pubsub.Channel()
	for {
		select {
		case <-d.stop:
			return
		case msg, ok := <-ch:
			if !ok {
				return
			}
			d.handleMessage(msg.Channel, msg.Payload)
		}
	}
}

// handleMessage 가 채널 이름 prefix 로 종류 판별 + payload 라우팅. 외부에서
// 호출 가능 — 단위 테스트가 PubSub 우회하고 직접 호출.
func (d *FPubSubDispatcher) handleMessage(channel, payload string) {
	switch {
	case strings.HasPrefix(channel, channelPrefixSystem):
		d.routeSystem(payload)
	case strings.HasPrefix(channel, channelPrefixChatGlbl):
		m, err := decodeChatPayload(payload)
		if err != nil {
			zapper.Warn("FPubSubDispatcher: bad chat:global payload",
				"Channel", channel, "Error", err)
			return
		}
		d.routeChat(m)
	case strings.HasPrefix(channel, channelPrefixChatGuild):
		m, err := decodeChatPayload(payload)
		if err != nil {
			zapper.Warn("FPubSubDispatcher: bad chat:guild payload",
				"Channel", channel, "Error", err)
			return
		}
		d.routeChat(m)
	case strings.HasPrefix(channel, channelPrefixNotifyUsr):
		userIdStr := strings.TrimPrefix(channel, channelPrefixNotifyUsr)
		userId, err := strconv.Atoi(userIdStr)
		if err != nil {
			zapper.Warn("FPubSubDispatcher: bad notify:user channel suffix",
				"Channel", channel, "Error", err)
			return
		}
		d.routePersonal(cms.FUserId(userId), payload)
	case strings.HasPrefix(channel, channelPrefixGameUser):
		userIdStr := strings.TrimPrefix(channel, channelPrefixGameUser)
		userId, err := strconv.Atoi(userIdStr)
		if err != nil {
			zapper.Warn("FPubSubDispatcher: bad game:user channel suffix",
				"Channel", channel, "Error", err)
			return
		}
		zapper.Info("[DBG-MAIL-5] dispatcher.handleMessage: game:user message arrived",
			"Channel", channel, "UserId", userId, "Payload", payload)
		d.routeGameEvent(cms.FUserId(userId), payload)
	default:
		zapper.Warn("FPubSubDispatcher: unknown channel — no router", "Channel", channel)
	}
}

func decodeChatPayload(payload string) (*FMessage, error) {
	var m FMessage
	if err := json.Unmarshal([]byte(payload), &m); err != nil {
		return nil, err
	}
	return &m, nil
}

// --- D3: 동적 채널 ref-count subscribe API ---
//
// 여러 사용자가 같은 pushd 에 붙어 있을 때 동일 길드 채널을 중복 구독하지 않도록
// ref-count. 사용자 알림 채널 (notify:user) 은 1:1 이라 ref-count 가 보통 1 이지만
// dup-login 등 잠시 중복 가능한 케이스를 대비해 동일한 ref-count 경로를 사용한다.
//
// 호출자 책임:
//   - register 성공 시 SubscribeUser, unregister 직전 UnsubscribeUser.
//   - guild join 시 SubscribeGuild, leave 시 UnsubscribeGuild.
// 실패 시 ref-count 는 변경되지 않음 (rollback) — caller 는 에러를 무시하거나
// retry.

// SubscribeUser — `notify:user:{userId}` 채널 ref-count 증가. 첫 증가 시 실제
// Redis SUBSCRIBE.
func (d *FPubSubDispatcher) SubscribeUser(userId cms.FUserId) error {
	return d.subscribeRef(wredis.ChannelNotifyUser(int64(userId)))
}

// UnsubscribeUser — `notify:user:{userId}` ref-count 감소. 0 도달 시 실제 Redis
// UNSUBSCRIBE + map entry 제거.
func (d *FPubSubDispatcher) UnsubscribeUser(userId cms.FUserId) error {
	return d.unsubscribeRef(wredis.ChannelNotifyUser(int64(userId)))
}

// SubscribeGuild — `chat:guild:{guildId}` 채널 ref-count 증가.
func (d *FPubSubDispatcher) SubscribeGuild(guildId cms.FGuildId) error {
	return d.subscribeRef(wredis.ChannelChatGuild(int64(guildId)))
}

// UnsubscribeGuild — `chat:guild:{guildId}` ref-count 감소.
func (d *FPubSubDispatcher) UnsubscribeGuild(guildId cms.FGuildId) error {
	return d.unsubscribeRef(wredis.ChannelChatGuild(int64(guildId)))
}

// SubscribeGameUser — `game:user:{userId}` 채널 ref-count 증가. 첫 증가 시 실제
// Redis SUBSCRIBE.
func (d *FPubSubDispatcher) SubscribeGameUser(userId cms.FUserId) error {
	return d.subscribeRef(wredis.ChannelGameUser(int64(userId)))
}

// UnsubscribeGameUser — `game:user:{userId}` ref-count 감소. 0 도달 시 실제 Redis
// UNSUBSCRIBE + map entry 제거.
func (d *FPubSubDispatcher) UnsubscribeGameUser(userId cms.FUserId) error {
	return d.unsubscribeRef(wredis.ChannelGameUser(int64(userId)))
}

// subscribeRef — ref-count 증가. 첫 증가일 때만 실제 Redis subscribe.
// doSubscribe 실패 시 ref-count 미증가 (rollback semantics).
//
// 동시성: lock 을 doSubscribe 호출 동안 잡는다. Redis SUBSCRIBE 는 비동기 명령
// 으로 빠르게 반환되므로 contention 영향은 미미하다. 반대로 lock 을 풀면
// "subscribeRef 가 cnt=0 → doSubscribe 사이에 unsubscribeRef 가 cnt=0 보고 no-op"
// 같은 race 가 발생한다.
func (d *FPubSubDispatcher) subscribeRef(channel string) error {
	d.mu.Lock()
	defer d.mu.Unlock()
	if cnt := d.subscribedSet[channel]; cnt > 0 {
		d.subscribedSet[channel] = cnt + 1
		return nil
	}
	if err := d.doSubscribe(channel); err != nil {
		return err
	}
	d.subscribedSet[channel] = 1
	return nil
}

// unsubscribeRef — ref-count 감소. 마지막 (cnt==1) 일 때만 실제 Redis unsubscribe.
// 구독 안 된 채널 unsubscribe 는 warn + no-op (logout race 등 정상 동작 가능).
func (d *FPubSubDispatcher) unsubscribeRef(channel string) error {
	d.mu.Lock()
	defer d.mu.Unlock()
	cnt := d.subscribedSet[channel]
	if cnt == 0 {
		zapper.Warn("FPubSubDispatcher.unsubscribeRef: channel not subscribed",
			"Channel", channel)
		return nil
	}
	if cnt > 1 {
		d.subscribedSet[channel] = cnt - 1
		return nil
	}
	// cnt == 1: 마지막 참조 — Redis 에 실제 UNSUBSCRIBE.
	if err := d.doUnsubscribe(channel); err != nil {
		return err
	}
	delete(d.subscribedSet, channel)
	return nil
}

// doSubscribe / doUnsubscribe — Redis 라운드트립 차단이 login 흐름 전체를 멈추지
// 않도록 wredis.SubscribeConfirmationTimeout (1s) 와 동일 limit 적용. Redis wedged
// 시 subscribeRef caller 가 bounded latency 에 에러 반환받고 운영자가 인지 가능.
func (d *FPubSubDispatcher) doSubscribe(channels ...string) error {
	if d.fnDoSubscribe != nil {
		return d.fnDoSubscribe(channels...)
	}
	if d.pubsub == nil {
		return ErrDispatcherNotStarted
	}
	ctx, cancel := context.WithTimeout(context.Background(), wredis.SubscribeConfirmationTimeout)
	defer cancel()
	return d.pubsub.Subscribe(ctx, channels...)
}

func (d *FPubSubDispatcher) doUnsubscribe(channels ...string) error {
	if d.fnDoUnsubscribe != nil {
		return d.fnDoUnsubscribe(channels...)
	}
	if d.pubsub == nil {
		return ErrDispatcherNotStarted
	}
	ctx, cancel := context.WithTimeout(context.Background(), wredis.SubscribeConfirmationTimeout)
	defer cancel()
	return d.pubsub.Unsubscribe(ctx, channels...)
}
