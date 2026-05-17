package hub

import (
	"fs1/cms"
	"slices"
	"sync/atomic"
	"testing"
	"time"
)

// idle_reaper.go 의 ReapIdleSessions / RunIdleReaperLoop 단위 테스트.
//
// FPushSession 의 직접 구성 (NewFPushSession) + lastActivityUnix 수동 설정으로
// idle 시나리오 시뮬레이션. 실 hub state 없이 DI 로 검증.

func makeTestSession(id uint64, lastUnix int64) *FPushSession {
	s := NewFPushSession(cms.FUserId(id), "user", id, cms.GuildIdInvalid)
	s.lastActivityUnix.Store(lastUnix)
	return s
}

func TestReapIdleSessions_ReapsOnlyIdle(t *testing.T) {
	now := time.Unix(1_000_000, 0)
	timeout := 300 * time.Second
	// 활성 (last=now-100), idle (last=now-500), 매우 오래된 idle (last=now-10000).
	active := makeTestSession(1, now.Unix()-100)
	idleA := makeTestSession(2, now.Unix()-500)
	idleB := makeTestSession(3, now.Unix()-10000)

	var unregistered []uint64
	deps := &FIdleReaperDeps{
		EachSession: func(cb func(*FPushSession)) {
			cb(active)
			cb(idleA)
			cb(idleB)
		},
		Unregister: func(id uint64) bool {
			unregistered = append(unregistered, id)
			return true
		},
		Now: func() time.Time { return now },
	}

	reaped := ReapIdleSessions(deps, timeout)
	if len(reaped) != 2 {
		t.Errorf("reaped=%v, want 2 (idleA=2, idleB=3)", reaped)
	}
	if !slices.Contains(reaped, 2) || !slices.Contains(reaped, 3) {
		t.Errorf("reaped=%v, want both 2 and 3", reaped)
	}
	if slices.Contains(reaped, 1) {
		t.Errorf("reaped contains active session 1 — should be skipped")
	}
	if !slices.Equal(unregistered, reaped) {
		t.Errorf("unregistered=%v, reaped=%v — should match", unregistered, reaped)
	}
}

func TestReapIdleSessions_NoIdle_NoOp(t *testing.T) {
	now := time.Unix(1_000_000, 0)
	timeout := 300 * time.Second
	s := makeTestSession(1, now.Unix()-10) // fresh

	var unregisterCalls int
	deps := &FIdleReaperDeps{
		EachSession: func(cb func(*FPushSession)) { cb(s) },
		Unregister: func(id uint64) bool {
			unregisterCalls++
			return true
		},
		Now: func() time.Time { return now },
	}

	reaped := ReapIdleSessions(deps, timeout)
	if len(reaped) != 0 {
		t.Errorf("reaped=%v, want 0", reaped)
	}
	if unregisterCalls != 0 {
		t.Errorf("unregister calls=%d, want 0 (no idle)", unregisterCalls)
	}
}

func TestReapIdleSessions_BoundaryAtTimeout(t *testing.T) {
	now := time.Unix(1_000_000, 0)
	timeout := 300 * time.Second
	// last == now - timeout 인 session — cutoff 동일이므로 < cutoff false → keep.
	atCutoff := makeTestSession(1, now.Unix()-300)
	// last < cutoff 인 session — reap.
	justOver := makeTestSession(2, now.Unix()-301)

	deps := &FIdleReaperDeps{
		EachSession: func(cb func(*FPushSession)) {
			cb(atCutoff)
			cb(justOver)
		},
		Unregister: func(id uint64) bool { return true },
		Now:        func() time.Time { return now },
	}

	reaped := ReapIdleSessions(deps, timeout)
	if len(reaped) != 1 || reaped[0] != 2 {
		t.Errorf("reaped=%v, want [2] (boundary atCutoff kept, justOver reaped)", reaped)
	}
}

func TestReapIdleSessions_UnregisterReturnsFalse_ExcludesFromResult(t *testing.T) {
	// Unregister 가 false 반환 = session 이 이미 정리됨 (race). 정리 안 된 걸로
	// 보고하지 않아야 reaped 의 정의에 충실.
	now := time.Unix(1_000_000, 0)
	timeout := 300 * time.Second
	s1 := makeTestSession(1, now.Unix()-500)
	s2 := makeTestSession(2, now.Unix()-500)

	deps := &FIdleReaperDeps{
		EachSession: func(cb func(*FPushSession)) { cb(s1); cb(s2) },
		Unregister: func(id uint64) bool {
			return id == 2 // s1 race-lost
		},
		Now: func() time.Time { return now },
	}

	reaped := ReapIdleSessions(deps, timeout)
	if len(reaped) != 1 || reaped[0] != 2 {
		t.Errorf("reaped=%v, want [2] (s1 race-lost so not reported)", reaped)
	}
}

func TestRunIdleReaperLoop_StopsOnSignal(t *testing.T) {
	var calls atomic.Int32
	deps := &FIdleReaperDeps{
		EachSession: func(cb func(*FPushSession)) { calls.Add(1) },
		Unregister:  func(id uint64) bool { return true },
		Now:         time.Now,
	}
	stop := make(chan struct{})

	done := make(chan struct{})
	go func() {
		RunIdleReaperLoop(deps, 1*time.Hour, 30*time.Millisecond, stop, nil)
		close(done)
	}()
	time.Sleep(100 * time.Millisecond)
	close(stop)

	select {
	case <-done:
	case <-time.After(500 * time.Millisecond):
		t.Fatal("RunIdleReaperLoop did not exit within 500ms after stop")
	}
	// 1-10 의 넓은 허용 — eager 첫 reap (1) + 30ms period × 100ms window (≈3) +
	// CI 스케줄링 jitter 흡수. 주된 목적은 (a) loop 가 최소 한 번은 돌고
	// (b) stop 후 깔끔히 종료한다는 것이지, 정확한 tick 횟수가 아님.
	if n := calls.Load(); n < 1 || n > 10 {
		t.Errorf("EachSession calls=%d, want 1-10 (CI jitter absorption)", n)
	}
}

func TestRunIdleReaperLoop_InvokesOnReapCallback(t *testing.T) {
	now := time.Unix(1_000_000, 0)
	staleSession := makeTestSession(42, now.Unix()-1000)
	var callbackInvoked atomic.Int32
	deps := &FIdleReaperDeps{
		EachSession: func(cb func(*FPushSession)) { cb(staleSession) },
		Unregister:  func(id uint64) bool { return true },
		Now:         func() time.Time { return now },
	}
	stop := make(chan struct{})

	go RunIdleReaperLoop(deps, 300*time.Second, 30*time.Millisecond, stop, func(reaped []uint64) {
		if len(reaped) == 1 && reaped[0] == 42 {
			callbackInvoked.Add(1)
		}
	})
	time.Sleep(100 * time.Millisecond)
	close(stop)

	if got := callbackInvoked.Load(); got < 1 {
		t.Errorf("callback fires=%d, want ≥1", got)
	}
}

// CRITICAL 회귀 가드 — WriteMessage 가 lastActivityUnix 를 *건드리지 않아야*
// 한다. 서버→클라 push (BroadcastSystemMsg 등) 가 모든 session 의 last 를
// refresh 하면 disconnected session 이 영원히 idle 판정 안 받아 reaper 가
// 무력화된다. 이 시나리오를 명시 검증.
func TestWriteMessage_DoesNotRefreshLastActivity_IdleSessionStillReaped(t *testing.T) {
	// idle session 구성: lastActivityUnix 를 cutoff 보다 한참 전으로.
	now := time.Unix(1_000_000, 0)
	idleSession := makeTestSession(42, now.Unix()-10000)

	// 서버 push 가 발생했다고 시뮬레이션 — WriteMessage 호출.
	idleSession.open.Store(true) // Closed() 가 false 가 되어 WriteMessage 가 buffer 에 push
	if err := idleSession.WriteMessage(&FMessage{}); err != nil {
		t.Fatalf("WriteMessage: %v", err)
	}

	// WriteMessage 후에도 lastActivityUnix 가 그대로인지 — Touch 되면 회귀.
	if got := idleSession.LastActivityUnix(); got != now.Unix()-10000 {
		t.Fatalf("WriteMessage refreshed lastActivityUnix to %d (was %d) — "+
			"reaper would never reap disconnected sessions receiving broadcasts",
			got, now.Unix()-10000)
	}

	// reaper 가 정상 reap 하는지.
	deps := &FIdleReaperDeps{
		EachSession: func(cb func(*FPushSession)) { cb(idleSession) },
		Unregister:  func(id uint64) bool { return true },
		Now:         func() time.Time { return now },
	}
	reaped := ReapIdleSessions(deps, 300*time.Second)
	if len(reaped) != 1 || reaped[0] != 42 {
		t.Errorf("reaped=%v, want [42] (broadcast 후에도 idle 인 session 은 reap)", reaped)
	}
}

func TestSessionTouch_UpdatesLastActivity(t *testing.T) {
	// Touch 호출 후 LastActivityUnix 가 now 근처인지.
	s := NewFPushSession(1, "user", 1, cms.GuildIdInvalid)
	// NewFPushSession 에서 즉시 Touch — 초기값이 unix epoch (0) 아님.
	initial := s.LastActivityUnix()
	if initial == 0 {
		t.Error("NewFPushSession should Touch immediately, got 0")
	}

	// 명시 Touch 후 갱신 확인.
	time.Sleep(1100 * time.Millisecond)
	s.Touch()
	after := s.LastActivityUnix()
	if after <= initial {
		t.Errorf("after Touch=%d <= initial=%d, should be greater", after, initial)
	}
}
