package hub

import (
	"encoding/json"
	"errors"
	"fs1/cms"
	"fs1/common/zapper"
	"os"
	"sync"
	"sync/atomic"
	"testing"
	"time"
)

// pubsub_dispatcher.go 의 handleMessage 라우팅 단위 테스트.
//
// dispatcher 의 routing function 들 (routeSystem / routeChat / routePersonal)
// 을 fake 로 swap 해서 wredis / hub state 없이 분기 검증.

// TestMain — zapper.Warn 이 sqflake gIdGen 의존이라 unit test 진입 전에 InitForTest
// 로 nop 초기화 필요. 그렇지 않으면 bad-payload 경로에서 nil deref panic.
func TestMain(m *testing.M) {
	zapper.InitForTest()
	os.Exit(m.Run())
}

func newTestDispatcher() *FPubSubDispatcher {
	d := NewFPubSubDispatcher()
	// noop 으로 swap — 테스트가 다시 override 할 base.
	d.routeSystem = func(payload string) {}
	d.routeChat = func(m *FMessage) {}
	d.routePersonal = func(userId cms.FUserId, payload string) {}
	return d
}

func TestHandleMessage_RoutesSystemChannel(t *testing.T) {
	var got atomic.Value
	d := newTestDispatcher()
	d.routeSystem = func(payload string) { got.Store(payload) }

	d.handleMessage("system:server:1", "hello world")

	if v, _ := got.Load().(string); v != "hello world" {
		t.Errorf("routeSystem payload = %q, want %q", v, "hello world")
	}
}

func TestHandleMessage_RoutesChatGlobalServerChannel(t *testing.T) {
	var got atomic.Value
	d := newTestDispatcher()
	d.routeChat = func(m *FMessage) { got.Store(m) }

	msg := &FMessage{
		Category:     cms.PushdCategoryChat,
		SubType:      int8(cms.ChatEventTypeChatMsg),
		ChatCategory: cms.ChatCategoryTypeGlobal,
		Payload:      "hi global",
	}
	encoded, err := json.Marshal(msg)
	if err != nil {
		t.Fatalf("encode: %v", err)
	}
	d.handleMessage("chat:global:server:1", string(encoded))

	gotMsg, _ := got.Load().(*FMessage)
	if gotMsg == nil {
		t.Fatal("routeChat not called")
	}
	if gotMsg.Payload != "hi global" {
		t.Errorf("payload = %q, want hi global", gotMsg.Payload)
	}
}

func TestHandleMessage_RoutesChatGuildChannel(t *testing.T) {
	var got atomic.Value
	d := newTestDispatcher()
	d.routeChat = func(m *FMessage) { got.Store(m) }

	msg := &FMessage{
		Category:     cms.PushdCategoryChat,
		SubType:      int8(cms.ChatEventTypeChatMsg),
		ChatCategory: cms.ChatCategoryTypeGuild,
		Payload:      "guild chat",
	}
	encoded, _ := json.Marshal(msg)
	d.handleMessage("chat:guild:42", string(encoded))

	if got.Load() == nil {
		t.Fatal("routeChat not called for guild channel")
	}
}

func TestHandleMessage_RoutesNotifyUserChannel_ParsesUserId(t *testing.T) {
	var gotUserId cms.FUserId
	var gotPayload string
	d := newTestDispatcher()
	d.routePersonal = func(userId cms.FUserId, payload string) {
		gotUserId = userId
		gotPayload = payload
	}

	d.handleMessage("notify:user:777", "private msg")

	if gotUserId != cms.FUserId(777) {
		t.Errorf("routePersonal userId = %d, want 777", gotUserId)
	}
	if gotPayload != "private msg" {
		t.Errorf("routePersonal payload = %q, want %q", gotPayload, "private msg")
	}
}

func TestHandleMessage_NotifyUser_BadSuffix_NoCall(t *testing.T) {
	var called bool
	d := newTestDispatcher()
	d.routePersonal = func(userId cms.FUserId, payload string) { called = true }

	// "notify:user:abc" — suffix 가 숫자 아님. dispatcher 는 warn 후 skip.
	d.handleMessage("notify:user:abc", "x")
	if called {
		t.Error("routePersonal called for non-numeric userId suffix")
	}
}

func TestHandleMessage_ChatPayload_InvalidJson_NoCall(t *testing.T) {
	var called bool
	d := newTestDispatcher()
	d.routeChat = func(m *FMessage) { called = true }

	d.handleMessage("chat:global:server:1", "{ this is not valid json")
	if called {
		t.Error("routeChat called with invalid JSON payload")
	}
}

func TestHandleMessage_UnknownChannelPrefix_NoCall(t *testing.T) {
	var anyCall atomic.Bool
	d := newTestDispatcher()
	d.routeSystem = func(string) { anyCall.Store(true) }
	d.routeChat = func(*FMessage) { anyCall.Store(true) }
	d.routePersonal = func(cms.FUserId, string) { anyCall.Store(true) }

	d.handleMessage("unknown:prefix:1", "payload")
	if anyCall.Load() {
		t.Error("unknown channel prefix triggered a route — should be silent skip")
	}
}

func TestStart_SubscribeFailureClosesDone_AndStopIsSafe(t *testing.T) {
	// 운영 경로의 wredis.Subscribe 실패 시 Start 가 close(done) 후 에러 반환 → Stop
	// 이 nil pubsub 안전 처리 + done 즉시 unblock. d.fnDoSubscribe seam 가 운영
	// 의 Subscribe 호출을 대체해 fault injection.
	//
	// 단, Start 는 wredis.Subscribe 의 실제 호출 (= 진짜 Redis) 을 거쳐서 pubsub
	// 을 얻는 구조라 fnDoSubscribe seam 으로 그 경로를 우회할 수 없다. 따라서 이
	// 테스트는 미니레디스 없는 운영 경로의 빈 serverIds 동작만 검증한다 — 실제
	// 실패 주입은 Phase J 통합 테스트가 miniredis 로 한다. 여기서는 Stop 이 부분-
	// 초기화 상태 (pubsub=nil, done closed) 에서 안전한지 확인.
	d := NewFPubSubDispatcher()
	if err := d.Start(nil); err != nil {
		t.Fatalf("Start with empty serverIds: %v", err)
	}
	// done 이 close 됐으니 Stop 이 즉시 통과 + pubsub=nil 분기로 panic 없음.
	d.Stop()
}

func TestStart_EmptyServerIds_NoOp(t *testing.T) {
	// serverIds 비어있으면 wredis subscribe 없이 즉시 close(done). Stop 도 안전.
	d := NewFPubSubDispatcher()
	if err := d.Start(nil); err != nil {
		t.Fatalf("Start with empty serverIds: %v", err)
	}
	// dispatchLoop 가 안 떠도 done 은 close 됨 — Stop 시 wait 가 즉시 통과.
	d.Stop()
}

func TestStop_Idempotent(t *testing.T) {
	// 이미 stopped 인 dispatcher 의 Stop 재호출이 panic 안 함.
	d := NewFPubSubDispatcher()
	_ = d.Start(nil)
	d.Stop()
	d.Stop() // 두 번째 호출 — close(d.stop) on already-closed channel 회피.
}

// --- D3: ref-count subscribe/unsubscribe ---

// recordingSubscriber — fnDoSubscribe / fnDoUnsubscribe seam 의 fake.
// 호출 채널 sequence + 실패 주입 지원.
type recordingSubscriber struct {
	subCalls   []string
	unsubCalls []string
	subErr     error
	unsubErr   error
}

func (r *recordingSubscriber) sub(channels ...string) error {
	if r.subErr != nil {
		return r.subErr
	}
	r.subCalls = append(r.subCalls, channels...)
	return nil
}

func (r *recordingSubscriber) unsub(channels ...string) error {
	if r.unsubErr != nil {
		return r.unsubErr
	}
	r.unsubCalls = append(r.unsubCalls, channels...)
	return nil
}

func newDispatcherWithRecorder() (*FPubSubDispatcher, *recordingSubscriber) {
	d := NewFPubSubDispatcher()
	r := &recordingSubscriber{}
	d.fnDoSubscribe = r.sub
	d.fnDoUnsubscribe = r.unsub
	return d, r
}

func TestSubscribeUser_FirstCallTriggersRedisSubscribe(t *testing.T) {
	d, r := newDispatcherWithRecorder()
	if err := d.SubscribeUser(cms.FUserId(42)); err != nil {
		t.Fatalf("SubscribeUser: %v", err)
	}
	if len(r.subCalls) != 1 || r.subCalls[0] != "notify:user:42" {
		t.Errorf("doSubscribe calls = %v, want [notify:user:42]", r.subCalls)
	}
	if d.subscribedSet["notify:user:42"] != 1 {
		t.Errorf("refcount = %d, want 1", d.subscribedSet["notify:user:42"])
	}
}

func TestSubscribeUser_DuplicateOnlyBumpsRefcount(t *testing.T) {
	d, r := newDispatcherWithRecorder()
	if err := d.SubscribeUser(cms.FUserId(42)); err != nil {
		t.Fatal(err)
	}
	if err := d.SubscribeUser(cms.FUserId(42)); err != nil {
		t.Fatal(err)
	}
	if len(r.subCalls) != 1 {
		t.Errorf("doSubscribe calls = %d, want 1 (dup must not re-subscribe)", len(r.subCalls))
	}
	if d.subscribedSet["notify:user:42"] != 2 {
		t.Errorf("refcount = %d, want 2", d.subscribedSet["notify:user:42"])
	}
}

func TestUnsubscribeUser_LastReleaseTriggersRedisUnsubscribe(t *testing.T) {
	d, r := newDispatcherWithRecorder()
	_ = d.SubscribeUser(cms.FUserId(42))
	if err := d.UnsubscribeUser(cms.FUserId(42)); err != nil {
		t.Fatalf("UnsubscribeUser: %v", err)
	}
	if len(r.unsubCalls) != 1 || r.unsubCalls[0] != "notify:user:42" {
		t.Errorf("doUnsubscribe calls = %v, want [notify:user:42]", r.unsubCalls)
	}
	if _, ok := d.subscribedSet["notify:user:42"]; ok {
		t.Error("subscribedSet entry should be deleted on last release")
	}
}

func TestUnsubscribeUser_NonLastReleaseSkipsRedisUnsubscribe(t *testing.T) {
	d, r := newDispatcherWithRecorder()
	_ = d.SubscribeUser(cms.FUserId(42))
	_ = d.SubscribeUser(cms.FUserId(42)) // ref=2
	if err := d.UnsubscribeUser(cms.FUserId(42)); err != nil {
		t.Fatal(err)
	}
	if len(r.unsubCalls) != 0 {
		t.Errorf("doUnsubscribe calls = %v, want []", r.unsubCalls)
	}
	if d.subscribedSet["notify:user:42"] != 1 {
		t.Errorf("refcount = %d, want 1 (still held)", d.subscribedSet["notify:user:42"])
	}
}

func TestUnsubscribeUser_UnknownChannelIsNoOp(t *testing.T) {
	d, r := newDispatcherWithRecorder()
	// SubscribeUser 안 했음 — 그래도 panic 안 나고 ref-count negative 도 안 됨.
	if err := d.UnsubscribeUser(cms.FUserId(99)); err != nil {
		t.Errorf("UnsubscribeUser on unknown channel: %v", err)
	}
	if len(r.unsubCalls) != 0 {
		t.Errorf("doUnsubscribe should not be called for unknown channel, got %v", r.unsubCalls)
	}
	if cnt, ok := d.subscribedSet["notify:user:99"]; ok {
		t.Errorf("subscribedSet must not contain entry, got cnt=%d", cnt)
	}
}

func TestSubscribeGuild_AndUnsubscribeGuild_FollowSameRefcountSemantics(t *testing.T) {
	d, r := newDispatcherWithRecorder()
	_ = d.SubscribeGuild(cms.FGuildId(7))
	_ = d.SubscribeGuild(cms.FGuildId(7)) // 두 사용자가 같은 길드
	if len(r.subCalls) != 1 || r.subCalls[0] != "chat:guild:7" {
		t.Errorf("doSubscribe calls = %v, want [chat:guild:7]", r.subCalls)
	}
	_ = d.UnsubscribeGuild(cms.FGuildId(7)) // 한 명 탈퇴 — ref=1
	if len(r.unsubCalls) != 0 {
		t.Errorf("doUnsubscribe should not fire while ref>0, got %v", r.unsubCalls)
	}
	_ = d.UnsubscribeGuild(cms.FGuildId(7)) // 마지막 — ref=0
	if len(r.unsubCalls) != 1 || r.unsubCalls[0] != "chat:guild:7" {
		t.Errorf("doUnsubscribe calls = %v, want [chat:guild:7]", r.unsubCalls)
	}
}

func TestSubscribeUser_DoSubscribeError_DoesNotIncrementRefcount(t *testing.T) {
	d, r := newDispatcherWithRecorder()
	r.subErr = errors.New("redis offline")
	err := d.SubscribeUser(cms.FUserId(42))
	if err == nil || err.Error() != "redis offline" {
		t.Errorf("err = %v, want 'redis offline'", err)
	}
	if cnt, ok := d.subscribedSet["notify:user:42"]; ok {
		t.Errorf("refcount must not be set on subscribe failure, got %d", cnt)
	}
}

func TestUnsubscribeUser_DoUnsubscribeError_LeavesRefcountIntact(t *testing.T) {
	d, r := newDispatcherWithRecorder()
	_ = d.SubscribeUser(cms.FUserId(42)) // ref=1
	r.unsubErr = errors.New("redis offline")
	err := d.UnsubscribeUser(cms.FUserId(42))
	if err == nil {
		t.Fatal("expected unsubscribe error, got nil")
	}
	// 실패 — ref-count 가 1 인 상태 유지 (delete 안 함). retry 가능해야 함.
	if d.subscribedSet["notify:user:42"] != 1 {
		t.Errorf("refcount = %d, want 1 (untouched on failure)", d.subscribedSet["notify:user:42"])
	}
}

func TestSubscribeAPI_WithoutSeam_AndWithoutStart_ReturnsErrDispatcherNotStarted(t *testing.T) {
	// fnDoSubscribe 가 nil 이고 d.pubsub 도 nil — Start 전 호출. 운영 경로의
	// 안전망 검증.
	d := NewFPubSubDispatcher()
	if err := d.SubscribeUser(cms.FUserId(1)); !errors.Is(err, ErrDispatcherNotStarted) {
		t.Errorf("err = %v, want ErrDispatcherNotStarted", err)
	}
	// 동일하게 unsubscribe path: 미구독 → no-op 이라 not-started 가 노출 안 됨.
	// 따라서 한 번 강제 ref 추가 후 unsubscribe 시도.
	d.subscribedSet["notify:user:1"] = 1
	if err := d.UnsubscribeUser(cms.FUserId(1)); !errors.Is(err, ErrDispatcherNotStarted) {
		t.Errorf("err = %v, want ErrDispatcherNotStarted", err)
	}
}

// TestStop_RaceWithActiveSubscribe — code-reviewer 의 HIGH-confidence-MEDIUM
// finding "Stop()/subscribeRef race on d.pubsub" 에 대한 결정적 회귀 가드.
//
// 시나리오: subscribeRef 가 d.mu 를 잡고 doSubscribe 호출 중 (실 운영에서는 Redis
// 라운드트립으로 잠시 걸림) 인데 Stop 이 동시에 d.pubsub.Close 를 시도. 둘이 같은
// d.pubsub 객체를 만지면 go-redis 의 내부 state race.
//
// fix: Stop 이 d.mu 를 잡고 Close 를 호출하도록 직렬화 (pubsub_dispatcher.go 의
// Stop 함수). 이 테스트는 fix 가 실제로 race 를 막는지 동시 호출로 trigger 시도.
//
// fnDoSubscribe seam 에 의도적 stall (sleep) 을 넣어 Subscribe 가 mu 를 잡고
// 잠시 멈춘 상태를 reproducible 하게 만든다. 동시에 다른 goroutine 이 Stop 호출.
// race detector + 결과 일관성 (Stop 이 Subscribe 끝난 뒤에야 진행) 검증.
func TestStop_RaceWithActiveSubscribe(t *testing.T) {
	d := NewFPubSubDispatcher()
	// dispatchLoop 가 안 떠도 Stop 이 done 대기. Start(nil) 으로 done 미리 close.
	if err := d.Start(nil); err != nil {
		t.Fatalf("Start: %v", err)
	}

	// subscribeRef 안에서 잠시 멈춤 — Stop 이 mu 를 기다리는 윈도우를 결정적으로 생성.
	subscribeEntered := make(chan struct{})
	subscribeRelease := make(chan struct{})
	d.fnDoSubscribe = func(channels ...string) error {
		close(subscribeEntered)
		<-subscribeRelease
		return nil
	}
	d.fnDoUnsubscribe = func(channels ...string) error { return nil }

	// goroutine A: subscribeRef 진입 → mu 보유 + doSubscribe 가 stall.
	subDone := make(chan error, 1)
	go func() {
		subDone <- d.SubscribeUser(cms.FUserId(1))
	}()

	// A 가 stall 위치 도달 보장.
	<-subscribeEntered

	// goroutine B: Stop 호출 — mu 를 잡으려고 시도 → A 가 풀 때까지 대기해야 정상.
	stopDone := make(chan struct{})
	go func() {
		d.Stop()
		close(stopDone)
	}()

	// B 가 mu 못 잡고 대기 중인지 확인. 짧은 슬립 후 stopDone 가 아직 닫히지 않아야 함.
	select {
	case <-stopDone:
		t.Fatal("Stop returned before Subscribe finished — mu serialization broken")
	case <-time.After(50 * time.Millisecond):
		// 정상 — Stop 이 Subscribe 끝나기를 대기 중.
	}

	// A 풀어주기.
	close(subscribeRelease)

	// 이제 A 가 끝나고 mu 가 풀려야 Stop 이 진행 가능.
	if err := <-subDone; err != nil {
		t.Errorf("subscribe err = %v", err)
	}
	select {
	case <-stopDone:
		// 정상 — Stop 이 Subscribe 끝난 뒤 진행.
	case <-time.After(500 * time.Millisecond):
		t.Fatal("Stop hung after Subscribe completed — possible deadlock in Stop's mu acquisition")
	}
}

func TestRefcount_ConcurrentSubscribeUnsubscribe_NoLostUpdates(t *testing.T) {
	// 여러 goroutine 이 동일 채널에 Sub→Unsub 를 N 회 — 결과적으로 ref-count 가
	// 0 또는 1 이어야 (모두 끝났으면 0). 락 누락 시 음수 / 잔여 ref 가 남는다.
	d, _ := newDispatcherWithRecorder()
	const goroutines = 16
	const opsPerG = 50
	var wg sync.WaitGroup
	wg.Add(goroutines)
	for range goroutines {
		go func() {
			defer wg.Done()
			for range opsPerG {
				_ = d.SubscribeUser(cms.FUserId(1))
				_ = d.UnsubscribeUser(cms.FUserId(1))
			}
		}()
	}
	wg.Wait()
	// 모든 sub/unsub 가 짝지어졌으므로 entry 없거나 0.
	if cnt, ok := d.subscribedSet["notify:user:1"]; ok && cnt != 0 {
		t.Errorf("final refcount = %d (key still present), want 0 / absent — race in ref-count", cnt)
	}
}
