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
	// kick_subscriber 가 zapper.Warn/Info 사용 — noop 으로 초기화.
	zapper.InitForTest()
	os.Exit(m.Run())
}

// kick_subscriber.go 단위 테스트. per-node 채널 (lobbyd:kick:{nodeId}) + payload
// type(req/ack) + in-memory pendingKicks 맵 (UWO 방식) 을 검증. miniredis 로 실제
// Pub/Sub 라운드트립, IsOnline/Kickout 은 fn 시임으로 우회.

func setupWredisForTest(t *testing.T) *miniredis.Miniredis {
	t.Helper()
	mr := miniredis.RunT(t)
	if err := wredis.Init(&wredis.FConfig{Addr: mr.Addr()}); err != nil {
		t.Fatalf("wredis.Init: %v", err)
	}
	t.Cleanup(func() { wredis.Close() })
	return mr
}

// swapKickFns 가 handleKickReq 가 호출하는 fn 시임을 fake 로 교체. nil 인 항목은 유지.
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

func TestHandleKickMessage_UnknownType_NoOp(t *testing.T) {
	var anyCall atomic.Bool
	swapKickFns(t,
		func(cms.FAccountId) bool { anyCall.Store(true); return true },
		func(cms.FAccountId, ELogoutReason) error { anyCall.Store(true); return nil },
		func(string, string) error { anyCall.Store(true); return nil },
	)
	handleKickMessage(`{"type":"bogus","accountId":1}`)
	if anyCall.Load() {
		t.Error("unknown type should produce no calls")
	}
}

func TestHandleKickReq_SkipsSelfFromNode(t *testing.T) {
	// 자기 kick 이 자기 채널에 오면 방금 로그인한 자기 세션을 끊는 footgun — self-guard 가 막아야 함.
	origNodeId := gconf.SqflakeNodeId
	gconf.SqflakeNodeId = 5
	t.Cleanup(func() { gconf.SqflakeNodeId = origNodeId })

	var isOnlineCalled atomic.Bool
	swapKickFns(t,
		func(cms.FAccountId) bool { isOnlineCalled.Store(true); return true },
		nil, nil,
	)
	handleKickMessage(`{"type":"req","accountId":100,"fromNode":5,"reason":"duplicate"}`)
	if isOnlineCalled.Load() {
		t.Error("FromNode=self should short-circuit before IsOnline")
	}
}

func TestHandleKickReq_NoSession_AcksClearWithoutKickout(t *testing.T) {
	// ack-on-no-session (UWO userManager.ts:152 정렬): 세션이 없으면 Kickout 은
	// 건너뛰되 "끊을 게 없다 = 진행해도 된다" ack 를 요청자 채널로 보내, 요청자가
	// 3s timeout 까지 기다리지 않게 한다. (이전 설계는 여기서 silent return 이었음.)
	origNodeId := gconf.SqflakeNodeId
	gconf.SqflakeNodeId = 1 // 처리자 — 요청자(99) 와 달라야 self-guard 통과
	t.Cleanup(func() { gconf.SqflakeNodeId = origNodeId })

	var kickoutCalled atomic.Bool
	var ackChannel atomic.Value
	var ackPayload atomic.Value
	swapKickFns(t,
		func(cms.FAccountId) bool { return false }, // not online
		func(cms.FAccountId, ELogoutReason) error { kickoutCalled.Store(true); return nil },
		func(ch, payload string) error {
			ackChannel.Store(ch)
			ackPayload.Store(payload)
			return nil
		},
	)
	handleKickMessage(`{"type":"req","accountId":100,"fromNode":99,"reason":"duplicate"}`)

	if kickoutCalled.Load() {
		t.Error("not-online accountId should skip Kickout")
	}
	// ack-on-no-session: ack 가 요청자(99) 채널로 가야 한다.
	if got, _ := ackChannel.Load().(string); got != "lobbyd:kick:99" {
		t.Errorf("ack channel=%q, want lobbyd:kick:99 (ack-clear to requester)", got)
	}
	payload, _ := ackPayload.Load().(string)
	if payload == "" {
		t.Fatal("not-online accountId should still ack (ack-on-no-session)")
	}
	var ack FKickMsg
	if err := json.Unmarshal([]byte(payload), &ack); err != nil {
		t.Fatalf("ack unmarshal: %v", err)
	}
	if ack.Type != kickTypeAck || ack.AccountId != 100 {
		t.Errorf("ack=%+v, want type=ack accountId=100", ack)
	}
}

func TestHandleKickReq_HappyPath_KickoutAndAckToRequesterChannel(t *testing.T) {
	origNodeId := gconf.SqflakeNodeId
	gconf.SqflakeNodeId = 1 // 처리자(A)
	t.Cleanup(func() { gconf.SqflakeNodeId = origNodeId })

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
	// fromNode=99 (요청자 B) → ack 는 B 의 채널 lobbyd:kick:99 로 가야 함.
	handleKickMessage(`{"type":"req","accountId":777,"fromNode":99,"reason":"duplicate"}`)

	if got := kickoutAcc.Load(); got != 777 {
		t.Errorf("Kickout accountId=%d, want 777", got)
	}
	if got := ELogoutReason(kickoutReason.Load()); got != LogoutReasonDuplicate {
		t.Errorf("Kickout reason=%v, want LogoutReasonDuplicate", got)
	}
	if got, _ := ackChannel.Load().(string); got != "lobbyd:kick:99" {
		t.Errorf("ack channel=%q, want lobbyd:kick:99 (requester's node channel)", got)
	}
	var ack FKickMsg
	if err := json.Unmarshal([]byte(ackPayload.Load().(string)), &ack); err != nil {
		t.Fatalf("ack unmarshal: %v", err)
	}
	if ack.Type != kickTypeAck || ack.AccountId != 777 {
		t.Errorf("ack=%+v, want type=ack accountId=777", ack)
	}
}

func TestHandleKickReq_KickoutError_NoAck(t *testing.T) {
	var ackCalled atomic.Bool
	swapKickFns(t,
		func(cms.FAccountId) bool { return true },
		func(cms.FAccountId, ELogoutReason) error { return errors.New("kickout fail") },
		func(string, string) error { ackCalled.Store(true); return nil },
	)
	handleKickMessage(`{"type":"req","accountId":1,"fromNode":99,"reason":"duplicate"}`)
	if ackCalled.Load() {
		t.Error("Kickout error should suppress ack publish")
	}
}

func TestHandleKickMessage_AckSignalsPendingWaiter(t *testing.T) {
	ch := registerPendingKick(777)
	t.Cleanup(func() { unregisterPendingKick(777) })

	handleKickMessage(`{"type":"ack","accountId":777,"fromNode":5}`)

	select {
	case <-ch:
		// good — waiter signaled.
	case <-time.After(time.Second):
		t.Fatal("ack did not signal the pending waiter")
	}
}

func TestHandleKickMessage_AckNoWaiter_NoPanic(t *testing.T) {
	// 대기자 없는 accountId 의 ack — no-op (panic / block 없어야).
	handleKickMessage(`{"type":"ack","accountId":999999,"fromNode":5}`)
}

// 핵심 (per-node 전환의 목적): prev 노드 채널에 구독자가 없으면 PublishCount==0 →
// 즉시 false, ack 대기 안 함.
func TestKickPrevLobbydAndWait_NoSubscriberShortCircuits(t *testing.T) {
	setupWredisForTest(t)

	origTimeout := kickWaitTimeout
	kickWaitTimeout = 5 * time.Second // 단락 실패 시 이만큼 느려져 bound 초과로 실패.
	t.Cleanup(func() { kickWaitTimeout = origTimeout })

	t0 := time.Now()
	acked := KickPrevLobbydAndWait(cms.FAccountId(555), 99) // 노드 99 구독자 없음
	dur := time.Since(t0)
	if acked {
		t.Error("no-subscriber kick should return false")
	}
	if dur > 100*time.Millisecond {
		t.Errorf("dur=%v, want <100ms (count==0 must short-circuit)", dur)
	}
}

// e2e: B 가 req 발행 → prev(99) peer 가 받아 B 의 채널로 ack → B 의
// RunKickSubscriber 가 ack 수신 → in-memory 맵으로 대기자 깨움 → true.
func TestKickPrevLobbydAndWait_AckViaSubscriber(t *testing.T) {
	setupWredisForTest(t)

	origNodeId := gconf.SqflakeNodeId
	gconf.SqflakeNodeId = 7 // 요청자 B
	t.Cleanup(func() { gconf.SqflakeNodeId = origNodeId })

	ctx, cancel := context.WithCancel(context.Background())
	defer cancel()
	go RunKickSubscriber(ctx) // B 가 lobbyd:kick:7 구독 (ack 수신)

	go func() {
		// prev 노드(99) peer — req 받아 B 의 채널로 ack.
		c := wredis.Client().(*redis.Client)
		ps := c.Subscribe(t.Context(), wredis.ChannelLobbydKickNode(99))
		defer ps.Close()
		_, _ = ps.Receive(t.Context())
		msg, err := ps.ReceiveMessage(t.Context())
		if err != nil {
			return
		}
		var req FKickMsg
		_ = json.Unmarshal([]byte(msg.Payload), &req)
		ack, _ := json.Marshal(FKickMsg{Type: kickTypeAck, AccountId: req.AccountId, FromNode: 99})
		_ = wredis.Publish(wredis.ChannelLobbydKickNode(req.FromNode), string(ack))
	}()

	time.Sleep(100 * time.Millisecond) // 두 구독 ready

	origTimeout := kickWaitTimeout
	kickWaitTimeout = 2 * time.Second
	t.Cleanup(func() { kickWaitTimeout = origTimeout })

	acked := KickPrevLobbydAndWait(cms.FAccountId(321), 99)
	if !acked {
		t.Error("expected ack via RunKickSubscriber + in-memory pendingKicks map")
	}
}

func TestKickPrevLobbydAndWait_AckTimeout(t *testing.T) {
	// prev 노드가 구독 중 (count>0) 이지만 ack 안 함 → full timeout 후 false.
	setupWredisForTest(t)

	go func() {
		c := wredis.Client().(*redis.Client)
		ps := c.Subscribe(t.Context(), wredis.ChannelLobbydKickNode(99))
		defer ps.Close()
		_, _ = ps.Receive(t.Context())
		_, _ = ps.ReceiveMessage(t.Context()) // 받기만 하고 ack 안 보냄
	}()
	time.Sleep(100 * time.Millisecond)

	origTimeout := kickWaitTimeout
	kickWaitTimeout = 150 * time.Millisecond
	t.Cleanup(func() { kickWaitTimeout = origTimeout })

	t0 := time.Now()
	acked := KickPrevLobbydAndWait(cms.FAccountId(456), 99)
	dur := time.Since(t0)
	if acked {
		t.Error("KickPrevLobbydAndWait should return false on ack timeout")
	}
	if dur < kickWaitTimeout || dur > kickWaitTimeout+500*time.Millisecond {
		t.Errorf("timeout duration=%v, want ~%v", dur, kickWaitTimeout)
	}
}

func TestKickPrevLobbydAndWait_PublishError(t *testing.T) {
	setupWredisForTest(t)

	origPub := fnPublishCount
	fnPublishCount = func(string, string) (int64, error) { return 0, errors.New("publish failed") }
	t.Cleanup(func() { fnPublishCount = origPub })

	acked := KickPrevLobbydAndWait(cms.FAccountId(789), 99)
	if acked {
		t.Error("publish error should return false (no waiting)")
	}
}

// TestEndToEnd_KickSubscriber_ReqKickoutAndAck — RunKickSubscriber 가 자기 채널의
// req 를 받아 Kickout + 요청자 채널로 ack 발행하는 실제 흐름.
func TestEndToEnd_KickSubscriber_ReqKickoutAndAck(t *testing.T) {
	setupWredisForTest(t)

	origNodeId := gconf.SqflakeNodeId
	gconf.SqflakeNodeId = 1 // 수신자 A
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
		wredis.Publish, // 실제 publish — ack 가 wredis 채널로 나간다.
	)

	// 요청자(node 2) 채널을 구독해 ack 를 검증.
	ackSub, err := wredis.Subscribe(wredis.ChannelLobbydKickNode(2))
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
	time.Sleep(100 * time.Millisecond)

	// Persona B (node 2) 가 A(node 1) 의 채널로 req publish.
	req := `{"type":"req","accountId":4242,"fromNode":2,"reason":"duplicate"}`
	if err := wredis.Publish(wredis.ChannelLobbydKickNode(1), req); err != nil {
		t.Fatalf("Publish: %v", err)
	}

	select {
	case acc := <-kickedCh:
		if acc != targetAccount {
			t.Errorf("Kickout accountId=%d, want %d", acc, targetAccount)
		}
	case <-time.After(2 * time.Second):
		t.Fatal("Kickout was not called within 2s")
	}

	select {
	case ackMsg := <-ackSub.Channel():
		var ack FKickMsg
		if err := json.Unmarshal([]byte(ackMsg.Payload), &ack); err != nil {
			t.Fatalf("ack unmarshal: %v", err)
		}
		if ack.Type != kickTypeAck || ack.AccountId != int64(targetAccount) {
			t.Errorf("ack=%+v, want type=ack accountId=%d", ack, int64(targetAccount))
		}
	case <-time.After(2 * time.Second):
		t.Fatal("ack was not published within 2s")
	}

	cancel()
	select {
	case <-subDone:
	case <-time.After(500 * time.Millisecond):
		t.Error("RunKickSubscriber did not exit within 500ms after ctx cancel")
	}
}
