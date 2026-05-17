package wredis

import (
	"sync"
	"time"
)

// Step 4 pre-launch (TODO.md "Redis HA & registry resilience"):
//   "Last-known-good cache for ListLive/GetNodeInfo: when Redis SCAN/HGETALL
//    fails, return the most recent successful result (in-memory, TTL-bounded)
//    instead of empty. Same-TTL cache shared between callers so the view stays
//    consistent during a brief Redis outage."
//
// 정상 경로 (Redis 응답 OK) — 매 호출 시 cache 갱신, caller 에게는 fresh result.
// 장애 경로 (Redis 에러) — cache hit 면 그 결과를 nil-err 로 반환, 미스면 원래
// err 그대로 전파. partial outage (Redis 일시 unreachable 한데 registry 자체는
// 살아있음) 시 lobbyd/gatewayd/realmd 가 routing 결정을 못 내려 "0 nodes" 로
// 떨어지는 catastrophic 회귀를 막는다.
//
// TTL: RegistryTTL — heartbeat 의 freshness 윈도우와 동일. 그 시간 지난 cache
// 는 어차피 dead-heartbeat 상태와 같아 사용 가치 없음.
//
// 일관성: cache 는 process-local. multi-pushd/multi-lobbyd 환경에서 노드별로
// 마지막 본 시점이 다를 수 있으나 운영상 RegistryTTL 윈도우(수십 초) 안에서는
// 무시 가능 — 어차피 Redis 가 다시 살아나면 다음 호출에서 정합.

type flkgListEntry struct {
	result []FNodeInfo
	at     time.Time
}

type flkgNodeKey struct {
	serviceType string
	nodeId      int
}

type flkgNodeEntry struct {
	info FNodeInfo
	ok   bool
	at   time.Time
}

var (
	glkgMu       sync.RWMutex
	glkgListLive = map[string]flkgListEntry{}
	glkgNode     = map[flkgNodeKey]flkgNodeEntry{}

	// 테스트 seam — production 은 그대로 time.Now.
	lkgNowFn = time.Now
)

// cachePutListLive 는 ListLive 호출이 성공한 결과를 caches.
// nil/빈 slice 도 정상 결과로 저장 — "이전엔 노드가 정말 0 개였다" 도 합법.
func cachePutListLive(serviceType string, result []FNodeInfo) {
	glkgMu.Lock()
	defer glkgMu.Unlock()
	// defensive copy — caller 가 result 를 mutate 해도 cache 보존.
	copyResult := make([]FNodeInfo, len(result))
	copy(copyResult, result)
	glkgListLive[serviceType] = flkgListEntry{result: copyResult, at: lkgNowFn()}
}

// cacheGetListLive 는 RegistryTTL 윈도우 안의 cache 만 hit 으로 인정.
// 그 시간이 지난 entry 는 freshness 의 의미가 사라져 miss 로 취급.
func cacheGetListLive(serviceType string) ([]FNodeInfo, bool) {
	glkgMu.RLock()
	defer glkgMu.RUnlock()
	entry, ok := glkgListLive[serviceType]
	if !ok {
		return nil, false
	}
	if lkgNowFn().Sub(entry.at) > RegistryTTL {
		return nil, false
	}
	// caller mutation 방어.
	out := make([]FNodeInfo, len(entry.result))
	copy(out, entry.result)
	return out, true
}

// cachePutNode 는 GetNodeInfo 호출이 Redis 응답을 받아낸 모든 결과를 캐시한다.
// ok=true (fresh) / ok=false (stale 또는 missing) 양쪽 모두 — caller 가 받아본
// 마지막 응답 그대로 재현해야 partial outage 시 정합.
func cachePutNode(serviceType string, nodeId int, info FNodeInfo, ok bool) {
	key := flkgNodeKey{serviceType: serviceType, nodeId: nodeId}
	glkgMu.Lock()
	defer glkgMu.Unlock()
	glkgNode[key] = flkgNodeEntry{info: info, ok: ok, at: lkgNowFn()}
}

func cacheGetNode(serviceType string, nodeId int) (FNodeInfo, bool, bool) {
	key := flkgNodeKey{serviceType: serviceType, nodeId: nodeId}
	glkgMu.RLock()
	defer glkgMu.RUnlock()
	entry, found := glkgNode[key]
	if !found {
		return FNodeInfo{}, false, false
	}
	if lkgNowFn().Sub(entry.at) > RegistryTTL {
		return FNodeInfo{}, false, false
	}
	return entry.info, entry.ok, true
}

// cacheReset — test 용 helper. production 호출 없음.
func cacheReset() {
	glkgMu.Lock()
	defer glkgMu.Unlock()
	glkgListLive = map[string]flkgListEntry{}
	glkgNode = map[flkgNodeKey]flkgNodeEntry{}
}
