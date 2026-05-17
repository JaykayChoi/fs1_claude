package hub

import (
	"testing"
)

// gHub 가 lazy init 이라 wredis.Register 의 ccuFn 이 hub.Start() 이전에 호출돼도
// nil deref 로 죽지 않는 게 contract. 위반 시 boot 시점에 즉시 panic — 본 회귀
// 가드.
//
// 같은 contract 가 ChannelCnt 에도 적용 — 한 곳에서 묶어 검증.
func TestUserCnt_BeforeStart_ReturnsZero(t *testing.T) {
	// gHub 는 패키지 전역. 다른 테스트가 Start 를 호출했을 수 있으므로 nil 로
	// 강제. 본 테스트는 가장 먼저 도는 단일 invariant — 다른 hub 테스트와 같은
	// _test.go 파일에 두지 않은 이유.
	saved := gHub
	gHub = nil
	defer func() { gHub = saved }()

	if got := UserCnt(); got != 0 {
		t.Fatalf("UserCnt() before Start = %d, want 0 (nil-safe contract)", got)
	}
	if got := ChannelCnt(); got != 0 {
		t.Fatalf("ChannelCnt() before Start = %d, want 0 (nil-safe contract)", got)
	}
}
