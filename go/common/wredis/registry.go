package wredis

import (
	"context"
	"errors"
	"fmt"
	"log"
	"strconv"
	"sync"
	"time"

	"github.com/redis/go-redis/v9"
)

// wredis 는 logging framework (zapper) 비의존 — 테스트 환경에서 zapper.gIdGen
// 초기화 없이도 동작해야 함. 패키지 내부 진단 메시지는 stdlib log 로 stderr 출력.
// 호출자 측에서 필요하면 zapper 로 wrap 가능 (e.g. heartbeat-fail 카운터).

// Service registry — Redis hash entry per (serviceType, nodeId) with TTL.
// Each entry stores fields: addr, ccu, ver, lastHeartbeat (unix seconds).
// Heartbeat goroutine refreshes the entry every HeartbeatPeriod; entries
// expire after RegistryTTL of no refresh.
//
// Service type conventions:
//   "lobbyd"       — UserBindAddr (clients connect for game API)
//   "pushd"        — ChatSvcConfig.BindAddr (clients long-poll for chat)
//   "pushd-notify" — NotiSvcConfig.BindAddr (lobbyd→pushd internal RPC,
//                    /register, /unregister, /changeProfile 등). pushd 는
//                    같은 nodeId 로 "pushd" 와 "pushd-notify" 양쪽에 등록.
//                    이렇게 분리하여 client-facing URL 과 internal RPC URL
//                    이 다른 포트에서 동작하도록 한다.
//
// Walking-skeleton scope (Phase A0): direct SCAN+HGETALL with freshness
// filter. Phase A full will add last-known-good cache for Redis outages
// and Lua-based eviction (realmd).

// Service type constants — magic-string 일관성. 새 service 추가 시 여기에 const.
const (
	ServiceTypeLobbyd      = "lobbyd"
	ServiceTypePushd       = "pushd"
	ServiceTypePushdNotify = "pushd-notify"
)

const (
	// RegistryTTL is how long a heartbeat entry is considered fresh. After
	// this window, the entry is filtered out of ListLive results and Redis
	// will EXPIRE the key naturally.
	RegistryTTL = 30 * time.Second

	// HeartbeatPeriod is how often a registered node re-writes its entry.
	// Must be < RegistryTTL/2 for safety; default 3x margin.
	HeartbeatPeriod = 10 * time.Second
)

// FNodeInfo is the parsed view of one registry entry.
type FNodeInfo struct {
	NodeId        int
	Addr          string
	Ccu           int32
	Ver           string
	LastHeartbeat int64 // unix seconds
}

// FRegistration — Register 의 반환 핸들. Stop 으로 entry 삭제 + heartbeat 종료,
// FailSignal 로 heartbeat 가 임계 횟수 연속 실패했을 때 (gHeartbeatFailThreshold
// > 0 인 경우) 알림 수신. FailSignal 은 한 번만 close 되며 (close-once via
// sync.Once), 임계 도달 후 추가 실패는 panic 없이 그대로 흐른다. caller 는 select
// 로 받아 graceful self-shutdown 트리거 등에 사용.
//
// Future fields 가 추가될 때 caller 시그니처가 변경되지 않도록 struct return 채택.
type FRegistration struct {
	Stop       func()
	FailSignal <-chan struct{}
}

// Register adds (or refreshes) a registry entry for {serviceType, nodeId} and
// spawns a heartbeat goroutine. The returned Stop function MUST be called on
// graceful shutdown to delete the entry promptly (TTL is the safety net for
// non-graceful exits).
//
// ccuFn is read on every heartbeat to reflect current load.
//
// FailSignal: heartbeat write 가 gHeartbeatFailThreshold (Init 시 cfg 에서 캡처)
// 연속 횟수만큼 실패하면 close. threshold=0 (zero value, default) 면 어떤 실패에도
// close 안 함 — pushd/gatewayd 는 opt-out, lobbyd 는 opt-in (3 권장). 성공이 한 번
// 들어오면 counter 0 으로 reset (3-strikes-in-a-row, 누적 아님).
func Register(serviceType string, nodeId int, addr, ver string, ccuFn func() int32) (*FRegistration, error) {
	if gClient == nil {
		return nil, fmt.Errorf("wredis: Init not called")
	}
	if err := writeEntry(serviceType, nodeId, addr, ver, ccuFn()); err != nil {
		return nil, err
	}

	stopCh := make(chan struct{})
	failSignal := make(chan struct{})
	var failOnce sync.Once
	closeFailSignal := func() { failOnce.Do(func() { close(failSignal) }) }

	// gHeartbeatFailThreshold 의 read 를 lock 안에서 capture — Init (writer) 와의
	// race 방지. 캡처 후 goroutine 에 값으로 전달되므로 더 이상 global 안 읽음.
	gMu.RLock()
	threshold := gHeartbeatFailThreshold
	gMu.RUnlock()

	go heartbeatLoop(serviceType, nodeId, addr, ver, ccuFn, stopCh, closeFailSignal, threshold)

	// stop 의 전체 본문이 한 번만 실행 — defer chain 에서 같은 stop 이 outer/inner
	// 양쪽에 걸려있어도 `unregister` Redis round-trip 이 한 번. sync.Once 로 감싸야
	// 하는 이유: select-default 로만 막으면 close(stopCh) 는 dedup 되지만 unregister
	// 는 매 호출마다 실행돼 wasted call 이 된다.
	var stopOnce sync.Once
	stop := func() {
		stopOnce.Do(func() {
			close(stopCh)
			if err := unregister(serviceType, nodeId); err != nil {
				log.Printf("[wredis] unregister failed (TTL fallback applies): service=%s nodeId=%d err=%v",
					serviceType, nodeId, err)
			}
		})
	}
	return &FRegistration{Stop: stop, FailSignal: failSignal}, nil
}

// fHeartbeatFailTracker — heartbeat write 결과를 연속 실패 횟수로 추적. 임계 도달
// 시 closeFailSignal 한 번 호출. 분리된 struct 라 단위 테스트가 Redis 없이 정책
// 검증 가능 (heartbeatLoop 의 Redis 라운드트립과 ticker 의존성 우회).
//
// 동시성: heartbeatLoop 의 단일 goroutine 에서만 호출. 외부 sync 없이 다중 writer
// 가 호출하면 consecutive counter race — 그런 사용 패턴은 추가하지 말 것. close-
// once 자체는 closeFailSignal 의 sync.Once 가 보장.
type fHeartbeatFailTracker struct {
	threshold       int
	consecutive     int
	closeFailSignal func()
}

func (t *fHeartbeatFailTracker) onSuccess() {
	t.consecutive = 0
}

func (t *fHeartbeatFailTracker) onFailure() {
	t.consecutive++
	if t.threshold > 0 && t.consecutive >= t.threshold {
		// FailSignal 한 번만 close — closeFailSignal 자체가 sync.Once 로 보호됨.
		t.closeFailSignal()
	}
}

func heartbeatLoop(serviceType string, nodeId int, addr, ver string, ccuFn func() int32, stopCh <-chan struct{}, closeFailSignal func(), threshold int) {
	t := time.NewTicker(HeartbeatPeriod)
	defer t.Stop()
	tracker := &fHeartbeatFailTracker{
		threshold:       threshold,
		closeFailSignal: closeFailSignal,
	}
	for {
		select {
		case <-stopCh:
			return
		case <-t.C:
			if err := writeEntry(serviceType, nodeId, addr, ver, ccuFn()); err != nil {
				tracker.onFailure()
				log.Printf("[wredis] heartbeat failed: service=%s nodeId=%d consecutive=%d err=%v",
					serviceType, nodeId, tracker.consecutive, err)
			} else {
				tracker.onSuccess()
			}
		}
	}
}

func writeEntry(serviceType string, nodeId int, addr, ver string, ccu int32) error {
	// gClient 를 lock 안에서 capture — Close 가 `gClient = nil` 로 동시에 갱신할 때
	// nil deref / use-after-close 회피. nil 이면 ErrClientClosed 처럼 명시적 에러.
	// RUnlock 과 HSet 호출 사이에 Close 가 실행돼도 go-redis 의 closed client 는
	// HSet 호출 시 `redis.ErrClosed` 반환 (no panic) — heartbeat 가 일반 err 로 surface.
	gMu.RLock()
	client := gClient
	gMu.RUnlock()
	if client == nil {
		return fmt.Errorf("wredis: client closed")
	}

	key := keyFor(serviceType, nodeId)
	ctx := context.Background()
	if err := client.HSet(ctx, key,
		"addr", addr,
		"ccu", int(ccu),
		"ver", ver,
		"lastHeartbeat", time.Now().Unix(),
	).Err(); err != nil {
		return fmt.Errorf("wredis HSet %s: %w", key, err)
	}
	if err := client.Expire(ctx, key, RegistryTTL).Err(); err != nil {
		return fmt.Errorf("wredis Expire %s: %w", key, err)
	}
	return nil
}

func unregister(serviceType string, nodeId int) error {
	if gClient == nil {
		return nil
	}
	return gClient.Del(context.Background(), keyFor(serviceType, nodeId)).Err()
}

// ListLive returns all entries for serviceType whose lastHeartbeat is within
// RegistryTTL of now. Returns empty slice when no live entries (or Redis
// reports zero keys).
//
// Last-known-good cache (Step 4 pre-launch): Redis SCAN/HGETALL 실패 시 직전
// 성공 결과를 RegistryTTL 윈도우 안에서 그대로 반환. partial outage 동안
// caller 가 "0 nodes" 결정 (예: P2C 가 routing 못함 → 모든 트래픽 fallback URL)
// 으로 떨어지는 catastrophic 회귀 회피. cache hit 시 err 는 nil.
func ListLive(serviceType string) ([]FNodeInfo, error) {
	if gClient == nil {
		return nil, fmt.Errorf("wredis: Init not called")
	}
	out, err := scanLive(serviceType)
	if err == nil {
		cachePutListLive(serviceType, out)
		return out, nil
	}
	if cached, ok := cacheGetListLive(serviceType); ok {
		log.Printf("[wredis] ListLive(%s) Redis err=%v — serving %d entries from last-known-good cache", serviceType, err, len(cached))
		return cached, nil
	}
	return nil, err
}

// scanLive 는 Redis SCAN + HGETALL 로 실제 조회. ListLive 가 cache wrap.
func scanLive(serviceType string) ([]FNodeInfo, error) {
	ctx := context.Background()
	pattern := fmt.Sprintf("live:%s:*", serviceType)
	var cursor uint64
	var out []FNodeInfo
	cutoff := time.Now().Unix() - int64(RegistryTTL.Seconds())
	for {
		keys, next, err := gClient.Scan(ctx, cursor, pattern, 100).Result()
		if err != nil {
			return nil, fmt.Errorf("wredis SCAN %s: %w", pattern, err)
		}
		for _, key := range keys {
			m, err := gClient.HGetAll(ctx, key).Result()
			if err != nil || len(m) == 0 {
				continue
			}
			info, err := parseNodeInfo(serviceType, key, m)
			if err != nil {
				log.Printf("[wredis] bad registry entry: key=%s err=%v", key, err)
				continue
			}
			if info.LastHeartbeat >= cutoff {
				out = append(out, info)
			}
		}
		if next == 0 {
			break
		}
		cursor = next
	}
	return out, nil
}

// IsLive reports whether {serviceType, nodeId} has a fresh heartbeat.
//
// 3-tuple return (plan iter 4.1): caller 가 "Redis 자체 통신 실패" 와 "노드가
// 확인됨 dead" 를 구분할 수 있게 한다.
//   - alive:     `lastHeartbeat` 가 RegistryTTL 윈도우 안. fresh heartbeat 가
//                 보이는 노드.
//   - fromCache: last-known-good cache 에서 응답한 경우 (Phase A-full 의 cache
//                 도입 시점부터 의미 가짐). 현재 walking-skeleton 에서는 항상
//                 false — 직접 HGET 만 사용.
//   - ok:        Redis 호출 자체 성공 + 응답 파싱 성공. false = "확인 못 함"
//                 (Redis 끊김, parse 실패 등). caller 가 fail-safe 정책 결정.
//
// caller 별 정책 권장:
//   - dev.go dup-kick: ok=false 면 fail-safe 로 alive 취급 (kick 시도) — 사용자
//                       세션이 두 lobbyd 에 동시 존재할 risk 회피.
//   - realmd cleanup:  ok=false 면 fail-safe 로 alive 취급 (evict 안 함) —
//                       Redis 일시 장애로 멀쩡한 노드의 ownership 을 wipe 하는
//                       catastrophic 회귀 회피.
func IsLive(serviceType string, nodeId int) (alive bool, fromCache bool, ok bool) {
	if gClient == nil {
		return false, false, false
	}
	ctx := context.Background()
	key := keyFor(serviceType, nodeId)
	hb, err := gClient.HGet(ctx, key, "lastHeartbeat").Result()
	if err != nil {
		if errors.Is(err, redis.Nil) {
			// missing key — Redis 호출 자체는 성공, entry 가 없거나 TTL 만료.
			// ok=true, alive=false ("확인됨, dead").
			return false, false, true
		}
		// Redis 자체 에러 (connection 끊김, timeout 등). ok=false — caller 가
		// fail-safe 결정.
		return false, false, false
	}
	ts, err := strconv.ParseInt(hb, 10, 64)
	if err != nil {
		// 파싱 실패 — entry 의 lastHeartbeat 필드가 손상. 매우 드문 케이스.
		// ok=false 로 fail-safe.
		return false, false, false
	}
	alive = ts >= time.Now().Unix()-int64(RegistryTTL.Seconds())
	return alive, false, true
}

// GetNodeInfo 가 단일 (serviceType, nodeId) entry 를 O(1) HGETALL 로 조회.
// Phase G 의 notifier 가 nodeId 로 addr 를 resolve 할 때 사용 — ListLive 의 SCAN
// 보다 빠르다.
//
// 반환:
//   info   — 정상 case 에서 채워진 FNodeInfo. ok=false 면 의미 없음.
//   ok     — entry 존재하고 fresh (lastHeartbeat 가 RegistryTTL 내) 면 true.
//   err    — Redis 호출 실패. ok=false 가 함께 반환되지만 caller 가
//             "Redis 장애" vs "entry 없음" 을 구분하고 싶을 때 err != nil 검사.
//
// "fresh" 판정은 ListLive 와 동일 cutoff (now-RegistryTTL). stale entry 는
// 자연스럽게 ok=false 로 보여, caller 가 evict path 와 일관되게 동작.
func GetNodeInfo(serviceType string, nodeId int) (FNodeInfo, bool, error) {
	if gClient == nil {
		return FNodeInfo{}, false, fmt.Errorf("wredis: Init not called")
	}
	info, ok, err := fetchNodeInfo(serviceType, nodeId)
	if err == nil {
		cachePutNode(serviceType, nodeId, info, ok)
		return info, ok, nil
	}
	// Redis 통신 실패 — last-known-good cache fallback. RegistryTTL 윈도우 내
	// cache 가 있으면 그 결과를 그대로 사용 (ok 도 직전 응답 그대로 복원).
	if cInfo, cOk, found := cacheGetNode(serviceType, nodeId); found {
		log.Printf("[wredis] GetNodeInfo(%s,%d) Redis err=%v — serving from last-known-good cache (ok=%v)", serviceType, nodeId, err, cOk)
		return cInfo, cOk, nil
	}
	return FNodeInfo{}, false, err
}

func fetchNodeInfo(serviceType string, nodeId int) (FNodeInfo, bool, error) {
	ctx := context.Background()
	key := keyFor(serviceType, nodeId)
	m, err := gClient.HGetAll(ctx, key).Result()
	if err != nil {
		return FNodeInfo{}, false, fmt.Errorf("wredis HGETALL %s: %w", key, err)
	}
	if len(m) == 0 {
		// HGETALL 빈 결과 = key 부재 또는 TTL EXPIRE 됨. err 아님.
		return FNodeInfo{}, false, nil
	}
	info, err := parseNodeInfo(serviceType, key, m)
	if err != nil {
		return info, false, err
	}
	cutoff := time.Now().Unix() - int64(RegistryTTL.Seconds())
	if info.LastHeartbeat < cutoff {
		return info, false, nil
	}
	return info, true, nil
}

func keyFor(serviceType string, nodeId int) string {
	return fmt.Sprintf("live:%s:%d", serviceType, nodeId)
}

func parseNodeInfo(serviceType, key string, m map[string]string) (FNodeInfo, error) {
	info := FNodeInfo{Addr: m["addr"], Ver: m["ver"]}

	prefix := fmt.Sprintf("live:%s:", serviceType)
	if len(key) <= len(prefix) {
		return info, fmt.Errorf("malformed key %q", key)
	}
	n, err := strconv.Atoi(key[len(prefix):])
	if err != nil {
		return info, fmt.Errorf("bad nodeId in key %q: %w", key, err)
	}
	info.NodeId = n

	if c, err := strconv.ParseInt(m["ccu"], 10, 32); err == nil {
		info.Ccu = int32(c)
	}
	if h, err := strconv.ParseInt(m["lastHeartbeat"], 10, 64); err == nil {
		info.LastHeartbeat = h
	}
	return info, nil
}
