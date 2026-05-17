package endpoint

import (
	"testing"

	"fs1/common/wredis"

	"github.com/alicebob/miniredis/v2"
)

// resolveDynamicUrl 의 walking-skeleton 거동 가드:
//   1. wredis 미초기화 → static fallback
//   2. wredis 초기화됐지만 live 노드 0개 → static fallback
//   3. live 노드 ≥ 1 → "http://" + nodes[0].Addr
//
// 에러 경로 (ListLive 가 Redis 호출 실패) 는 zapper.Warn 을 거치며 — gatewayd
// 가 정상 운영 시엔 zapper 초기화돼 있으므로 production 에선 동작하지만,
// test 환경에서는 panic 위험이라 의도적으로 skip. miniredis 가 안정적이라
// 자연스럽게 발생시키기도 어렵다.

const (
	testServiceType   = "lobbyd"
	testStaticURL     = "http://static-fallback.example.com:9001"
	testServiceType2  = "pushd"
	testStaticURLChat = "http://static-fallback.example.com:9022"
)

func setupWredisForTest(t *testing.T) *miniredis.Miniredis {
	t.Helper()
	mr := miniredis.RunT(t)
	if err := wredis.Init(&wredis.FConfig{Addr: mr.Addr()}); err != nil {
		t.Fatalf("wredis.Init: %v", err)
	}
	t.Cleanup(func() {
		wredis.Close()
	})
	return mr
}

func TestResolveDynamicUrl_FallbackWhenWredisNotInit(t *testing.T) {
	// wredis 초기화 안 됨 — Client() == nil → fallback.
	wredis.Close() // 이전 test 잔존 state 방어
	got := resolveDynamicUrl(testServiceType, testStaticURL)
	if got != testStaticURL {
		t.Errorf("got %q, want static fallback %q", got, testStaticURL)
	}
}

func TestResolveDynamicUrl_FallbackWhenNoLiveNodes(t *testing.T) {
	// wredis 초기화됐지만 등록된 live entry 0개 → fallback.
	setupWredisForTest(t)
	got := resolveDynamicUrl(testServiceType, testStaticURL)
	if got != testStaticURL {
		t.Errorf("got %q, want static fallback %q (no live nodes)", got, testStaticURL)
	}
}

func TestResolveDynamicUrl_ReturnsLiveNodeAddr(t *testing.T) {
	setupWredisForTest(t)
	reg, err := wredis.Register(testServiceType, 1, "10.0.0.5:9001", "v1.0", func() int32 { return 0 })
	if err != nil {
		t.Fatalf("wredis.Register: %v", err)
	}
	defer reg.Stop()

	got := resolveDynamicUrl(testServiceType, testStaticURL)
	want := "http://10.0.0.5:9001"
	if got != want {
		t.Errorf("got %q, want dynamic %q (registry has 1 live node)", got, want)
	}
}

func TestResolveDynamicUrl_PicksOneOfRegisteredLive(t *testing.T) {
	// P2C 가 두 entry 중 하나를 선택. intn 미주입 — 어느 addr 든 registered 중
	// 하나여야 한다. ccu 비교 자체의 결정성 검증은 다음 테스트.
	setupWredisForTest(t)
	reg1, err := wredis.Register(testServiceType, 1, "10.0.0.1:9001", "v1", func() int32 { return 100 })
	if err != nil {
		t.Fatalf("Register 1: %v", err)
	}
	defer reg1.Stop()
	reg2, err := wredis.Register(testServiceType, 2, "10.0.0.2:9001", "v1", func() int32 { return 50 })
	if err != nil {
		t.Fatalf("Register 2: %v", err)
	}
	defer reg2.Stop()

	got := resolveDynamicUrl(testServiceType, testStaticURL)
	if got != "http://10.0.0.1:9001" && got != "http://10.0.0.2:9001" {
		t.Errorf("got %q, want one of registered live URLs", got)
	}
	if got == testStaticURL {
		t.Errorf("fell back to static %q while live entries exist", testStaticURL)
	}
}

func TestResolveDynamicUrl_E2_PicksLowerCcuWithDeterministicIntn(t *testing.T) {
	// E2 강화 검증: deterministic intn 으로 P2C 가 ccu 적은 쪽 (50) 선택을 보장.
	// 단, ListLive 의 반환 순서는 Redis SCAN 순서이며 결정적 아님 — 그래서 두
	// nodes 의 ccu 가 항상 다른 값이라면 어느 순서로 와도 P2C 가 50 을 픽한다.
	setupWredisForTest(t)
	reg1, err := wredis.Register(testServiceType, 1, "10.0.0.1:9001", "v1", func() int32 { return 100 })
	if err != nil {
		t.Fatalf("Register 1: %v", err)
	}
	defer reg1.Stop()
	reg2, err := wredis.Register(testServiceType, 2, "10.0.0.2:9001", "v1", func() int32 { return 50 })
	if err != nil {
		t.Fatalf("Register 2: %v", err)
	}
	defer reg2.Stop()

	// intn=0,0 → P2C 가 nodes[0] 와 nodes[1] 둘 다 sample → 둘의 ccu 비교 → 50 우승.
	// 두 nodes 의 ccu 가 unique 라 ListLive 의 순서와 무관하게 50 (= NodeId 2) 이 픽됨.
	origIntn := fnP2CIntn
	fnP2CIntn = func(n int) int { return 0 }
	t.Cleanup(func() { fnP2CIntn = origIntn })

	got := resolveDynamicUrl(testServiceType, testStaticURL)
	if got != "http://10.0.0.2:9001" {
		t.Errorf("got %q, want http://10.0.0.2:9001 (P2C must pick lower-ccu=50 node)", got)
	}
}

func TestResolveDynamicUrl_IndependentServiceTypes(t *testing.T) {
	// "lobbyd" 등록 — "pushd" 조회는 여전히 fallback 이어야 한다.
	setupWredisForTest(t)
	reg, err := wredis.Register(testServiceType, 1, "10.0.0.1:9001", "v1", func() int32 { return 0 })
	if err != nil {
		t.Fatalf("Register lobbyd: %v", err)
	}
	defer reg.Stop()

	if got := resolveDynamicUrl(testServiceType, testStaticURL); got != "http://10.0.0.1:9001" {
		t.Errorf("lobbyd resolve got %q, want dynamic", got)
	}
	if got := resolveDynamicUrl(testServiceType2, testStaticURLChat); got != testStaticURLChat {
		t.Errorf("pushd resolve got %q, want fallback %q", got, testStaticURLChat)
	}
}

func TestResolveDynamicUrl_PrependsHttpScheme(t *testing.T) {
	// addr 는 "host:port" 형태로 저장됨 (scheme 없음). resolveDynamicUrl 이
	// "http://" 를 prepend 해 완전 URL 반환. 스킴 누락 회귀 방지.
	setupWredisForTest(t)
	reg, err := wredis.Register(testServiceType, 7, "lobbyd-host.internal:9001", "v1", func() int32 { return 0 })
	if err != nil {
		t.Fatalf("Register: %v", err)
	}
	defer reg.Stop()

	got := resolveDynamicUrl(testServiceType, testStaticURL)
	want := "http://lobbyd-host.internal:9001"
	if got != want {
		t.Errorf("got %q, want %q (scheme prepended)", got, want)
	}
}
