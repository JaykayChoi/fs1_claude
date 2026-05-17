package hub

import (
	"time"
)

// Phase D5 — pushd 의 끊긴 / 잊혀진 long-poll 세션을 idle timeout 으로 정리.
//
// 동기: 클라가 갑자기 사라져도 FPushSession 객체와 채널 구독은 무한 유지될 수
// 있다. 메모리 누수 + 잘못된 broadcast fan-out 의 원인이라 운영 안전성에 critical.
//
// 매커니즘:
//   1. 모든 활성 메소드 (OnConnected, GetMessages, WriteMessage) 가 Touch
//      호출 → FPushSession.lastActivityUnix 갱신.
//   2. RunIdleReaperLoop 가 period 마다 ReapIdleSessions 호출.
//   3. ReapIdleSessions 가 각 session 의 last 와 cutoff (now - timeout) 비교
//      → idle 만 collect → unregister.
//
// 정책 (gconf):
//   - PushdIdleTimeoutSec (default 300) — 5분 무활동 시 idle 판정
//   - PushdIdleReaperPeriod (default 60s) — 1분 마다 점검
//
// Unit-testable design: deps 를 인자로 받아 sessions/unregister/now 를 mock.
// 실 hub state 와 분리.

// FIdleReaperDeps — DI 구조체. 운영에서는 hub 의 실 함수에 binding, 테스트는 fake.
type FIdleReaperDeps struct {
	EachSession func(cb func(*FPushSession))
	Unregister  func(sessionId uint64) bool
	Now         func() time.Time
}

// ReapIdleSessions 가 한 cycle 의 idle 정리. cutoff = Now - timeout. 각
// session 의 LastActivityUnix < cutoff 면 unregister.
//
// 두 단계 분리 (collect → unregister) 이유: EachSession 중 unregister 호출 시
// underlying map 변경으로 iteration 안전성 깨질 수 있음.
func ReapIdleSessions(d *FIdleReaperDeps, idleTimeout time.Duration) (reaped []uint64) {
	cutoff := d.Now().Unix() - int64(idleTimeout.Seconds())
	var toReap []*FPushSession
	// strict-less comparison — last == cutoff 인 session 은 keep. 가장 보수적인
	// reap 정책 (boundary 시점 session 은 한 cycle 더 유예).
	d.EachSession(func(s *FPushSession) {
		if s.LastActivityUnix() < cutoff {
			toReap = append(toReap, s)
		}
	})
	for _, s := range toReap {
		if d.Unregister(s.Id()) {
			reaped = append(reaped, s.Id())
		}
	}
	return reaped
}

// RunIdleReaperLoop 가 ticker 기반 reaper daemon. hub.Start 에서 goroutine 으로
// 띄우고 hub.Shutdown 에서 stop 채널 close.
//
// 부팅 직후 한 번 eager reap 실행 — hot-restart 시나리오에서 첫 ticker period
// (default 60s) 동안 누적된 stale session 을 즉시 정리하기 위함.
func RunIdleReaperLoop(d *FIdleReaperDeps, idleTimeout, period time.Duration,
	stop <-chan struct{}, onReap func(reaped []uint64)) {
	reap := func() {
		reaped := ReapIdleSessions(d, idleTimeout)
		if onReap != nil && len(reaped) > 0 {
			onReap(reaped)
		}
	}
	reap() // eager 첫 cycle
	t := time.NewTicker(period)
	defer t.Stop()
	for {
		select {
		case <-stop:
			return
		case <-t.C:
			reap()
		}
	}
}
