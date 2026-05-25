package hub

import (
	"fs1/cms"
	"testing"
)

// D3 의 hub 라이프사이클 wiring 단위 테스트 — subscribeForSession /
// unsubscribeForSession / OnUserJoinGuild / OnUserLeaveGuild 가 dispatcher 의
// 적절한 ref-count API 를 호출하는지 검증. dispatcher 자체의 ref-count semantics
// 는 pubsub_dispatcher_test.go 가 커버한다.

// withTestDispatcher 가 gPubSubDispatcher 전역을 recordingSubscriber seam 으로
// swap. t.Cleanup 으로 원복.
func withTestDispatcher(t *testing.T) *recordingSubscriber {
	t.Helper()
	orig := gPubSubDispatcher
	d, r := newDispatcherWithRecorder()
	gPubSubDispatcher = d
	t.Cleanup(func() { gPubSubDispatcher = orig })
	return r
}

func TestSubscribeForSession_NoGuild_SubscribesNotifyAndGameUser(t *testing.T) {
	r := withTestDispatcher(t)
	s := NewFPushSession(cms.FUserId(11), "alice", 1, cms.GuildIdInvalid)

	subscribeForSession(s)

	if len(r.subCalls) != 2 {
		t.Fatalf("subCalls = %v, want 2 entries", r.subCalls)
	}
	wantSet := map[string]bool{"notify:user:11": false, "game:user:11": false}
	for _, c := range r.subCalls {
		if _, ok := wantSet[c]; !ok {
			t.Errorf("unexpected subscribe channel %q", c)
		}
		wantSet[c] = true
	}
	for c, seen := range wantSet {
		if !seen {
			t.Errorf("missing subscribe for %q", c)
		}
	}
}

func TestSubscribeForSession_WithGuild_SubscribesAllChannels(t *testing.T) {
	r := withTestDispatcher(t)
	s := NewFPushSession(cms.FUserId(12), "bob", 2, cms.FGuildId(50))

	subscribeForSession(s)

	if len(r.subCalls) != 3 {
		t.Fatalf("subCalls = %v, want 3 entries", r.subCalls)
	}
	wantSet := map[string]bool{"notify:user:12": false, "game:user:12": false, "chat:guild:50": false}
	for _, c := range r.subCalls {
		if _, ok := wantSet[c]; !ok {
			t.Errorf("unexpected subscribe channel %q", c)
		}
		wantSet[c] = true
	}
	for c, seen := range wantSet {
		if !seen {
			t.Errorf("missing subscribe for %q", c)
		}
	}
}

func TestUnsubscribeForSession_Symmetric(t *testing.T) {
	r := withTestDispatcher(t)
	s := NewFPushSession(cms.FUserId(13), "carol", 3, cms.FGuildId(99))

	subscribeForSession(s)
	unsubscribeForSession(s)

	if len(r.unsubCalls) != 3 {
		t.Fatalf("unsubCalls = %v, want 3 entries", r.unsubCalls)
	}
	wantSet := map[string]bool{"notify:user:13": false, "game:user:13": false, "chat:guild:99": false}
	for _, c := range r.unsubCalls {
		if _, ok := wantSet[c]; !ok {
			t.Errorf("unexpected unsubscribe channel %q", c)
		}
		wantSet[c] = true
	}
	for c, seen := range wantSet {
		if !seen {
			t.Errorf("missing unsubscribe for %q", c)
		}
	}
}

func TestOnUserJoinGuild_InvalidGuildId_NoOp(t *testing.T) {
	r := withTestDispatcher(t)

	OnUserJoinGuild(cms.GuildIdInvalid)

	if len(r.subCalls) != 0 {
		t.Errorf("subCalls = %v, want [] (invalid guild must not subscribe)", r.subCalls)
	}
}

func TestOnUserJoinGuild_ValidGuildId_BumpsRefcount(t *testing.T) {
	r := withTestDispatcher(t)

	OnUserJoinGuild(cms.FGuildId(7))
	OnUserJoinGuild(cms.FGuildId(7)) // 두 번째 가입자 — ref=2

	if len(r.subCalls) != 1 || r.subCalls[0] != "chat:guild:7" {
		t.Errorf("subCalls = %v, want exactly one [chat:guild:7] (dup must ref-count)", r.subCalls)
	}
}

func TestOnUserLeaveGuild_LastReleaseUnsubscribes(t *testing.T) {
	r := withTestDispatcher(t)
	OnUserJoinGuild(cms.FGuildId(7))

	OnUserLeaveGuild(cms.FGuildId(7))

	if len(r.unsubCalls) != 1 || r.unsubCalls[0] != "chat:guild:7" {
		t.Errorf("unsubCalls = %v, want [chat:guild:7]", r.unsubCalls)
	}
}

// TestGuildLeaveThenLogout_NoDoubleDecrement — code-reviewer 가 제기한 "double
// decrement underflow" 시나리오의 회귀 가드.
//
// 시퀀스: 사용자 A 가 guild 7 가입 → A 가 LeaveGuildChannel → A 가 logout. dispatcher
// 의 chat:guild:7 ref-count 가 정확히 0 으로 돌아오는지 (음수 / lingering 없음).
//
// 핵심: `handleLeaveGuildChannel` 가 OnUserLeaveGuild 호출 *전에* `s.SetGuildId(0)`
// (= GuildIdInvalid) 로 reset 한다. 따라서 logout 시 `unsubscribeForSession` 의
// `if gid := s.GuildId(); gid != cms.GuildIdInvalid` 분기가 false → chat:guild:7
// 에 대한 UnsubscribeGuild 가 재호출되지 않는다.
//
// 이 invariant 가 깨지면 (예: 누군가 SetGuildId(0) 호출을 OnUserLeaveGuild 뒤로
// 옮기거나 GuildIdInvalid 정의가 바뀌면) 두 번 unsubscribe → 다른 사용자의 ref-count
// 까지 silently 깎이는 회귀가 발생한다.
func TestGuildLeaveThenLogout_NoDoubleDecrement(t *testing.T) {
	r := withTestDispatcher(t)
	s := NewFPushSession(cms.FUserId(31), "alice", uint64(100), cms.FGuildId(7))

	// 1) register — notify:user:31 + chat:guild:7 subscribe (각 ref=1).
	subscribeForSession(s)

	// 2) handleLeaveGuildChannel 의 핵심 두 단계 재현:
	//    a) s.SetGuildId(0)  — guild 상태 reset 먼저.
	//    b) OnUserLeaveGuild(7) — dispatcher ref-count 감소.
	s.SetGuildId(cms.GuildIdInvalid)
	OnUserLeaveGuild(cms.FGuildId(7))

	// 이 시점 r.unsubCalls = [chat:guild:7] (ref 1→0, real unsubscribe).
	if len(r.unsubCalls) != 1 || r.unsubCalls[0] != "chat:guild:7" {
		t.Fatalf("after LeaveGuildChannel: unsubCalls = %v, want [chat:guild:7]", r.unsubCalls)
	}

	// 3) unregisterUser → unsubscribeForSession. s.GuildId() 가 GuildIdInvalid 라
	//    chat:guild:7 의 두 번째 UnsubscribeGuild 가 호출되면 안 된다.
	unsubscribeForSession(s)

	// 최종 r.unsubCalls = [chat:guild:7, notify:user:31, game:user:31] — chat:guild:7 가 한 번만.
	if len(r.unsubCalls) != 3 {
		t.Fatalf("after logout: unsubCalls = %v, want 3 entries", r.unsubCalls)
	}
	// chat:guild:7 가 정확히 한 번만 unsubscribe 됐는지 — double-decrement 검증.
	guildUnsubCount := 0
	for _, c := range r.unsubCalls {
		if c == "chat:guild:7" {
			guildUnsubCount++
		}
	}
	if guildUnsubCount != 1 {
		t.Errorf("chat:guild:7 unsubscribe count = %d, want 1 (double-decrement regression)",
			guildUnsubCount)
	}
}

func TestHubLifecycleHelpers_NilDispatcher_NoPanic(t *testing.T) {
	// gPubSubDispatcher 가 nil (테스트 환경 / wredis 미초기화) 일 때 helpers 가
	// 안전하게 noop 인지 검증. 운영 코드가 dispatcher 부재를 가정하는 부분 (예:
	// hub.RegisterUserIfNotExists / unregisterUser) 의 안전망.
	orig := gPubSubDispatcher
	gPubSubDispatcher = nil
	t.Cleanup(func() { gPubSubDispatcher = orig })

	s := NewFPushSession(cms.FUserId(99), "noop", 9, cms.FGuildId(1))

	subscribeForSession(s)
	unsubscribeForSession(s)
	OnUserJoinGuild(cms.FGuildId(7))
	OnUserLeaveGuild(cms.FGuildId(7))
}

// RegisterUserIfNotExists / UnregisterUser 의 통합 wiring 은 위 helper 단위
// 테스트 (subscribeForSession / unsubscribeForSession / OnUserJoinGuild /
// OnUserLeaveGuild) 가 동등하게 커버하므로 별도 entry-point 테스트는 생략.
// gHub 전역의 hub.Start() 호출 (word filter load, cache, idle reaper) 의 무게에
// 비해 추가 신호 가치가 낮다.
