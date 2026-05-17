package wredis

import (
	"slices"
	"strconv"
	"testing"
	"time"
)

// ProcessTimeout 의 단위 테스트 — miniredis 기반으로 Lua EVAL 라운드트립까지 검증.
//
// 핵심 invariant:
//   - fresh entry (lastHeartbeat 가 cutoff 안) 는 DEL 되지 않는다
//   - stale entry (lastHeartbeat < now - timeoutSec) 만 DEL + nodeIds 반환
//   - 매치 pattern 외 서비스 type 의 entry 는 영향 없음
//   - lastHeartbeat 가 missing / 손상된 entry 는 evict 하지 않음 (defensive)
//
// 의도적으로 검증하지 않는 것:
//   - 동시성 race (Lua atomicity) — 단위 테스트에서는 sequential 호출이라 race 불가.
//     atomicity 보장은 EVAL 자체의 Redis 보장 — operational 검증은 Phase J 통합 영역.

func setupEvictionTest(t *testing.T) {
	t.Helper()
	setupRegistryTest(t)
}

// writeStaleEntry 가 lastHeartbeat 를 임의 (과거) 시각으로 직접 write — Register
// 의 heartbeat 자동 갱신을 우회. stale entry 시나리오 재현용.
func writeStaleEntry(t *testing.T, serviceType string, nodeId int, hbUnix int64) {
	t.Helper()
	key := keyFor(serviceType, nodeId)
	if err := gClient.HSet(t.Context(), key,
		"addr", "stale:1",
		"ccu", 0,
		"ver", "stale",
		"lastHeartbeat", strconv.FormatInt(hbUnix, 10),
	).Err(); err != nil {
		t.Fatalf("writeStaleEntry HSet: %v", err)
	}
}

func TestProcessTimeout_NoEntries_ReturnsEmpty(t *testing.T) {
	setupEvictionTest(t)
	evicted, err := ProcessTimeout("lobbyd", 60)
	if err != nil {
		t.Fatalf("ProcessTimeout: %v", err)
	}
	if len(evicted) != 0 {
		t.Errorf("evicted=%v, want []", evicted)
	}
}

func TestProcessTimeout_AllFresh_NoEviction(t *testing.T) {
	setupEvictionTest(t)
	// 두 entry 모두 lastHeartbeat=now (fresh).
	reg1, _ := Register("lobbyd", 1, "a:1", "v", constCcuFn(0))
	defer reg1.Stop()
	reg2, _ := Register("lobbyd", 2, "a:2", "v", constCcuFn(0))
	defer reg2.Stop()

	evicted, err := ProcessTimeout("lobbyd", 60)
	if err != nil {
		t.Fatalf("ProcessTimeout: %v", err)
	}
	if len(evicted) != 0 {
		t.Errorf("evicted=%v, want [] (both fresh)", evicted)
	}
	// Entries 가 그대로 살아있는지 확인.
	if !mustExist(t, "live:lobbyd:1") || !mustExist(t, "live:lobbyd:2") {
		t.Error("fresh entries should not be DELed")
	}
}

func TestProcessTimeout_StaleOnlyEvicted(t *testing.T) {
	setupEvictionTest(t)
	now := time.Now().Unix()
	// nodeId 1, 3: stale (heartbeat 60s 이전). nodeId 2: fresh.
	writeStaleEntry(t, "lobbyd", 1, now-120)
	reg2, _ := Register("lobbyd", 2, "fresh:2", "v", constCcuFn(0))
	defer reg2.Stop()
	writeStaleEntry(t, "lobbyd", 3, now-300)

	evicted, err := ProcessTimeout("lobbyd", 60)
	if err != nil {
		t.Fatalf("ProcessTimeout: %v", err)
	}
	slices.Sort(evicted)
	want := []int{1, 3}
	if !slices.Equal(evicted, want) {
		t.Errorf("evicted=%v, want %v", evicted, want)
	}
	// stale 만 DEL, fresh 는 살아 있음.
	if mustExist(t, "live:lobbyd:1") {
		t.Error("nodeId=1 should be DELed (stale)")
	}
	if !mustExist(t, "live:lobbyd:2") {
		t.Error("nodeId=2 should remain (fresh)")
	}
	if mustExist(t, "live:lobbyd:3") {
		t.Error("nodeId=3 should be DELed (stale)")
	}
}

func TestProcessTimeout_OtherServiceTypeUntouched(t *testing.T) {
	// "pushd" service 의 stale entry 는 lobbyd 패턴 match 에 포함되면 안 됨.
	setupEvictionTest(t)
	now := time.Now().Unix()
	writeStaleEntry(t, "lobbyd", 1, now-120)
	writeStaleEntry(t, "pushd", 99, now-120)

	evicted, err := ProcessTimeout("lobbyd", 60)
	if err != nil {
		t.Fatalf("ProcessTimeout: %v", err)
	}
	if !slices.Equal(evicted, []int{1}) {
		t.Errorf("evicted=%v, want [1] (pushd entry must not be touched)", evicted)
	}
	if mustExist(t, "live:lobbyd:1") {
		t.Error("lobbyd:1 should be DELed")
	}
	if !mustExist(t, "live:pushd:99") {
		t.Error("pushd:99 must remain — different serviceType pattern")
	}
}

func TestProcessTimeout_CorruptedHeartbeat_NotEvicted(t *testing.T) {
	// lastHeartbeat 가 숫자 아닌 entry — Lua 의 tonumber 가 nil 반환 → DEL skip.
	// 운영자가 별도 진단 / 정리. fail-safe (의도치 않은 DEL 방지).
	setupEvictionTest(t)
	key := keyFor("lobbyd", 7)
	if err := gClient.HSet(t.Context(), key,
		"addr", "x:1", "ccu", 0, "ver", "v", "lastHeartbeat", "not-a-number").Err(); err != nil {
		t.Fatalf("HSet: %v", err)
	}

	evicted, err := ProcessTimeout("lobbyd", 60)
	if err != nil {
		t.Fatalf("ProcessTimeout: %v", err)
	}
	if len(evicted) != 0 {
		t.Errorf("evicted=%v, want [] (corrupted entry must not be DELed)", evicted)
	}
	if !mustExist(t, "live:lobbyd:7") {
		t.Error("corrupted entry should remain — defensive policy")
	}
}

func TestProcessTimeout_NotInit_ReturnsError(t *testing.T) {
	Close()
	_, err := ProcessTimeout("lobbyd", 60)
	if err == nil {
		t.Error("expected err when wredis not initialized, got nil")
	}
}

func TestProcessTimeout_AtCutoffBoundary(t *testing.T) {
	// `lastHeartbeat < cutoff` (strict <) — cutoff 와 정확히 같은 시각은 fresh 취급.
	setupEvictionTest(t)
	now := time.Now().Unix()
	timeoutSec := int64(60)
	// 정확히 경계 — now - timeoutSec. strict < 이므로 fresh.
	writeStaleEntry(t, "lobbyd", 1, now-timeoutSec)
	// 1초 더 과거 — stale.
	writeStaleEntry(t, "lobbyd", 2, now-timeoutSec-1)

	evicted, err := ProcessTimeout("lobbyd", int(timeoutSec))
	if err != nil {
		t.Fatalf("ProcessTimeout: %v", err)
	}
	if !slices.Equal(evicted, []int{2}) {
		t.Errorf("evicted=%v, want [2] (boundary inclusive→fresh, -1 sec stale)", evicted)
	}
}

func mustExist(t *testing.T, key string) bool {
	t.Helper()
	n, err := gClient.Exists(t.Context(), key).Result()
	if err != nil {
		t.Fatalf("EXISTS %s: %v", key, err)
	}
	return n > 0
}
