package wredis

import (
	"context"
	"fmt"
	"log"
	"strconv"
	"time"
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

// Register adds (or refreshes) a registry entry for {serviceType, nodeId} and
// spawns a heartbeat goroutine. The returned stop function MUST be called on
// graceful shutdown to delete the entry promptly (TTL is the safety net for
// non-graceful exits).
//
// ccuFn is read on every heartbeat to reflect current load.
func Register(serviceType string, nodeId int, addr, ver string, ccuFn func() int32) (stop func(), err error) {
	if gClient == nil {
		return nil, fmt.Errorf("wredis: Init not called")
	}
	if err := writeEntry(serviceType, nodeId, addr, ver, ccuFn()); err != nil {
		return nil, err
	}

	stopCh := make(chan struct{})
	go heartbeatLoop(serviceType, nodeId, addr, ver, ccuFn, stopCh)

	return func() {
		select {
		case <-stopCh:
			// already stopped
		default:
			close(stopCh)
		}
		if err := unregister(serviceType, nodeId); err != nil {
			log.Printf("[wredis] unregister failed (TTL fallback applies): service=%s nodeId=%d err=%v",
				serviceType, nodeId, err)
		}
	}, nil
}

func heartbeatLoop(serviceType string, nodeId int, addr, ver string, ccuFn func() int32, stopCh <-chan struct{}) {
	t := time.NewTicker(HeartbeatPeriod)
	defer t.Stop()
	for {
		select {
		case <-stopCh:
			return
		case <-t.C:
			if err := writeEntry(serviceType, nodeId, addr, ver, ccuFn()); err != nil {
				log.Printf("[wredis] heartbeat failed: service=%s nodeId=%d err=%v",
					serviceType, nodeId, err)
			}
		}
	}
}

func writeEntry(serviceType string, nodeId int, addr, ver string, ccu int32) error {
	key := keyFor(serviceType, nodeId)
	ctx := context.Background()
	if err := gClient.HSet(ctx, key,
		"addr", addr,
		"ccu", int(ccu),
		"ver", ver,
		"lastHeartbeat", time.Now().Unix(),
	).Err(); err != nil {
		return fmt.Errorf("wredis HSet %s: %w", key, err)
	}
	if err := gClient.Expire(ctx, key, RegistryTTL).Err(); err != nil {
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
// Walking-skeleton: no last-known-good cache. Phase A full will add cache
// with same TTL so callers see consistent view during brief Redis outages.
func ListLive(serviceType string) ([]FNodeInfo, error) {
	if gClient == nil {
		return nil, fmt.Errorf("wredis: Init not called")
	}
	ctx := context.Background()
	pattern := fmt.Sprintf("live:%s:*", serviceType)
	var cursor uint64
	out := []FNodeInfo{}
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
// Walking-skeleton: direct HGET. Phase A full will share cache with ListLive
// for consistent outage semantics.
func IsLive(serviceType string, nodeId int) bool {
	if gClient == nil {
		return false
	}
	ctx := context.Background()
	key := keyFor(serviceType, nodeId)
	hb, err := gClient.HGet(ctx, key, "lastHeartbeat").Result()
	if err != nil {
		return false
	}
	ts, err := strconv.ParseInt(hb, 10, 64)
	if err != nil {
		return false
	}
	return ts >= time.Now().Unix()-int64(RegistryTTL.Seconds())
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
