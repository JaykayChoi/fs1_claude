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
	"slices"
	"sync"
	"testing"
	"time"
)

// expectedMsgEnvelope — tengu.Msg 가 raw 메시지를 chat.FClientMsg 로 한 번 더 JSON 감싸기 때문에,
// 서버가 broadcast 하는 payload 는 `{"msg":"<원문>"}` 형태가 된다.
// 모든 chat 메시지 fan-out 테스트의 expected 문자열 포맷.
const expectedMsgEnvelope = `{"msg":"%s"}`

// setupTenguGroup — N명의 user 를 등록하고 tengu 클라 N개를 만든 뒤 공통 동적 채널 한 개에 모두 가입시킨다.
//
// 흐름 per client:
//  1. yokai.RegisterUser → pushd /register (handleRegister 가 AddUserIntoSystemChannel 까지 자동 처리)
//  2. tengu.Status → /chat/status (OnConnected, store.Channels 에 system 채널 적재)
//  3. tengu.Channels(true) → /chat/channels (서버 전체 동적 채널 목록 store 에 적재)
//  4. tengu.Join(channelId) → /chat/join (서버측 채널 멤버에 추가)
//
// 채널 자체는 yokai.CreateChannel 로 미리 1회 만든다 (Guild 카테고리; noti.handleCreateChannel 참조).
// 정리는 caller 가 teardownTenguGroup 으로 수행 (UnregisterUser N회).
func setupTenguGroup(t *testing.T, baseId int, count int, chanName string) ([]*tengu.FTengu, *yokai.FYokai, cms.FChannelId) {
	t.Helper()

	yConfig := &emul.FConfig{
		SvcName:    gconf.NotiSvcConfig.Name,
		HttpClient: newTestHttpClient(),
	}
	y := yokai.New(yConfig)

	// 동적 채널 1개 생성. handleCreateChannel 이 hub.AddNewChannel(Guild, name) 호출하여
	// Guild 카테고리의 ChatCategoryRow (UseNotChat=false, TextLimit=150, LoadChatAmount=50) 가 attach 된다.
	y.CreateChannel(chanName)
	if y.GetLastErr() != nil {
		t.Fatalf(color.Red("CreateChannel %q failed: %v"), chanName, y.GetLastErr())
	}

	tengus := make([]*tengu.FTengu, count)
	var chanId cms.FChannelId
	for i := 0; i < count; i++ {
		sessionId := uint64(baseId + i)
		userId := cms.FUserId(baseId + i)
		userName := fmt.Sprintf("mc_%d_%d", baseId, i)

		y.RegisterUser(userName, sessionId, userId)
		if y.GetLastErr() != nil {
			t.Fatalf(color.Red("RegisterUser %d failed: %v"), i, y.GetLastErr())
		}
		session := y.Store().GetSession(sessionId)
		if session == nil {
			t.Fatalf(color.Red("No session for tg[%d]"), i)
		}

		tConfig := &emul.FConfig{
			SvcName:    gconf.ChatSvcConfig.Name,
			HttpClient: newTestHttpClient(),
		}
		tg := tengu.New(tConfig, session)

		tg.Status()
		if tg.GetLastErr() != nil {
			t.Fatalf(color.Red("tg[%d] Status failed: %v"), i, tg.GetLastErr())
		}
		// /chat/channels 응답으로 동적 채널 목록을 store 에 적재 → GetChannelByName 가능.
		tg.Channels(true)
		if tg.GetLastErr() != nil {
			t.Fatalf(color.Red("tg[%d] Channels failed: %v"), i, tg.GetLastErr())
		}
		ch := tg.Store().GetChannelByName(chanName)
		if ch == nil {
			t.Fatalf(color.Red("tg[%d] channel %q not found in store after /chat/channels"), i, chanName)
		}
		tg.Join(ch.ChanId)
		if tg.GetLastErr() != nil {
			t.Fatalf(color.Red("tg[%d] Join failed: %v"), i, tg.GetLastErr())
		}
		// 첫 클라의 채널 id 를 caller 에게 반환 — 채널은 모든 클라에서 동일.
		if i == 0 {
			chanId = ch.ChanId
		}
		tengus[i] = tg
	}

	return tengus, y, chanId
}

// teardownTenguGroup — baseId 부터 count 개 sessionId 모두 unregister.
// y.GetLastErr 는 의도적으로 검사하지 않음 — 일부 세션이 이미 종료된 경우도 cleanup 으로 진행.
func teardownTenguGroup(t *testing.T, y *yokai.FYokai, baseId int, count int) {
	t.Helper()
	for i := 0; i < count; i++ {
		y.UnregisterUser(uint64(baseId + i))
	}
}

// waitWg — wg.Wait 에 타임아웃을 걸어 test goroutine 이 영원히 hang 되는 것을 방지.
// fan-out broadcast 가 실패해 일부 fetch 가 long-poll 5s 이상 머무는 경우의 안전망.
func waitWg(t *testing.T, wg *sync.WaitGroup, timeout time.Duration, label string) {
	t.Helper()
	done := make(chan struct{})
	go func() {
		wg.Wait()
		close(done)
	}()
	select {
	case <-done:
	case <-time.After(timeout):
		t.Fatalf(color.Red("%s timed out after %v"), label, timeout)
	}
}

// TestMultiClientFanOutOnDynamicChannel — N명이 같은 동적 채널에 가입된 상태에서 1명이 /chat/msg 송신.
// hub.BroadcastChatMsg 가 채널 멤버 전원의 buffer 에 동기로 enqueue 하므로 송신자 자신을 포함해 N명 모두 받아야 한다.
//
// 이 시나리오가 핵심: 실제 채팅 서비스에서 채널 fan-out 정확성을 검증한다.
// Spec Round 2 의 globalChannel 사용 사례와 동일한 코드 path (단지 Global → Guild 카테고리 차이).
func TestMultiClientFanOutOnDynamicChannel(t *testing.T) {
	const (
		baseId   = 400
		clients  = 4
		chanName = "fanOutDynamic"
	)

	tengus, y, chanId := setupTenguGroup(t, baseId, clients, chanName)
	defer teardownTenguGroup(t, y, baseId, clients)

	// 모든 클라의 fetch 를 goroutine 으로 동시에 시작해 long-poll 보류 상태로 만든다.
	// 그 직후 Msg 송신 → server 가 broadcast 하면 각 fetch 가 즉시 응답 받고 종료.
	var wg sync.WaitGroup
	for i, tg := range tengus {
		wg.Add(1)
		go func(idx int, t2 *tengu.FTengu) {
			defer wg.Done()
			_ = t2.Fetch(idx)
		}(i, tg)
	}
	// fetch 들이 ServeHTTP → handleFetch → GetMessages 보류 루프에 진입할 시간 확보.
	// 너무 짧으면 race (Msg 가 먼저 처리되어 broadcast 가 fetch 미도착 세션에 누락 가능),
	// 너무 길면 테스트 전체가 느려짐. 80ms 면 충분 — FetchLoopInterval(10ms) × 다수 tick.
	time.Sleep(80 * time.Millisecond)

	// unique probe 문자열 — 이전/이후 테스트와 잘못된 매칭을 막기 위한 식별자.
	const probe = "fanout-probe-7c4e-alpha"
	tengus[0].Msg(chanId, probe)
	if tengus[0].GetLastErr() != nil {
		t.Fatalf(color.Red("Msg send failed: %v"), tengus[0].GetLastErr())
	}

	// fan-out 후 fetch 들이 즉시 종료되어야 함. 10s 안전망.
	waitWg(t, &wg, 10*time.Second, "fan-out fetch group")

	expected := fmt.Sprintf(expectedMsgEnvelope, probe)
	for i, tg := range tengus {
		recv := tg.Store().GetRecvMessages()
		// 송신자 자신 (tengus[0]) 도 받아야 한다 — BroadcastChatMsg 가 channel.each 로 멤버 전원에게 write
		// (송신자 제외 X). 클라 UI 가 "내가 보낸 메시지" 와 "서버 echo" 를 분리하는 책임.
		if !slices.Contains(recv, expected) {
			t.Errorf(color.Red("client %d did not receive fan-out msg. recv=%v"), i, recv)
		}
	}
}

// TestDynamicChannelIsolation — A 는 동적 채널 멤버, B 는 미가입. A 가 그 채널로 송신.
// BroadcastChatMsg 가 channel.users 외부에 있는 B 의 buffer 에는 아무것도 쓰지 않아야 한다.
//
// 검증 포인트: 채널 멤버십 enforcement 가 정확한지 — 한 채널의 메시지가 다른 사용자에게 의도치 않게
// 새지 않는지 (privacy & 정확성). 길드 채팅, 1:1 DM 같은 미래 시나리오의 안전성 전제.
//
// B 가 채널 메시지를 못 받을 때 fetch 는 FetchIntervalInSec(5s) 만큼 long-poll 보류 후
// FetchTimeout sentinel 로 반환된다. -short 모드에서는 skip.
func TestDynamicChannelIsolation(t *testing.T) {
	if testing.Short() {
		t.Skip("Isolation test waits ~5s for B's empty long-poll. Skip in -short.")
	}

	const (
		baseId   = 500
		chanName = "isolationChan"
	)

	// A 1명만 채널 가입 (setupTenguGroup count=1).
	tengusA, y, chanId := setupTenguGroup(t, baseId, 1, chanName)
	defer teardownTenguGroup(t, y, baseId, 1)
	a := tengusA[0]

	// B 는 별도 등록만 — 위 채널에 Join 하지 않는다.
	const sessionIdB = uint64(599)
	const userIdB = cms.FUserId(599)
	y.RegisterUser("isolationB", sessionIdB, userIdB)
	if y.GetLastErr() != nil {
		t.Fatalf(color.Red("RegisterUser B failed: %v"), y.GetLastErr())
	}
	defer y.UnregisterUser(sessionIdB)
	sessionB := y.Store().GetSession(sessionIdB)
	tConfig := &emul.FConfig{
		SvcName:    gconf.ChatSvcConfig.Name,
		HttpClient: newTestHttpClient(),
	}
	b := tengu.New(tConfig, sessionB)
	b.Status()
	if b.GetLastErr() != nil {
		t.Fatalf(color.Red("B Status failed: %v"), b.GetLastErr())
	}

	const probe = "isolation-probe-7c4e-bravo"
	a.Msg(chanId, probe)
	if a.GetLastErr() != nil {
		t.Fatalf(color.Red("A Msg failed: %v"), a.GetLastErr())
	}

	// A 는 즉시 fetch — 자기 buffer 에 broadcast 결과가 enqueue 되어 있어야 함.
	_ = a.Fetch(0)
	aRecv := a.Store().GetRecvMessages()
	expected := fmt.Sprintf(expectedMsgEnvelope, probe)
	if !slices.Contains(aRecv, expected) {
		t.Errorf(color.Red("A should receive own broadcast. recv=%v"), aRecv)
	}

	// B 는 채널 미가입 → buffer 가 비어있어 FetchIntervalInSec(5s) 보류 후 FetchTimeout sentinel.
	// tengu.Fetch 가 FetchTimeout 을 recvMsg 에 안 넣으므로 (emul/tengu/req.go:45-47) bRecv 는 expected 미포함.
	startedAt := time.Now()
	_ = b.Fetch(0)
	elapsed := time.Since(startedAt)

	bRecv := b.Store().GetRecvMessages()
	if slices.Contains(bRecv, expected) {
		t.Errorf(color.Red("B should NOT receive channel msg (not joined). recv=%v"), bRecv)
	}
	// 정상 long-poll 보류 확인 — 즉시 반환되면 의도치 않은 메시지가 buffer 에 들어가 있던 것.
	// 1초 정도 마진을 둠 — OS scheduling 으로 다소 빠를 수 있음.
	minExpected := time.Duration(gconf.ChatSvcConfig.FetchIntervalInSec-1) * time.Second
	if elapsed < minExpected {
		t.Errorf(color.Red("B fetch returned too quickly (%v) — expected long-poll ~%vs"), elapsed, gconf.ChatSvcConfig.FetchIntervalInSec)
	}
}

// TestBroadcastSystemMsgToAll — N명의 등록 세션 (채널 가입 무관) 에 hub.BroadcastSystemMsg 1회 호출하면
// 모든 세션 buffer 에 동시 enqueue 되어 각자 fetch 에서 동일 payload 를 받는다.
//
// 검증 포인트: 운영자 공지 (lobbyd → pushd /systemMsg RPC → BroadcastSystemMsg) 의 전수 fan-out.
// 동적 채널 가입 절차가 필요 없다는 점에서 simplest broadcast 경로.
func TestBroadcastSystemMsgToAll(t *testing.T) {
	const (
		baseId  = 600
		clients = 3
	)

	yConfig := &emul.FConfig{
		SvcName:    gconf.NotiSvcConfig.Name,
		HttpClient: newTestHttpClient(),
	}
	y := yokai.New(yConfig)

	tengus := make([]*tengu.FTengu, clients)
	for i := 0; i < clients; i++ {
		sessionId := uint64(baseId + i)
		userId := cms.FUserId(baseId + i)
		y.RegisterUser(fmt.Sprintf("sysBcast_%d", i), sessionId, userId)
		if y.GetLastErr() != nil {
			t.Fatalf(color.Red("RegisterUser %d failed: %v"), i, y.GetLastErr())
		}
		session := y.Store().GetSession(sessionId)
		tConfig := &emul.FConfig{
			SvcName:    gconf.ChatSvcConfig.Name,
			HttpClient: newTestHttpClient(),
		}
		tg := tengu.New(tConfig, session)
		tg.Status()
		if tg.GetLastErr() != nil {
			t.Fatalf(color.Red("tg[%d] Status failed: %v"), i, tg.GetLastErr())
		}
		tengus[i] = tg
	}
	defer teardownTenguGroup(t, y, baseId, clients)

	var wg sync.WaitGroup
	for i, tg := range tengus {
		wg.Add(1)
		go func(idx int, t2 *tengu.FTengu) {
			defer wg.Done()
			_ = t2.Fetch(idx)
		}(i, tg)
	}
	time.Sleep(80 * time.Millisecond)

	// BroadcastSystemMsg 의 payload 는 raw 문자열 그대로 FMessage.Payload 에 들어간다 (chat.FClientMsg JSON 봉투 없음).
	// 클라는 fetch 응답의 event.Msg.Payload 를 그대로 recvMsg 에 적재하므로 expected = probe 자체.
	const probe = "system-bcast-7c4e-charlie"
	hub.BroadcastSystemMsg(probe)

	waitWg(t, &wg, 10*time.Second, "system broadcast fetch group")

	for i, tg := range tengus {
		recv := tg.Store().GetRecvMessages()
		if !slices.Contains(recv, probe) {
			t.Errorf(color.Red("client %d missed system broadcast. recv=%v"), i, recv)
		}
	}
}
