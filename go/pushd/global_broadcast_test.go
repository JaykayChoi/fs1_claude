package main

import (
	"fmt"
	"fs1/cms"
	"fs1/common/color"
	"fs1/pushd/emul"
	"fs1/pushd/emul/tengu"
	"fs1/pushd/emul/yokai"
	"fs1/pushd/gconf"
	"fs1/pushd/hub"
	"sync"
	"testing"
	"time"
)

// TestGlobalBroadcastReceive — 우리가 새로 구현한 pushd ↔ Unity 클라이언트 연결의
// "수신 경로(broadcast → long-poll fetch → 클라 EventBus 게시)"를 인프로세스 HTTP 로 검증.
//
// 시나리오:
//  1. yokai (Noti API emul = lobbyd 역할) 가 /register 호출.
//     → pushd handleRegister 가 hub.RegisterUserIfNotExists + AddUserIntoGlobalChannel 실행
//       (noti/session.go:29,52). 클라(=tengu) 는 자동으로 globalChannel 에 가입된 상태.
//  2. tengu (Chat API emul = Unity PushClient 역할) 가 /chat/status 호출 → OnConnected 트리거.
//  3. tengu.Fetch 를 goroutine 으로 시작 — pushd 가 long-poll 보류.
//  4. 서버 측 hub.BroadcastSystemMsg 호출 (실제 운영에선 lobbyd→pushd /systemMsg RPC 경로).
//     → 전 등록 세션의 buffer 에 FMessage enqueue.
//  5. pushd hub.GetMessages 의 polling 이 새 메시지를 잡아 fetch 응답으로 반환.
//  6. tengu.Fetch 의 onfetch 콜백이 event.Msg.Payload 를 tg.Store().recvMsg 에 적재.
//  7. payload 가 송신 내용과 동일한지 검증.
//
// 우리 클라 (PushClient.RunFetchLoopAsync) 도 같은 응답 포맷을 받아 NetworkEventBus 에
// publish 하므로, 본 테스트가 통과하면 클라 측 수신 흐름의 서버 계약이 그대로 들어맞음을 의미.
//
// 송신 경로 (/chat/msg) 는 본 테스트 범위 외 — pushd 핸들러 (route/chat/msg.go) 가 현재
// FS1 에서 dormant ( /* */ 처리됨 ) 이라 EndToEnd 검증 불가. CMS 의존 복원 후 별도 테스트로 추가 예정.
func TestGlobalBroadcastReceive(t *testing.T) {
	// --- 1. yokai 로 사용자 등록 (lobbyd→pushd /register 시뮬레이션) ---
	yConfig := &emul.FConfig{
		SvcName:    gconf.NotiSvcConfig.Name,
		HttpClient: newTestHttpClient(),
	}
	y := yokai.New(yConfig)

	const (
		sessionId       = uint64(300)
		userIdRaw       = cms.FUserId(300)
		expectedPayload = "hello from lobbyd broadcast"
	)
	y.RegisterUser("globalBroadcastTester", sessionId, userIdRaw)
	if y.GetLastErr() != nil {
		t.Fatalf(color.Red("RegisterUser failed: %v"), y.GetLastErr())
	}
	session := y.Store().GetSession(sessionId)
	if session == nil {
		t.Fatal(color.Red("No session exists after register"))
	}

	// --- 2. tengu 로 /chat/status → OnConnected ---
	tConfig := &emul.FConfig{
		SvcName:    gconf.ChatSvcConfig.Name,
		HttpClient: newTestHttpClient(),
	}
	tg := tengu.New(tConfig, session)

	tg.Status()
	if tg.GetLastErr() != nil {
		t.Fatalf(color.Red("Status call failed: %v"), tg.GetLastErr())
	}

	tg.Store().ClearMessages()

	// --- 3. tengu.Fetch 를 goroutine 으로 ---
	var wg sync.WaitGroup
	wg.Add(1)
	go func() {
		defer wg.Done()
		_ = tg.Fetch(0)
	}()

	// fetch 가 서버에 도달해 long-poll 보류 상태가 되도록 짧게 대기.
	// 그 전에 BroadcastSystemMsg 가 실행되어도 메시지는 buffer 에 쌓이므로 정확성에는 영향 없으나,
	// long-poll 의 즉시반환 경로를 명확히 보기 위해 의도적으로 fetch 시작 후 broadcast.
	time.Sleep(50 * time.Millisecond)

	// --- 4. 서버 측 broadcast (lobbyd→pushd notifier RPC 시뮬레이션) ---
	// BroadcastPersonalSystemMsg 사용 이유:
	//  • 타겟 userId 의 세션 buffer 에만 write — 테스트 격리성 (다른 테스트 user 에 영향 없음).
	//  • systemChannel.msgQueue 에 enqueue 하지 않음 — 테스트 간 history leak 방지.
	//    BroadcastSystemMsg 는 systemChannel.msgQueue 에 enqueue 하는데, 후속 테스트가
	//    새 user 등록 시 AddUserIntoSystemChannel 이 그 history 를 새 user buffer 에 dump → leak.
	hub.BroadcastPersonalSystemMsg(userIdRaw, expectedPayload)

	// --- 5. fetch goroutine 종료 대기 ---
	// FetchIntervalInSec(5s) 이전에 메시지 enqueue 가 보였으므로 즉시 반환됨.
	// 안전망으로 7초 타임아웃 — fetch 가 영영 안 끝나면 test 실패.
	done := make(chan struct{})
	go func() {
		wg.Wait()
		close(done)
	}()
	select {
	case <-done:
	case <-time.After(7 * time.Second):
		t.Fatal(color.Red("fetch goroutine timed out — broadcast likely didn't reach the session buffer"))
	}

	if tg.GetLastErr() != nil {
		t.Fatalf(color.Red("Fetch failed: %v"), tg.GetLastErr())
	}

	// --- 6,7. payload 검증 ---
	recv := tg.Store().GetRecvMessages()
	if len(recv) != 1 {
		t.Fatalf(color.Red("expected exactly 1 received message, got %d: %v"), len(recv), recv)
	}
	if recv[0] != expectedPayload {
		t.Fatalf(color.Red("payload mismatch: got %q, want %q"), recv[0], expectedPayload)
	}

	// SendFetchCnt / RecvFetchCnt 가 짝맞아야 함 (long-poll 한 사이클 완성).
	sentCnt := int(tg.Store().SendFetchCnt.Load())
	recvCnt := int(tg.Store().RecvFetchCnt.Load())
	if sentCnt != recvCnt {
		t.Fatalf(color.Red("fetch send/recv count mismatch: %d != %d"), sentCnt, recvCnt)
	}
	if sentCnt != 1 {
		t.Fatalf(color.Red("expected exactly 1 fetch round-trip, got %d"), sentCnt)
	}

	// 정리.
	y.UnregisterUser(sessionId)
	if y.GetLastErr() != nil {
		t.Fatalf(color.Red("UnregisterUser failed: %v"), y.GetLastErr())
	}
}

// TestFetchTimeoutSentinel — 메시지가 없을 때 long-poll 이 FetchTimeout sentinel 로
// 반환되는 경로를 검증. 우리 클라 (PushClient.RunFetchLoopAsync) 는 이 타입을
// EventBus 에 publish 하지 않고 skip 하도록 구현했으므로, 서버 측에서 이 sentinel 이
// 정확히 발행되는지 확인하면 클라 가드의 전제가 맞는지 보장된다.
//
// 시나리오:
//  1. 사용자 등록.
//  2. tengu.Fetch — 짧은 FetchIntervalInSec 안에 broadcast 가 없으면 Events 배열에
//     {Type: FetchTimeout} 1개만 들어있는 응답을 받아야 함.
//  3. tengu 의 fetch 콜백은 FetchTimeout 이벤트를 recvMsg 에 추가하지 않으므로
//     recvMsg 길이는 0 이어야 한다. SendFetchCnt 와 RecvFetchCnt 는 1 로 일치.
//
// FetchIntervalInSec 가 default.yml 에서 5초 이므로 테스트가 5초+ 걸린다.
// short test 모드에서는 skip.
func TestFetchTimeoutSentinel(t *testing.T) {
	if testing.Short() {
		t.Skip("Long-poll FetchIntervalInSec is 5s — skip in -short mode")
	}

	yConfig := &emul.FConfig{
		SvcName:    gconf.NotiSvcConfig.Name,
		HttpClient: newTestHttpClient(),
	}
	y := yokai.New(yConfig)

	sessionId := uint64(301)
	y.RegisterUser("timeoutTester", sessionId, cms.FUserId(301))
	if y.GetLastErr() != nil {
		t.Fatalf(color.Red("RegisterUser failed: %v"), y.GetLastErr())
	}
	session := y.Store().GetSession(sessionId)
	if session == nil {
		t.Fatal(color.Red("No session exists after register"))
	}

	tConfig := &emul.FConfig{
		SvcName:    gconf.ChatSvcConfig.Name,
		HttpClient: newTestHttpClient(),
	}
	tg := tengu.New(tConfig, session)

	tg.Status()
	if tg.GetLastErr() != nil {
		t.Fatalf(color.Red("Status call failed: %v"), tg.GetLastErr())
	}

	tg.Store().ClearMessages()

	// broadcast 없음 → FetchIntervalInSec 만큼 보류된 후 FetchTimeout sentinel 반환.
	startedAt := time.Now()
	_ = tg.Fetch(0)
	elapsed := time.Since(startedAt)

	// 서버 측 FetchIntervalInSec 만큼 (대략) 시간 소요 확인 — 정확한 ±100ms 까지는 OS scheduling 에 따라 흔들리므로 4 초 이상이면 통과로 간주.
	minExpected := time.Duration(gconf.ChatSvcConfig.FetchIntervalInSec-1) * time.Second
	if elapsed < minExpected {
		t.Fatalf(color.Red("fetch returned too quickly (%v < %v) — long-poll may not be holding"), elapsed, minExpected)
	}

	if tg.GetLastErr() != nil {
		t.Fatalf(color.Red("Fetch failed: %v"), tg.GetLastErr())
	}

	// FetchTimeout 이벤트는 tengu 가 recvMsg 에 안 넣으므로 0 이어야.
	recv := tg.Store().GetRecvMessages()
	if len(recv) != 0 {
		t.Fatalf(color.Red("expected 0 received messages (FetchTimeout filtered), got %d: %v"), len(recv), recv)
	}

	// fetch 자체는 정상 round-trip (1 send / 1 recv).
	sentCnt := int(tg.Store().SendFetchCnt.Load())
	recvCnt := int(tg.Store().RecvFetchCnt.Load())
	if sentCnt != 1 || recvCnt != 1 {
		t.Fatalf(color.Red("expected 1 fetch round-trip, got send=%d recv=%d"), sentCnt, recvCnt)
	}

	y.UnregisterUser(sessionId)
}

// TestSequentialBroadcasts — 두 번 연속 broadcast 한 메시지를 한 번의 fetch 가
// 함께 받아오는지 확인 (server-side buffer drain 의 정확성).
//
// 우리 PushClient.RunFetchLoopAsync 는 Events 배열을 foreach 로 순회하며 모두
// EventBus.Publish 하도록 구현했으므로, 다중 이벤트가 한 응답에 묶여 와도 손실 없이
// 전달되어야 한다.
func TestSequentialBroadcasts(t *testing.T) {
	yConfig := &emul.FConfig{
		SvcName:    gconf.NotiSvcConfig.Name,
		HttpClient: newTestHttpClient(),
	}
	y := yokai.New(yConfig)

	sessionId := uint64(302)
	y.RegisterUser("multiBroadcastTester", sessionId, cms.FUserId(302))
	if y.GetLastErr() != nil {
		t.Fatalf(color.Red("RegisterUser failed: %v"), y.GetLastErr())
	}
	session := y.Store().GetSession(sessionId)

	tConfig := &emul.FConfig{
		SvcName:    gconf.ChatSvcConfig.Name,
		HttpClient: newTestHttpClient(),
	}
	tg := tengu.New(tConfig, session)
	tg.Status()
	tg.Store().ClearMessages()

	// fetch 시작 전에 3 개 broadcast 미리 enqueue — buffer 에 쌓인 상태로 fetch.
	// BroadcastPersonalSystemMsg 로 user 302 세션 한정 — 테스트 격리.
	const totalMsgs = 3
	userIdLocal := cms.FUserId(302)
	for i := 0; i < totalMsgs; i++ {
		hub.BroadcastPersonalSystemMsg(userIdLocal, fmt.Sprintf("msg-%d", i))
	}

	// fetch — 한 번 호출에 3 개 모두 받아와야 함.
	_ = tg.Fetch(0)

	if tg.GetLastErr() != nil {
		t.Fatalf(color.Red("Fetch failed: %v"), tg.GetLastErr())
	}

	recv := tg.Store().GetRecvMessages()
	if len(recv) != totalMsgs {
		t.Fatalf(color.Red("expected %d received messages, got %d: %v"), totalMsgs, len(recv), recv)
	}
	for i := 0; i < totalMsgs; i++ {
		want := fmt.Sprintf("msg-%d", i)
		if recv[i] != want {
			t.Fatalf(color.Red("message %d mismatch: got %q, want %q"), i, recv[i], want)
		}
	}

	y.UnregisterUser(sessionId)
}
