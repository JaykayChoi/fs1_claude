package wredis

import (
	"testing"
	"time"
)

// last_known_good cache 의 의도된 동작:
//   - 정상 응답 후 cache 채워짐 → 같은 serviceType 호출 시 cache 회수 가능
//   - Redis 실패 시 cache hit → fallback 응답
//   - Cache 가 RegistryTTL 보다 오래되면 miss
//   - Caller mutation 이 cache 를 오염시키지 않음 (defensive copy)
//
// ListLive / GetNodeInfo 의 Redis 경로는 miniredis 통합테스트 영역. 본 단위는
// pure cache layer 만 검증한다.

func TestCacheGetListLive_MissEmpty(t *testing.T) {
	cacheReset()
	if _, ok := cacheGetListLive("lobbyd"); ok {
		t.Fatal("empty cache must miss")
	}
}

func TestCacheListLive_RoundTrip(t *testing.T) {
	cacheReset()
	in := []FNodeInfo{{NodeId: 1, Addr: "a"}, {NodeId: 2, Addr: "b"}}
	cachePutListLive("lobbyd", in)
	out, ok := cacheGetListLive("lobbyd")
	if !ok {
		t.Fatal("after put, cache must hit")
	}
	if len(out) != 2 || out[0].NodeId != 1 || out[1].NodeId != 2 {
		t.Fatalf("round-trip mismatch: %+v", out)
	}
}

func TestCacheListLive_DefensiveCopy_PutMutate(t *testing.T) {
	// caller 가 in 을 mutate 해도 cache 는 보존.
	cacheReset()
	in := []FNodeInfo{{NodeId: 1, Addr: "a"}}
	cachePutListLive("lobbyd", in)
	in[0].Addr = "mutated"
	out, _ := cacheGetListLive("lobbyd")
	if out[0].Addr != "a" {
		t.Fatalf("cache mutated by external slice: got %q, want %q", out[0].Addr, "a")
	}
}

func TestCacheListLive_DefensiveCopy_GetMutate(t *testing.T) {
	// caller 가 get 결과를 mutate 해도 cache 는 보존.
	cacheReset()
	cachePutListLive("lobbyd", []FNodeInfo{{NodeId: 1, Addr: "a"}})
	out1, _ := cacheGetListLive("lobbyd")
	out1[0].Addr = "mutated"
	out2, _ := cacheGetListLive("lobbyd")
	if out2[0].Addr != "a" {
		t.Fatalf("cache mutated by get-mutate: got %q, want %q", out2[0].Addr, "a")
	}
}

func TestCacheListLive_TTLExpired(t *testing.T) {
	// RegistryTTL 보다 오래된 entry 는 miss. nowFn 으로 시간 이동.
	cacheReset()
	base := time.Unix(1_000_000, 0)
	lkgNowFn = func() time.Time { return base }
	defer func() { lkgNowFn = time.Now }()

	cachePutListLive("lobbyd", []FNodeInfo{{NodeId: 1}})
	if _, ok := cacheGetListLive("lobbyd"); !ok {
		t.Fatal("fresh entry must hit")
	}
	// just past TTL
	lkgNowFn = func() time.Time { return base.Add(RegistryTTL + time.Second) }
	if _, ok := cacheGetListLive("lobbyd"); ok {
		t.Fatal("entry past RegistryTTL must miss")
	}
}

func TestCacheListLive_PerServiceTypeIsolation(t *testing.T) {
	cacheReset()
	cachePutListLive("lobbyd", []FNodeInfo{{NodeId: 1}})
	cachePutListLive("pushd", []FNodeInfo{{NodeId: 5}})
	a, _ := cacheGetListLive("lobbyd")
	b, _ := cacheGetListLive("pushd")
	if a[0].NodeId != 1 || b[0].NodeId != 5 {
		t.Fatalf("serviceType cross-contamination: lobbyd=%v pushd=%v", a, b)
	}
	if _, ok := cacheGetListLive("realmd"); ok {
		t.Fatal("unrelated serviceType must miss")
	}
}

func TestCacheListLive_EmptyResultStillCached(t *testing.T) {
	// "registry 에 0 노드" 도 합법적 정상 결과. cache hit 가능.
	cacheReset()
	cachePutListLive("lobbyd", nil)
	out, ok := cacheGetListLive("lobbyd")
	if !ok {
		t.Fatal("nil result still represents a successful response — must cache")
	}
	if len(out) != 0 {
		t.Fatalf("expected empty, got %v", out)
	}
}

func TestCacheGetNode_MissEmpty(t *testing.T) {
	cacheReset()
	if _, _, ok := cacheGetNode("lobbyd", 1); ok {
		t.Fatal("empty cache must miss")
	}
}

func TestCacheNode_OkTrueRoundTrip(t *testing.T) {
	cacheReset()
	cachePutNode("lobbyd", 7, FNodeInfo{NodeId: 7, Addr: "host:9000"}, true)
	info, ok, found := cacheGetNode("lobbyd", 7)
	if !found {
		t.Fatal("after put, must hit")
	}
	if !ok {
		t.Fatal("ok flag lost — caller would see stale where it was fresh")
	}
	if info.NodeId != 7 || info.Addr != "host:9000" {
		t.Fatalf("info mismatch: %+v", info)
	}
}

func TestCacheNode_OkFalsePreserved(t *testing.T) {
	// stale 또는 missing 응답도 cache. 다음 Redis 장애 때 동일 응답 재현.
	cacheReset()
	cachePutNode("lobbyd", 7, FNodeInfo{NodeId: 7}, false)
	info, ok, found := cacheGetNode("lobbyd", 7)
	if !found {
		t.Fatal("missing-but-Redis-OK 도 cache 되어야 함")
	}
	if ok {
		t.Fatal("ok=false must be preserved through cache")
	}
	if info.NodeId != 7 {
		t.Fatalf("info mismatch: %+v", info)
	}
}

func TestCacheNode_PerNodeIsolation(t *testing.T) {
	cacheReset()
	cachePutNode("lobbyd", 1, FNodeInfo{NodeId: 1, Addr: "a"}, true)
	cachePutNode("lobbyd", 2, FNodeInfo{NodeId: 2, Addr: "b"}, true)
	cachePutNode("pushd", 1, FNodeInfo{NodeId: 1, Addr: "p"}, true)

	if info, _, _ := cacheGetNode("lobbyd", 1); info.Addr != "a" {
		t.Fatalf("lobbyd:1 addr=%q, want a", info.Addr)
	}
	if info, _, _ := cacheGetNode("lobbyd", 2); info.Addr != "b" {
		t.Fatalf("lobbyd:2 addr=%q, want b", info.Addr)
	}
	if info, _, _ := cacheGetNode("pushd", 1); info.Addr != "p" {
		t.Fatalf("pushd:1 addr=%q, want p", info.Addr)
	}
}

func TestCacheNode_TTLExpired(t *testing.T) {
	cacheReset()
	base := time.Unix(2_000_000, 0)
	lkgNowFn = func() time.Time { return base }
	defer func() { lkgNowFn = time.Now }()

	cachePutNode("lobbyd", 1, FNodeInfo{NodeId: 1}, true)
	if _, _, ok := cacheGetNode("lobbyd", 1); !ok {
		t.Fatal("fresh entry must hit")
	}
	lkgNowFn = func() time.Time { return base.Add(RegistryTTL + time.Second) }
	if _, _, ok := cacheGetNode("lobbyd", 1); ok {
		t.Fatal("entry past RegistryTTL must miss")
	}
}

func TestCacheNode_OverwriteUpdatesTimestamp(t *testing.T) {
	// 새 응답이 들어오면 timestamp 갱신 — TTL 카운트 reset.
	cacheReset()
	base := time.Unix(3_000_000, 0)
	lkgNowFn = func() time.Time { return base }
	defer func() { lkgNowFn = time.Now }()

	cachePutNode("lobbyd", 1, FNodeInfo{NodeId: 1, Addr: "old"}, true)
	// almost at TTL boundary — 만약 overwrite 가 timestamp 안 갱신했다면 miss 발생.
	lkgNowFn = func() time.Time { return base.Add(RegistryTTL - time.Second) }
	cachePutNode("lobbyd", 1, FNodeInfo{NodeId: 1, Addr: "new"}, true)
	// 시간 한참 흘렀어도 (overwrite 직후) 여전히 fresh.
	lkgNowFn = func() time.Time { return base.Add(RegistryTTL*2 - 2*time.Second) }
	info, _, found := cacheGetNode("lobbyd", 1)
	if !found {
		t.Fatal("after overwrite, TTL must reset")
	}
	if info.Addr != "new" {
		t.Fatalf("overwrite value lost: got %q, want new", info.Addr)
	}
}
