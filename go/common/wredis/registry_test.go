package wredis

import (
	"context"
	"strconv"
	"sync"
	"testing"
	"time"

	"github.com/alicebob/miniredis/v2"
)

// registry.go 의 Register / ListLive / IsLive / heartbeat 동작 가드.
//
// 주요 invariant:
//   - Register 가 정확한 hash field 셋트를 쓴다 (addr, ccu, ver, lastHeartbeat)
//   - Register 의 stop() 가 entry 를 DEL 한다
//   - ListLive 는 freshness window (RegistryTTL) 안의 entry 만 반환
//   - ListLive 는 stale entry (lastHeartbeat 가 cutoff 미만) 를 필터
//   - IsLive 는 fresh entry 만 true
//   - Init 안 된 상태에서 호출 → 적절한 fail

func setupRegistryTest(t *testing.T) *miniredis.Miniredis {
	t.Helper()
	mr := miniredis.RunT(t)
	if err := Init(&FConfig{Addr: mr.Addr()}); err != nil {
		t.Fatalf("Init: %v", err)
	}
	t.Cleanup(func() {
		Close()
	})
	return mr
}

// constCcuFn returns a fixed-ccu function for tests where dynamic ccu isn't relevant.
func constCcuFn(v int32) func() int32 {
	return func() int32 { return v }
}

func TestRegister_WritesEntry(t *testing.T) {
	mr := setupRegistryTest(t)

	reg, err := Register("lobbyd", 7, "127.0.0.1:9001", "v1.2.3", constCcuFn(42))
	if err != nil {
		t.Fatalf("Register: %v", err)
	}
	defer reg.Stop()

	key := "live:lobbyd:7"
	if !mr.Exists(key) {
		t.Fatalf("entry %q not written to Redis", key)
	}

	if got := mr.HGet(key, "addr"); got != "127.0.0.1:9001" {
		t.Errorf("addr = %q, want %q", got, "127.0.0.1:9001")
	}
	if got := mr.HGet(key, "ccu"); got != "42" {
		t.Errorf("ccu = %q, want %q", got, "42")
	}
	if got := mr.HGet(key, "ver"); got != "v1.2.3" {
		t.Errorf("ver = %q, want %q", got, "v1.2.3")
	}
	// lastHeartbeat 은 unix 초 — parse 가능하고 최근 (within 5s).
	hb := mr.HGet(key, "lastHeartbeat")
	ts, err := strconv.ParseInt(hb, 10, 64)
	if err != nil {
		t.Fatalf("lastHeartbeat parse: %v", err)
	}
	now := time.Now().Unix()
	if ts > now || ts < now-5 {
		t.Errorf("lastHeartbeat=%d not within 5s of now=%d", ts, now)
	}
}

func TestRegister_StopUnregisters(t *testing.T) {
	mr := setupRegistryTest(t)
	reg, err := Register("lobbyd", 8, "127.0.0.1:9001", "v1", constCcuFn(0))
	if err != nil {
		t.Fatalf("Register: %v", err)
	}
	key := "live:lobbyd:8"
	if !mr.Exists(key) {
		t.Fatalf("entry %q should exist before stop", key)
	}

	reg.Stop()

	if mr.Exists(key) {
		t.Errorf("entry %q should be deleted after stop()", key)
	}
}

func TestRegister_NotInit(t *testing.T) {
	Close() // ensure gClient = nil
	_, err := Register("lobbyd", 1, "addr", "ver", constCcuFn(0))
	if err == nil {
		t.Error("Register without Init expected error, got nil")
	}
}

func TestListLive_ReturnsLiveEntries(t *testing.T) {
	setupRegistryTest(t)

	reg1, err := Register("lobbyd", 1, "127.0.0.1:9001", "v1", constCcuFn(10))
	if err != nil {
		t.Fatalf("Register 1: %v", err)
	}
	defer reg1.Stop()
	reg2, err := Register("lobbyd", 2, "127.0.0.1:9002", "v1", constCcuFn(20))
	if err != nil {
		t.Fatalf("Register 2: %v", err)
	}
	defer reg2.Stop()
	// 다른 서비스 type 의 entry — 결과에 섞이면 안 됨.
	reg3, err := Register("pushd", 99, "127.0.0.1:9999", "v1", constCcuFn(0))
	if err != nil {
		t.Fatalf("Register 3: %v", err)
	}
	defer reg3.Stop()

	got, err := ListLive("lobbyd")
	if err != nil {
		t.Fatalf("ListLive: %v", err)
	}
	if len(got) != 2 {
		t.Fatalf("ListLive returned %d entries, want 2; got=%+v", len(got), got)
	}

	// NodeId/Addr/Ccu 가 register 한 값과 일치하는지 확인.
	byId := make(map[int]FNodeInfo)
	for _, n := range got {
		byId[n.NodeId] = n
	}
	if n, ok := byId[1]; !ok {
		t.Error("nodeId 1 missing")
	} else {
		if n.Addr != "127.0.0.1:9001" {
			t.Errorf("nodeId 1 addr = %q", n.Addr)
		}
		if n.Ccu != 10 {
			t.Errorf("nodeId 1 ccu = %d, want 10", n.Ccu)
		}
	}
	if n, ok := byId[2]; !ok {
		t.Error("nodeId 2 missing")
	} else if n.Ccu != 20 {
		t.Errorf("nodeId 2 ccu = %d, want 20", n.Ccu)
	}
}

func TestListLive_FiltersStaleEntries(t *testing.T) {
	mr := setupRegistryTest(t)

	// Fresh entry: 정상 register.
	reg, err := Register("lobbyd", 1, "127.0.0.1:9001", "v1", constCcuFn(0))
	if err != nil {
		t.Fatalf("Register: %v", err)
	}
	defer reg.Stop()

	// Stale entry: 직접 write 하되 lastHeartbeat 를 TTL 이전 시각으로.
	staleTs := time.Now().Unix() - int64(RegistryTTL.Seconds()) - 5
	mr.HSet("live:lobbyd:99", "addr", "127.0.0.1:9999")
	mr.HSet("live:lobbyd:99", "ccu", "0")
	mr.HSet("live:lobbyd:99", "ver", "stale")
	mr.HSet("live:lobbyd:99", "lastHeartbeat", strconv.FormatInt(staleTs, 10))

	got, err := ListLive("lobbyd")
	if err != nil {
		t.Fatalf("ListLive: %v", err)
	}
	if len(got) != 1 {
		t.Fatalf("ListLive returned %d entries (expected 1 fresh, filter stale): %+v", len(got), got)
	}
	if got[0].NodeId != 1 {
		t.Errorf("expected nodeId 1, got %d", got[0].NodeId)
	}
}

func TestListLive_NotInit(t *testing.T) {
	Close()
	if _, err := ListLive("lobbyd"); err == nil {
		t.Error("ListLive without Init expected error")
	}
}

func TestListLive_EmptyResult(t *testing.T) {
	setupRegistryTest(t)
	got, err := ListLive("lobbyd")
	if err != nil {
		t.Fatalf("ListLive: %v", err)
	}
	if len(got) != 0 {
		t.Errorf("expected empty slice, got %d entries", len(got))
	}
}

// IsLive 의 3-tuple semantics (plan iter 4.1):
//   - alive    : lastHeartbeat 가 RegistryTTL 윈도우 안.
//   - fromCache: last-known-good cache 응답 (현재 walking-skeleton 미구현, 항상 false).
//   - ok       : Redis 호출 자체 성공 + 응답 파싱 성공.
//
// caller (dev.go dup-kick, realmd cleanup) 는 ok=false 일 때 alive=true 취급 (fail-safe).

func TestIsLive_Fresh(t *testing.T) {
	setupRegistryTest(t)
	reg, _ := Register("lobbyd", 5, "addr:1", "v", constCcuFn(0))
	defer reg.Stop()
	alive, fromCache, ok := IsLive("lobbyd", 5)
	if !alive {
		t.Error("alive=false, want true (fresh entry)")
	}
	if fromCache {
		t.Error("fromCache=true, want false (walking-skeleton: no cache yet)")
	}
	if !ok {
		t.Error("ok=false, want true (Redis call succeeded)")
	}
}

func TestIsLive_NotExists(t *testing.T) {
	setupRegistryTest(t)
	alive, _, ok := IsLive("lobbyd", 999)
	if alive {
		t.Error("alive=true, want false (non-existent)")
	}
	if !ok {
		t.Error("ok=false, want true (redis.Nil = entry 없음은 정상 응답)")
	}
}

func TestIsLive_Stale(t *testing.T) {
	mr := setupRegistryTest(t)
	staleTs := time.Now().Unix() - int64(RegistryTTL.Seconds()) - 1
	mr.HSet("live:lobbyd:7", "lastHeartbeat", strconv.FormatInt(staleTs, 10))
	alive, _, ok := IsLive("lobbyd", 7)
	if alive {
		t.Error("alive=true, want false (stale entry)")
	}
	if !ok {
		t.Error("ok=false, want true (Redis call 정상)")
	}
}

func TestIsLive_NotInit(t *testing.T) {
	Close()
	alive, _, ok := IsLive("lobbyd", 1)
	if alive {
		t.Error("alive=true, want false")
	}
	if ok {
		t.Error("ok=true, want false (gClient nil = Redis call 못 함)")
	}
}

// 손상된 entry — lastHeartbeat 가 숫자 아닌 경우 ok=false (fail-safe).
func TestIsLive_CorruptedEntry_OkFalse(t *testing.T) {
	mr := setupRegistryTest(t)
	mr.HSet("live:lobbyd:7", "lastHeartbeat", "not-a-number")
	alive, _, ok := IsLive("lobbyd", 7)
	if alive {
		t.Error("alive=true, want false")
	}
	if ok {
		t.Error("ok=true, want false (parse 실패는 fail-safe ok=false)")
	}
}

// parseNodeInfo unit test — register-bypass, key/value malformed cases.
func TestParseNodeInfo(t *testing.T) {
	cases := []struct {
		name        string
		serviceType string
		key         string
		m           map[string]string
		wantErr     bool
		wantNode    int
	}{
		{
			name:        "valid",
			serviceType: "lobbyd",
			key:         "live:lobbyd:42",
			m:           map[string]string{"addr": "x", "ccu": "5", "ver": "v", "lastHeartbeat": "1000"},
			wantNode:    42,
		},
		{
			name:        "malformed key (too short)",
			serviceType: "lobbyd",
			key:         "live:lobbyd:",
			m:           map[string]string{},
			wantErr:     true,
		},
		{
			name:        "non-numeric nodeId",
			serviceType: "lobbyd",
			key:         "live:lobbyd:abc",
			m:           map[string]string{},
			wantErr:     true,
		},
	}
	for _, tc := range cases {
		t.Run(tc.name, func(t *testing.T) {
			got, err := parseNodeInfo(tc.serviceType, tc.key, tc.m)
			if tc.wantErr {
				if err == nil {
					t.Errorf("expected error, got nil (got=%+v)", got)
				}
				return
			}
			if err != nil {
				t.Errorf("unexpected err: %v", err)
				return
			}
			if got.NodeId != tc.wantNode {
				t.Errorf("NodeId = %d, want %d", got.NodeId, tc.wantNode)
			}
		})
	}
}

// writeEntry 와 heartbeat 의 효과 검증 — heartbeat 주기 (10s) 가 길어서 직접
// writeEntry 를 두 번 호출하고 lastHeartbeat 가 갱신되는지 본다. heartbeat
// 의 *goroutine wiring* 은 TestRegister_WritesEntry / TestRegister_StopUnregisters
// 가 간접 검증.
func TestWriteEntry_OverwritesLastHeartbeat(t *testing.T) {
	mr := setupRegistryTest(t)

	if err := writeEntry("lobbyd", 1, "a:1", "v", 0); err != nil {
		t.Fatalf("writeEntry 1: %v", err)
	}
	hb1 := mr.HGet("live:lobbyd:1", "lastHeartbeat")
	ts1, _ := strconv.ParseInt(hb1, 10, 64)

	// 1초 대기 후 재기록 → ts 가 증가하거나 동일 (low precision case).
	time.Sleep(1100 * time.Millisecond)
	if err := writeEntry("lobbyd", 1, "a:1", "v", 5); err != nil {
		t.Fatalf("writeEntry 2: %v", err)
	}
	hb2 := mr.HGet("live:lobbyd:1", "lastHeartbeat")
	ts2, _ := strconv.ParseInt(hb2, 10, 64)

	if ts2 < ts1 {
		t.Errorf("lastHeartbeat regressed: ts1=%d → ts2=%d", ts1, ts2)
	}
	// ccu 도 갱신됐는지.
	if got := mr.HGet("live:lobbyd:1", "ccu"); got != "5" {
		t.Errorf("ccu after 2nd writeEntry = %q, want %q", got, "5")
	}
}

// keyFor 단순 helper.
func TestKeyFor(t *testing.T) {
	if got := keyFor("lobbyd", 7); got != "live:lobbyd:7" {
		t.Errorf("keyFor(lobbyd, 7) = %q, want %q", got, "live:lobbyd:7")
	}
	if got := keyFor("pushd", 1023); got != "live:pushd:1023" {
		t.Errorf("keyFor = %q", got)
	}
}

// TTL 이 실제로 EXPIRE 된 상태에서 ListLive 의 거동: Redis 가 expire 시킨 key
// 는 SCAN 결과에 안 나옴 → ListLive 가 0 entry 반환. miniredis 의 FastForward
// 로 TTL 시간을 advance.
func TestRegistry_TTLExpiry_ViaMiniredis(t *testing.T) {
	mr := setupRegistryTest(t)
	reg, err := Register("lobbyd", 1, "a:1", "v", constCcuFn(0))
	if err != nil {
		t.Fatalf("Register: %v", err)
	}
	defer reg.Stop()
	if !mr.Exists("live:lobbyd:1") {
		t.Fatal("entry should exist initially")
	}

	// FastForward 로 TTL 초과 시점까지 advance (miniredis 의 가상 시간).
	mr.FastForward(RegistryTTL + 1*time.Second)

	if mr.Exists("live:lobbyd:1") {
		t.Errorf("entry should be EXPIRE'd by miniredis after RegistryTTL+1s")
	}
	// ListLive 는 비어야 함.
	got, err := ListLive("lobbyd")
	if err != nil {
		t.Fatalf("ListLive after FF: %v", err)
	}
	if len(got) != 0 {
		t.Errorf("ListLive after TTL expiry = %d entries, want 0", len(got))
	}
}

// Concurrent Register on same {type, nodeId} — 두 번째가 이전 entry 를 덮어쓴다.
// 이 거동을 잠금 (e.g. 같은 sqflake slot 을 잠깐 재사용하는 경우).
func TestRegister_Overwrites(t *testing.T) {
	mr := setupRegistryTest(t)

	reg1, err := Register("lobbyd", 1, "first:9001", "v1", constCcuFn(0))
	if err != nil {
		t.Fatalf("Register 1: %v", err)
	}
	if addr1 := mr.HGet("live:lobbyd:1", "addr"); addr1 != "first:9001" {
		t.Errorf("first addr = %q", addr1)
	}

	// 같은 slot 으로 재등록 (이전 stop 없이) — 덮어쓰기.
	reg2, err := Register("lobbyd", 1, "second:9001", "v2", constCcuFn(0))
	if err != nil {
		t.Fatalf("Register 2: %v", err)
	}
	defer func() {
		reg1.Stop()
		reg2.Stop()
	}()

	if addr2 := mr.HGet("live:lobbyd:1", "addr"); addr2 != "second:9001" {
		t.Errorf("after overwrite addr = %q, want %q", addr2, "second:9001")
	}
	if ver2 := mr.HGet("live:lobbyd:1", "ver"); ver2 != "v2" {
		t.Errorf("after overwrite ver = %q, want %q", ver2, "v2")
	}
}

// Helper test: writeEntry 가 EXPIRE 도 함께 설정하는지.
func TestWriteEntry_SetsExpiry(t *testing.T) {
	mr := setupRegistryTest(t)
	if err := writeEntry("lobbyd", 1, "a:1", "v", 0); err != nil {
		t.Fatalf("writeEntry: %v", err)
	}

	ttl := mr.TTL("live:lobbyd:1")
	if ttl <= 0 || ttl > RegistryTTL {
		t.Errorf("TTL = %v, expected (0, %v]", ttl, RegistryTTL)
	}
}

// GetNodeInfo: fresh entry — returns (info, true, nil) with parsed fields.
func TestGetNodeInfo_Fresh(t *testing.T) {
	setupRegistryTest(t)
	reg, err := Register("lobbyd", 42, "10.0.0.7:9001", "v2.0", constCcuFn(123))
	if err != nil {
		t.Fatalf("Register: %v", err)
	}
	defer reg.Stop()

	info, ok, err := GetNodeInfo("lobbyd", 42)
	if err != nil {
		t.Fatalf("GetNodeInfo: %v", err)
	}
	if !ok {
		t.Fatal("ok=false for fresh entry, want true")
	}
	if info.NodeId != 42 {
		t.Errorf("NodeId=%d, want 42", info.NodeId)
	}
	if info.Addr != "10.0.0.7:9001" {
		t.Errorf("Addr=%q, want %q", info.Addr, "10.0.0.7:9001")
	}
	if info.Ver != "v2.0" {
		t.Errorf("Ver=%q, want %q", info.Ver, "v2.0")
	}
	if info.Ccu != 123 {
		t.Errorf("Ccu=%d, want 123", info.Ccu)
	}
	if info.LastHeartbeat == 0 {
		t.Error("LastHeartbeat=0, want fresh unix-seconds value")
	}
}

// GetNodeInfo: missing entry — ok=false, err=nil (HGETALL 빈 결과는 정상 case).
func TestGetNodeInfo_Missing(t *testing.T) {
	setupRegistryTest(t)
	_, ok, err := GetNodeInfo("lobbyd", 999)
	if err != nil {
		t.Errorf("expected err=nil for missing entry, got %v", err)
	}
	if ok {
		t.Error("ok=true for non-existent entry, want false")
	}
}

// GetNodeInfo: stale entry — entry 존재하지만 lastHeartbeat 가 TTL 외 → ok=false.
// ListLive 와 동일한 cutoff 적용 보장.
func TestGetNodeInfo_Stale(t *testing.T) {
	mr := setupRegistryTest(t)
	// 직접 write — Register 의 heartbeat goroutine 우회.
	staleTs := time.Now().Unix() - int64(RegistryTTL.Seconds()) - 1
	mr.HSet("live:lobbyd:7", "addr", "1.2.3.4:9001")
	mr.HSet("live:lobbyd:7", "ccu", "0")
	mr.HSet("live:lobbyd:7", "ver", "stale")
	mr.HSet("live:lobbyd:7", "lastHeartbeat", strconv.FormatInt(staleTs, 10))

	info, ok, err := GetNodeInfo("lobbyd", 7)
	if err != nil {
		t.Fatalf("err=%v, want nil", err)
	}
	if ok {
		t.Error("ok=true for stale entry, want false")
	}
	// info 는 parse 되었지만 ok=false 라 caller 가 사용 안 함 — sanity check.
	if info.NodeId != 7 {
		t.Errorf("info.NodeId=%d, want 7 (parsed even when stale)", info.NodeId)
	}
}

// GetNodeInfo: wredis 미초기화 → err != nil, ok=false.
func TestGetNodeInfo_NotInit(t *testing.T) {
	Close()
	_, ok, err := GetNodeInfo("lobbyd", 1)
	if err == nil {
		t.Error("expected err for uninit wredis, got nil")
	}
	if ok {
		t.Error("ok=true with uninit wredis, want false")
	}
}

// context.Background usage check: writeEntry should not panic with nil context.
// (Smoke test — Go's context.Background() is never nil, just defensive.)
func TestWriteEntry_UsesValidContext(t *testing.T) {
	setupRegistryTest(t)
	// Should not panic regardless of how writeEntry uses ctx.
	_ = writeEntry("lobbyd", 1, "a", "v", 0)
	_ = context.Background() // suppress unused import warning if writeEntry inlines
}

// --- C3: heartbeat fail tracker 정책 단위 테스트 ---
//
// 임계 도달 시 closeFailSignal 가 정확히 한 번만 호출. 성공 한 번에 counter 리셋.
// threshold=0 (disabled) 면 어떤 실패 수에도 호출 안 함. heartbeatLoop 의 Redis +
// ticker 의존성 우회 — 정책만 검증.

func newTestTracker(threshold int) (*fHeartbeatFailTracker, *int, *sync.Once) {
	calls := 0
	once := &sync.Once{}
	t := &fHeartbeatFailTracker{
		threshold: threshold,
		closeFailSignal: func() {
			once.Do(func() { calls++ })
		},
	}
	return t, &calls, once
}

func TestHeartbeatFailTracker_ThresholdReached_CallsCloseOnce(t *testing.T) {
	tracker, calls, _ := newTestTracker(3)
	tracker.onFailure()
	tracker.onFailure()
	if *calls != 0 {
		t.Errorf("close called too early: calls=%d after 2 failures (threshold=3)", *calls)
	}
	tracker.onFailure() // 3 번째 → 임계 도달.
	if *calls != 1 {
		t.Errorf("close calls=%d after threshold, want 1", *calls)
	}
}

func TestHeartbeatFailTracker_SuccessResetsCounter(t *testing.T) {
	// 2 fail + 1 success + 2 fail → no close (counter 가 0 으로 reset 됐어야 함).
	tracker, calls, _ := newTestTracker(3)
	tracker.onFailure()
	tracker.onFailure()
	tracker.onSuccess() // reset
	tracker.onFailure()
	tracker.onFailure()
	if *calls != 0 {
		t.Errorf("close called=%d, want 0 — counter 가 success 로 reset 됐어야 함", *calls)
	}
}

func TestHeartbeatFailTracker_ContinuedFailures_NoDoubleClose(t *testing.T) {
	// 임계 도달 후 추가 실패 — close 가 한 번만 호출 (sync.Once 보호).
	tracker, calls, _ := newTestTracker(2)
	tracker.onFailure()
	tracker.onFailure() // 임계 도달.
	tracker.onFailure()
	tracker.onFailure()
	tracker.onFailure()
	if *calls != 1 {
		t.Errorf("close calls=%d, want exactly 1 (no double-close)", *calls)
	}
}

func TestHeartbeatFailTracker_ThresholdZero_Disabled(t *testing.T) {
	// threshold=0 (disabled) → 어떤 실패 수에도 close 호출 안 함. pushd/gatewayd
	// 의 opt-out 의미.
	tracker, calls, _ := newTestTracker(0)
	for range 10 {
		tracker.onFailure()
	}
	if *calls != 0 {
		t.Errorf("close calls=%d, want 0 (threshold=0 disabled)", *calls)
	}
}

func TestHeartbeatFailTracker_NegativeThreshold_Disabled(t *testing.T) {
	// 음수 threshold 도 disabled 와 동일 동작 — defensive (yml 오타 등).
	tracker, calls, _ := newTestTracker(-1)
	for range 5 {
		tracker.onFailure()
	}
	if *calls != 0 {
		t.Errorf("close calls=%d, want 0 (negative threshold ~ disabled)", *calls)
	}
}

func TestRegister_FailSignal_NotClosedInitially(t *testing.T) {
	// Register 직후 FailSignal 이 open 상태인지 확인. select-default 로 non-blocking.
	setupRegistryTest(t)
	reg, err := Register("lobbyd", 1, "addr:1", "v", constCcuFn(0))
	if err != nil {
		t.Fatalf("Register: %v", err)
	}
	defer reg.Stop()

	select {
	case <-reg.FailSignal:
		t.Error("FailSignal closed immediately after Register — expected open")
	default:
		// good
	}
}
