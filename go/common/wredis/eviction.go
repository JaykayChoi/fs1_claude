package wredis

import (
	"context"
	"errors"
	"fmt"
	"log"
	"time"

	"github.com/redis/go-redis/v9"
)

// ProcessTimeout atomically scans the registry for entries of `serviceType`
// whose `lastHeartbeat` is older than `timeoutSec` seconds, DELetes them, and
// returns the list of evicted nodeIds.
//
// Atomicity: HGET(lastHeartbeat) → freshness check → DEL run inside a single
// Lua EVAL. Without atomicity, between the freshness read and the DEL another
// process (the lobbyd / pushd itself, refreshing its heartbeat) could rewrite
// the entry — a non-atomic SCAN+DEL would then DELete a freshly-refreshed entry
// and falsely report it as evicted. Lua guarantees the entry's lastHeartbeat
// doesn't change between read and DEL.
//
// 정책:
//   - 매치하는 entry 가 없으면 빈 slice + nil.
//   - 일부만 stale 이면 그 nodeIds 만 evict 되고 fresh entry 는 그대로.
//   - 키 패턴: `live:{serviceType}:{nodeId}` — nodeId 부분만 결과에 포함.
//
// Walking-skeleton 한계: `KEYS` 명령을 사용해 패턴 매칭. 운영 Redis 에서는 O(N)
// 으로 short blocking 가능 — registry 크기 (수십~수백 노드) 에서는 허용 범위.
// TODO(Phase J): KEYS 를 SADD registry:{serviceType}:set + SMEMBERS index 로 교체.
// 그래야 Redis Cluster (KEYS 는 단일 slot 만 허용) + 더 큰 N 모두 안전.
//
// 호출 예: realmd 의 cleanup loop 가 주기적으로 stale lobbyd/pushd 노드를 evict
// 하여 ListLive 호출자에게 latency 없이 정확한 live set 제공.
func ProcessTimeout(serviceType string, timeoutSec int) ([]int, error) {
	gMu.RLock()
	client := gClient
	gMu.RUnlock()
	if client == nil {
		return nil, fmt.Errorf("wredis: Init not called")
	}
	pattern := "live:" + serviceType + ":*"
	now := time.Now().Unix()

	result, err := processTimeoutScript.Run(context.Background(), client,
		[]string{pattern}, now, timeoutSec).Result()
	if err != nil {
		// EVAL 이 빈 결과 ({}) 를 반환할 때 go-redis 는 redis.Nil 을 돌려준다 —
		// 정상 "evict 한 게 없음" 의미. caller 입장에서 에러 아님. errors.Is 로
		// wrapped error 도 catch (codebase 전반 패턴: registry.go IsLive 동일).
		if errors.Is(err, redis.Nil) {
			return nil, nil
		}
		return nil, fmt.Errorf("wredis ProcessTimeout(%s): %w", serviceType, err)
	}
	// Lua return: [evictedNodeIds, skippedKeys] — 두 개의 array. evicted 는 정수
	// nodeId, skipped 는 손상된 (lastHeartbeat parse 실패) entry 의 key 문자열.
	outer, ok := result.([]any)
	if !ok || len(outer) != 2 {
		return nil, fmt.Errorf("wredis ProcessTimeout(%s): unexpected result shape %T",
			serviceType, result)
	}
	evictedArr, _ := outer[0].([]any)
	skippedArr, _ := outer[1].([]any)

	evicted := make([]int, 0, len(evictedArr))
	for _, v := range evictedArr {
		switch n := v.(type) {
		case int64:
			evicted = append(evicted, int(n))
		case string:
			var nodeId int
			if _, perr := fmt.Sscanf(n, "%d", &nodeId); perr == nil {
				evicted = append(evicted, nodeId)
			}
		}
	}
	// 손상된 entry 가 있으면 operator 가 인지하도록 log. 운영 환경 in registry 의
	// 의도하지 않은 entry (수동 HSet 미스, 마이그레이션 부분 실패) 진단 단서.
	//
	// go-redis 의 Lua string 디코딩이 버전 / 환경에 따라 `string` 또는 `[]byte`
	// 둘 다 가능 — `%v` 가 []byte 면 `[108 105 ...]` 같은 바이트 덤프로 보여서
	// operator 가 못 읽음. 명시적으로 []string 으로 normalize 후 log.
	if len(skippedArr) > 0 {
		skippedKeys := make([]string, 0, len(skippedArr))
		for _, v := range skippedArr {
			switch s := v.(type) {
			case string:
				skippedKeys = append(skippedKeys, s)
			case []byte:
				skippedKeys = append(skippedKeys, string(s))
			}
		}
		log.Printf("[wredis] ProcessTimeout(%s) skipped %d corrupted entries (lastHeartbeat unparseable) — operator triage: %v",
			serviceType, len(skippedKeys), skippedKeys)
	}
	return evicted, nil
}

// Lua script — KEYS[1]=pattern, ARGV[1]=now (unix sec), ARGV[2]=timeoutSec.
// Stale 검사: lastHeartbeat < now - timeoutSec. nodeId extraction 은 키 마지막
// ':' 뒤 숫자 부분. HGET 가 nil 이면 (lastHeartbeat 손상) skipped 리스트에 추가 —
// 운영자가 triage 할 수 있도록 Go 가 받아서 log.
//
// 반환: `[evictedNodeIds, skippedKeys]` — 두 array. KEYS 명령은 위 doc 의 Phase J
// TODO 참조.
var processTimeoutScript = redis.NewScript(`
local matchedKeys = redis.call('KEYS', KEYS[1])
local now = tonumber(ARGV[1])
local cutoff = now - tonumber(ARGV[2])
local evicted = {}
local skipped = {}
for _, key in ipairs(matchedKeys) do
    local hb = tonumber(redis.call('HGET', key, 'lastHeartbeat'))
    if hb then
        if hb < cutoff then
            redis.call('DEL', key)
            local _, _, nodeId = string.find(key, ':(%d+)$')
            if nodeId then
                table.insert(evicted, tonumber(nodeId))
            end
        end
    else
        table.insert(skipped, key)
    end
end
return {evicted, skipped}
`)
