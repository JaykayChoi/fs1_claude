package session

import (
	"context"
	"encoding/json"
	"errors"
	"fs1/cms"
	"fs1/common/wredis"
	"fs1/common/zapper"
	"fs1/lobbyd/gconf"
	"os"
	"sync/atomic"
	"testing"
	"time"

	"github.com/alicebob/miniredis/v2"
	"github.com/redis/go-redis/v9"
)

func TestMain(m *testing.M) {
	// session 패키지의 kick_subscriber 가 zapper.Warn/Info 사용 — noop 으로 초기화.
	zapper.InitForTest()
	os.Exit(m.Run())
}

// kick_subscriber.go 의 handleKickMessage / KickPrevLobbydAndWait 동작 단위
// 테스트. miniredis 로 Pub/Sub 라운드 트립, 그리고 IsOnline/Kickout 의 fn 시임을
// 통한 manager 의존성 우회.

func setupWredisForTest(t *testing.T) *miniredis.Miniredis {
	t.Helper()
	mr := miniredis.RunT(t)
	if err := wredis.Init(&wredis.FConfig{Addr: mr.Addr()}); err != nil {
		t.Fatalf("wredis.Init: %v", err)
	}
	t.Cleanup(func() { wredis.Close() })
	return mr
}

// swapKickFns 가 handleKickMessage 가 호출하는 fn 시임을 fake 로 교체.
// nil 인 항목은 원본 유지.
func swapKickFns(t *testing.T,
	isOnline func(cms.FAccountId) bool,
	kickout func(cms.FAccountId, ELogoutReason) error,
	publish func(string, string) error,
) {
	t.Helper()
	origIsOnline := fnIsOnline
	origKickout := fnKickout
	origPublish := fnPublish
	if isOnline != nil {
		fnIsOnline = isOnline
	}
	if kickout != nil {
		fnKickout = kickout
	}
	if publish != nil {
		fnPublish = publish
	}
	t.Cleanup(func() {
		fnIsOnline = origIsOnline
		fnKickout = origKickout
		fnPublish = origPublish
	})
}

// swapKickNonce 가 nonce 생성을 결정적 값으로 교체. cross-talk / 매칭 테스트에서
// 발신자 nonce 를 알아야 ack 를 일치/불일치시킬 수 있음.
func swapKickNonce(t *testing.T, nonce string) {
	t.Helper()
	orig := fnGenerateNonce
	fnGenerateNonce = func() string { return nonce }
	t.Cleanup(func() { fnGenerateNonce = orig })
}

func TestHandleKickMessage_InvalidJSON_NoCalls(t *testing.T) {
	var anyCall atomic.Bool
	swapKickFns(t,
		func(cms.FAccountId) bool { anyCall.Store(true); return true },
		func(cms.FAccountId, ELogoutReason) error { anyCall.Store(true); return nil },
		func(string, string) error { anyCall.Store(true); return nil },
	)
	handleKickMessage("not a valid {payload")
	if anyCall.Load() {
		t.Error("invalid JSON should produce no calls")
	}
}

func TestHandleKickMessage_SkipsSelfFromNode(t *testing.T) {
	origNodeId := gconf.SqflakeNodeId
	gconf.SqflakeNodeId = 5
	t.Cleanup(func() { gconf.SqflakeNodeId = origNodeId })

	var isOnlineCalled atomic.Bool
	swapKickFns(t,
		func(cms.FAccountId) bool { isOnlineCalled.Store(true); return true },
		nil, nil,
	)
	handleKickMessage(`{"accountId":100,"fromNode":5,"reason":"duplicate"}`)
	if isOnlineCalled.Load() {
		t.Error("FromNode=self should short-circuit before IsOnline")
	}
}

func TestHandleKickMessage_SkipsWhenNotOnline(t *testing.T) {
	var kickoutCalled atomic.Bool
	swapKickFns(t,
		func(cms.FAccountId) bool { return false },
		func(cms.FAccountId, ELogoutReason) error { kickoutCalled.Store(true); return nil },
		nil,
	)
	handleKickMessage(`{"accountId":100,"fromNode":99,"reason":"duplicate"}`)
	if kickoutCalled.Load() {
		t.Error("not-online accountId should skip Kickout")
	}
}

func TestHandleKickMessage_HappyPath_KickoutAndAck(t *testing.T) {
	var kickoutAcc atomic.Int64
	var kickoutReason atomic.Int32
	var ackChannel atomic.Value
	var ackPayload atomic.Value
	swapKickFns(t,
		func(cms.FAccountId) bool { return true },
		func(a cms.FAccountId, r ELogoutReason) error {
			kickoutAcc.Store(int64(a))
			kickoutReason.Store(int32(r))
			return nil
		},
		func(ch, payload string) error {
			ackChannel.Store(ch)
			ackPayload.Store(payload)
			return nil
		},
	)
	handleKickMessage(`{"accountId":777,"fromNode":99,"reason":"duplicate","nonce":"abc-1"}`)
	if got := kickoutAcc.Load(); got != 777 {
		t.Errorf("Kickout accountId=%d, want 777", got)
	}
	if got := ELogoutReason(kickoutReason.Load()); got != LogoutReasonDuplicate {
		t.Errorf("Kickout reason=%v, want LogoutReasonDuplicate", got)
	}
	if got, _ := ackChannel.Load().(string); got != "kick:confirmed:777" {
		t.Errorf("ack channel=%q, want kick:confirmed:777", got)
	}
	// ack 가 request 의 nonce 를 echo 해야 함 — cross-talk 방지의 핵심.
	if got, _ := ackPayload.Load().(string); got != `{"ok":true,"nonce":"abc-1"}` {
		t.Errorf("ack payload=%q, want {\"ok\":true,\"nonce\":\"abc-1\"}", got)
	}
}

func TestHandleKickMessage_TargetNodeMismatch_Skips(t *testing.T) {
	// TargetNode 가 self 아닐 때 — IsOnline 이 true 더라도 처리하지 않고 ack 도
	// 안 보냄. stale lobbyd 가 false ack 보내는 cross-talk 방지의 핵심.
	origNodeId := gconf.SqflakeNodeId
	gconf.SqflakeNodeId = 1
	t.Cleanup(func() { gconf.SqflakeNodeId = origNodeId })

	var kickoutCalled, ackCalled atomic.Bool
	swapKickFns(t,
		func(cms.FAccountId) bool { return true },
		func(cms.FAccountId, ELogoutReason) error {
			kickoutCalled.Store(true)
			return nil
		},
		func(string, string) error {
			ackCalled.Store(true)
			return nil
		},
	)
	// fromNode=99 (다른 lobbyd 가 publish), targetNode=2 (이 lobbyd 가 self=1 이라
	// 본인 아님). IsOnline=true 라도 처리하면 안 됨.
	handleKickMessage(`{"accountId":100,"fromNode":99,"targetNode":2,"reason":"duplicate","nonce":"x"}`)
	if kickoutCalled.Load() {
		t.Error("Kickout should NOT be called when TargetNode != self")
	}
	if ackCalled.Load() {
		t.Error("ack should NOT be published when TargetNode != self")
	}
}

func TestHandleKickMessage_TargetNodeMatchesSelf_Processes(t *testing.T) {
	// TargetNode == self → 정상 처리 + ack publish.
	origNodeId := gconf.SqflakeNodeId
	gconf.SqflakeNodeId = 7
	t.Cleanup(func() { gconf.SqflakeNodeId = origNodeId })

	var kickoutCalled atomic.Bool
	swapKickFns(t,
		func(cms.FAccountId) bool { return true },
		func(cms.FAccountId, ELogoutReason) error {
			kickoutCalled.Store(true)
			return nil
		},
		func(string, string) error { return nil },
	)
	handleKickMessage(`{"accountId":100,"fromNode":99,"targetNode":7,"reason":"duplicate","nonce":"x"}`)
	if !kickoutCalled.Load() {
		t.Error("Kickout should be called when TargetNode == self")
	}
}

func TestHandleKickMessage_LegacyRequestNoTargetNode_Processes(t *testing.T) {
	// TargetNode=0 (legacy publisher) → 모든 IsOnline lobbyd 가 처리 (rolling
	// deploy 호환 — 구버전이 TargetNode 없이 publish).
	origNodeId := gconf.SqflakeNodeId
	gconf.SqflakeNodeId = 5
	t.Cleanup(func() { gconf.SqflakeNodeId = origNodeId })

	var kickoutCalled atomic.Bool
	swapKickFns(t,
		func(cms.FAccountId) bool { return true },
		func(cms.FAccountId, ELogoutReason) error {
			kickoutCalled.Store(true)
			return nil
		},
		func(string, string) error { return nil },
	)
	// targetNode omitted (zero value 0)
	handleKickMessage(`{"accountId":100,"fromNode":99,"reason":"duplicate","nonce":"x"}`)
	if !kickoutCalled.Load() {
		t.Error("Kickout should be called when TargetNode==0 (legacy compat)")
	}
}

func TestKickPrevLobbydAndWait_PublishesTargetNode(t *testing.T) {
	// KickPrevLobbydAndWait 가 publish 하는 FKickReq.TargetNode == prevNodeId 인지.
	setupWredisForTest(t)
	swapKickNonce(t, "test-target")

	var capturedPayload string
	go func() {
		c := wredis.Client().(*redis.Client)
		ps := c.Subscribe(t.Context(), wredis.ChannelLobbydKick)
		defer ps.Close()
		_, _ = ps.Receive(t.Context())
		msg, _ := ps.ReceiveMessage(t.Context())
		capturedPayload = msg.Payload
		// 매칭 ack — KickPrevLobbydAndWait 가 success 로 빠지도록.
		time.Sleep(50 * time.Millisecond)
		ack, _ := json.Marshal(FKickAck{Ok: true, Nonce: "test-target"})
		_ = wredis.Publish(wredis.ChannelKickConfirmed(int64(testTargetAccount)), string(ack))
	}()
	time.Sleep(100 * time.Millisecond)

	origTimeout := kickWaitTimeout
	kickWaitTimeout = 1 * time.Second
	t.Cleanup(func() { kickWaitTimeout = origTimeout })

	_ = KickPrevLobbydAndWait(testTargetAccount, testTargetPrevNode)

	var req FKickReq
	if err := json.Unmarshal([]byte(capturedPayload), &req); err != nil {
		t.Fatalf("payload unmarshal: %v", err)
	}
	if req.TargetNode != testTargetPrevNode {
		t.Errorf("TargetNode=%d, want %d (prev nodeId)", req.TargetNode, testTargetPrevNode)
	}
}

const (
	testTargetAccount  cms.FAccountId = 8888
	testTargetPrevNode int            = 42
)

func TestHandleKickMessage_LegacyRequestNoNonce_AckHasEmptyNonce(t *testing.T) {
	// 구버전 발신자가 Nonce 없이 보낸 요청 — ack 도 Nonce="" 로 echo.
	// 구버전 발신자는 message-arrived 만 보고 success 판단 (Channel() 만 listen)
	// 하므로 호환됨.
	var ackPayload atomic.Value
	swapKickFns(t,
		func(cms.FAccountId) bool { return true },
		func(cms.FAccountId, ELogoutReason) error { return nil },
		func(ch, payload string) error {
			ackPayload.Store(payload)
			return nil
		},
	)
	handleKickMessage(`{"accountId":1,"fromNode":99,"reason":"duplicate"}`)
	if got, _ := ackPayload.Load().(string); got != `{"ok":true,"nonce":""}` {
		t.Errorf("ack payload=%q, want {\"ok\":true,\"nonce\":\"\"}", got)
	}
}

func TestHandleKickMessage_KickoutError_NoAck(t *testing.T) {
	var ackCalled atomic.Bool
	swapKickFns(t,
		func(cms.FAccountId) bool { return true },
		func(cms.FAccountId, ELogoutReason) error { return errors.New("kickout fail") },
		func(string, string) error { ackCalled.Store(true); return nil },
	)
	handleKickMessage(`{"accountId":1,"fromNode":99,"reason":"duplicate"}`)
	if ackCalled.Load() {
		t.Error("Kickout error should suppress ack publish")
	}
}

func TestKickPrevLobbydAndWait_PeerAcks(t *testing.T) {
	setupWredisForTest(t)
	swapKickNonce(t, "test-nonce-1")

	// Background goroutine 이 ChannelLobbydKick 을 듣고 ack 를 매칭 nonce 와 함께 echo.
	go func() {
		c := wredis.Client().(*redis.Client)
		ps := c.Subscribe(t.Context(), wredis.ChannelLobbydKick)
		defer ps.Close()
		// confirmation drain
		_, _ = ps.Receive(t.Context())
		msg, err := ps.ReceiveMessage(t.Context())
		if err != nil {
			return
		}
		// 발신자의 nonce 를 read 해서 echo. 실제 운영의 handleKickMessage 동작 재현.
		var req FKickReq
		_ = json.Unmarshal([]byte(msg.Payload), &req)
		// Give the caller a microsecond to set up its own subscription before
		// we publish. small sleep makes timing robust.
		time.Sleep(50 * time.Millisecond)
		ackPayload, _ := json.Marshal(FKickAck{Ok: true, Nonce: req.Nonce})
		_ = wredis.Publish(wredis.ChannelKickConfirmed(123), string(ackPayload))
	}()

	// peer goroutine 의 subscribe 가 ready 까지 대기 (miniredis race 방지).
	time.Sleep(100 * time.Millisecond)

	origTimeout := kickWaitTimeout
	kickWaitTimeout = 2 * time.Second
	t.Cleanup(func() { kickWaitTimeout = origTimeout })

	acked := KickPrevLobbydAndWait(cms.FAccountId(123), 99)
	if !acked {
		t.Error("KickPrevLobbydAndWait should return true after peer acks with matching nonce")
	}
}

func TestKickPrevLobbydAndWait_IgnoresCrossTalkAckThenAcceptsMatching(t *testing.T) {
	// Cross-talk 회귀 가드: 두 번의 ack 가 들어오는데 첫 번째는 다른 발신자 것
	// (nonce 불일치), 두 번째는 우리 것 (일치). 발신자는 첫 ack 를 ignore 하고
	// 두 번째에 반응해야 한다. nonce 가드 없으면 첫 ack 에 잘못 success 반환.
	setupWredisForTest(t)
	swapKickNonce(t, "mine-1")

	go func() {
		c := wredis.Client().(*redis.Client)
		ps := c.Subscribe(t.Context(), wredis.ChannelLobbydKick)
		defer ps.Close()
		_, _ = ps.Receive(t.Context())
		_, _ = ps.ReceiveMessage(t.Context())
		time.Sleep(50 * time.Millisecond)
		// 다른 발신자 nonce 의 ack — KickPrevLobbydAndWait 가 이걸 ignore 해야 한다.
		otherAck, _ := json.Marshal(FKickAck{Ok: true, Nonce: "other-9"})
		_ = wredis.Publish(wredis.ChannelKickConfirmed(456), string(otherAck))
		// 잠시 후 매칭 ack.
		time.Sleep(50 * time.Millisecond)
		myAck, _ := json.Marshal(FKickAck{Ok: true, Nonce: "mine-1"})
		_ = wredis.Publish(wredis.ChannelKickConfirmed(456), string(myAck))
	}()
	time.Sleep(100 * time.Millisecond)

	origTimeout := kickWaitTimeout
	kickWaitTimeout = 2 * time.Second
	t.Cleanup(func() { kickWaitTimeout = origTimeout })

	t0 := time.Now()
	acked := KickPrevLobbydAndWait(cms.FAccountId(456), 99)
	dur := time.Since(t0)
	if !acked {
		t.Error("KickPrevLobbydAndWait should return true when matching ack eventually arrives")
	}
	// timeout 이 loop 안에서 reset 되면 안 됨 — 매칭 ack 도착 시간이 발신부터 ~150ms.
	// 따라서 dur 가 200ms 이내여야 함 (timeout 으로 종료된 게 아니라 ack 매칭으로 종료).
	if dur > 500*time.Millisecond {
		t.Errorf("dur=%v, want < 500ms (ack matching, not timeout)", dur)
	}
}

func TestKickPrevLobbydAndWait_OnlyCrossTalkAckThenTimeout(t *testing.T) {
	// Cross-talk-only: 다른 nonce 의 ack 만 도착. 발신자는 모두 ignore 하고
	// timeout 으로 false 반환. timeout 이 loop 밖에 있어 첫 비매칭 ack 가 timer
	// 를 reset 하지 않는다 — 정확히 kickWaitTimeout 만큼만 기다린 뒤 종료.
	setupWredisForTest(t)
	swapKickNonce(t, "mine-2")

	go func() {
		c := wredis.Client().(*redis.Client)
		ps := c.Subscribe(t.Context(), wredis.ChannelLobbydKick)
		defer ps.Close()
		_, _ = ps.Receive(t.Context())
		_, _ = ps.ReceiveMessage(t.Context())
		// 비매칭 ack 를 짧은 간격으로 3개.
		for range 3 {
			time.Sleep(30 * time.Millisecond)
			ackPayload, _ := json.Marshal(FKickAck{Ok: true, Nonce: "other-x"})
			_ = wredis.Publish(wredis.ChannelKickConfirmed(789), string(ackPayload))
		}
	}()
	time.Sleep(100 * time.Millisecond)

	origTimeout := kickWaitTimeout
	kickWaitTimeout = 200 * time.Millisecond
	t.Cleanup(func() { kickWaitTimeout = origTimeout })

	t0 := time.Now()
	acked := KickPrevLobbydAndWait(cms.FAccountId(789), 99)
	dur := time.Since(t0)
	if acked {
		t.Error("KickPrevLobbydAndWait should return false when only cross-talk acks arrive")
	}
	// dur 가 kickWaitTimeout 근처여야 — timeout reset bug 가 있다면 더 길어진다.
	if dur > kickWaitTimeout+200*time.Millisecond {
		t.Errorf("dur=%v, want ~%v (timeout must not reset on non-matching acks)", dur, kickWaitTimeout)
	}
}

func TestKickPrevLobbydAndWait_Timeout(t *testing.T) {
	setupWredisForTest(t)

	origTimeout := kickWaitTimeout
	kickWaitTimeout = 100 * time.Millisecond
	t.Cleanup(func() { kickWaitTimeout = origTimeout })

	// 어떤 peer 도 ack 안 함. 100ms 후 false.
	t0 := time.Now()
	acked := KickPrevLobbydAndWait(cms.FAccountId(456), 99)
	dur := time.Since(t0)
	if acked {
		t.Error("KickPrevLobbydAndWait should return false on timeout")
	}
	if dur < kickWaitTimeout || dur > kickWaitTimeout+500*time.Millisecond {
		t.Errorf("timeout duration=%v, want ~%v", dur, kickWaitTimeout)
	}
}

func TestKickPrevLobbydAndWait_PublishError(t *testing.T) {
	setupWredisForTest(t)

	// fnPublish 만 error — Subscribe 는 그대로.
	origPub := fnPublish
	fnPublish = func(string, string) error { return errors.New("publish failed") }
	t.Cleanup(func() { fnPublish = origPub })

	acked := KickPrevLobbydAndWait(cms.FAccountId(789), 99)
	if acked {
		t.Error("publish error should return false (no waiting)")
	}
}

// TestEndToEnd_KickSubscriber_ReceivesAndAcks 가 RunKickSubscriber 의 실제 동작
// 을 검증하는 통합 테스트.
//
// 시나리오:
//  1. SqflakeNodeId = 1 (이 process = lobbyd A, kick 수신자)
//  2. RunKickSubscriber 를 goroutine 으로 실행
//  3. 외부 publish 로 ChannelLobbydKick 에 fromNode=2 payload 발송 (가짜 lobbyd B)
//  4. handleKickMessage 가 fromNode != self 확인 → fnIsOnline=true → Kickout 호출
//  5. ack publish 가 ChannelKickConfirmed(accountId) 로 발송
//
// 검증: Kickout 가 정확한 accountId 와 reason 으로 호출.
// 추가: ack 도 받음 (Subscribe 가 ack 채널에 가입해서 검증).
func TestEndToEnd_KickSubscriber_ReceivesAndAcks(t *testing.T) {
	setupWredisForTest(t)

	origNodeId := gconf.SqflakeNodeId
	gconf.SqflakeNodeId = 1
	t.Cleanup(func() { gconf.SqflakeNodeId = origNodeId })

	const targetAccount cms.FAccountId = 4242
	kickedCh := make(chan cms.FAccountId, 1)
	swapKickFns(t,
		func(a cms.FAccountId) bool { return a == targetAccount },
		func(a cms.FAccountId, r ELogoutReason) error {
			if r != LogoutReasonDuplicate {
				t.Errorf("Kickout reason=%v, want LogoutReasonDuplicate", r)
			}
			kickedCh <- a
			return nil
		},
		wredis.Publish, // 실제 publish — ack 가 정말로 wredis 채널로 나간다.
	)

	ackSub, err := wredis.Subscribe(wredis.ChannelKickConfirmed(int64(targetAccount)))
	if err != nil {
		t.Fatalf("ackSub: %v", err)
	}
	defer ackSub.Close()

	ctx, cancel := context.WithCancel(context.Background())
	defer cancel()
	subDone := make(chan struct{})
	go func() {
		RunKickSubscriber(ctx)
		close(subDone)
	}()

	// Subscribe ready 까지 약간 대기 — miniredis Pub/Sub timing.
	time.Sleep(100 * time.Millisecond)

	// Persona B (외부 lobbyd) 가 kick publish.
	payload := `{"accountId":4242,"fromNode":2,"reason":"duplicate"}`
	if err := wredis.Publish(wredis.ChannelLobbydKick, payload); err != nil {
		t.Fatalf("Publish: %v", err)
	}

	// Kickout 가 호출되었는지 확인 (timeout 2s).
	select {
	case acc := <-kickedCh:
		if acc != targetAccount {
			t.Errorf("Kickout accountId=%d, want %d", acc, targetAccount)
		}
	case <-time.After(2 * time.Second):
		t.Fatal("Kickout was not called within 2s — subscriber did not receive kick")
	}

	// ack 가 ChannelKickConfirmed 로 publish 되었는지 확인. 이 테스트는 발신자
	// nonce 없이 publish 했으므로 ack 의 nonce 도 빈 문자열로 echo 된다.
	select {
	case ackMsg := <-ackSub.Channel():
		if ackMsg.Payload != `{"ok":true,"nonce":""}` {
			t.Errorf("ack payload=%q, want {\"ok\":true,\"nonce\":\"\"}", ackMsg.Payload)
		}
	case <-time.After(2 * time.Second):
		t.Fatal("ack was not published within 2s")
	}

	// graceful shutdown 확인 — cancel 후 subDone 이 닫혀야 함.
	cancel()
	select {
	case <-subDone:
		// good
	case <-time.After(500 * time.Millisecond):
		t.Error("RunKickSubscriber did not exit within 500ms after ctx cancel")
	}
}
