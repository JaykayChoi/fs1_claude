//go:build integration

package integration

import (
	"fmt"
	"net/http"
	"testing"
	"time"

	"fs1/botm/kaiju"
	"fs1/cms"
	"fs1/common/random"
	"fs1/integration/harness"
	"fs1/lobbyd/gconf"
)

// TestC1_CrossLobbydDupLoginKick — C1 시나리오.
//
// 검증 invariant:
//   - 같은 계정으로 두 lobbyd 에 (deviceId 가 다른) 봇이 순차 로그인 시:
//     1. 첫 번째 봇 (lobbyd-1) login 성공
//     2. 두 번째 봇 (lobbyd-2) login 시 dup-login 검출 → `KickPrevLobbydAndWait`
//        가 prev lobbyd 의 per-node 채널 `lobbyd:kick:{prevNodeId}` 로 req 발행
//     3. lobbyd-1 의 kick subscriber(자기 `lobbyd:kick:{nodeId}` 만 구독)가 req
//        수신 → 해당 session invalidate → 요청자 채널 `lobbyd:kick:{fromNode}` 로
//        ack 발행
//     4. lobbyd-2 가 in-memory pendingKicks(accountId→waiter) 로 ack 라우팅 후
//        login 응답 (Bot-B 활성화)
//     5. Bot-A 의 다음 인증 request (`/secure/verify`) 는 401 (session expired)
//   - MySQL `users.last_lobbyd_id` 가 second lobbyd 의 SqflakeNodeId 로 CAS
//     update — single ownership invariant
//
// 본 시나리오는 분산 정확성 (cross-node session ownership) 의 가장 높은 risk 경로.
// 단위 테스트가 in-memory ack 라우팅까지 검증하지만 실 Pub/Sub 라운드트립은 본
// 통합 테스트가 첫 가드.
//
// gatewayd 는 본 시나리오에서도 제외 — Bot 들은 lobbyd URL 을 직접 알고 접속.
// 운영 흐름에서는 gatewayd /endpoint/status 가 P2C 로 lobbyd 선택하지만 본
// 테스트는 "선택 후 dup detection" 만 검증.
func TestC1_CrossLobbydDupLoginKick(t *testing.T) {
	h := harness.New(t)
	defer h.Teardown()

	bins := h.Binaries()

	realmdPort := harness.NextPort()
	h.Spawn("realmd", bins.Realmd,
		[]string{fmt.Sprintf("RM_ADMIN_BINDADDR=:%d", realmdPort)},
		fmt.Sprintf("http://127.0.0.1:%d/readyz", realmdPort),
		15*time.Second,
	)

	// 2 lobbyd. 각 노드는 자기 per-node 킥 채널 `lobbyd:kick:{nodeId}` 만 구독 —
	// dup-login 시 요청자는 상대 노드 채널로 req 를, 상대는 요청자 채널로 ack 를
	// 보낸다 (채널 키엔 node-id 만, account_id 는 payload + in-memory map 으로 라우팅).
	const (
		nodeIdA = 1
		nodeIdB = 2
	)
	portA := harness.NextPort()
	portB := harness.NextPort()
	h.Spawn("lobbyd-1", bins.Lobbyd,
		[]string{
			fmt.Sprintf("LD_USER_BINDADDR=:%d", portA),
			fmt.Sprintf("LD_SQFLAKE_NODEID=%d", nodeIdA),
		},
		fmt.Sprintf("http://127.0.0.1:%d/health", portA),
		20*time.Second,
	)
	h.Spawn("lobbyd-2", bins.Lobbyd,
		[]string{
			fmt.Sprintf("LD_USER_BINDADDR=:%d", portB),
			fmt.Sprintf("LD_SQFLAKE_NODEID=%d", nodeIdB),
		},
		fmt.Sprintf("http://127.0.0.1:%d/health", portB),
		20*time.Second,
	)

	// pushd 도 띄움 — handleRegisterChat 가 pushd nodeId 를 sticky 로 잡으려면
	// 활성 pushd 가 적어도 1 대 필요. dup-login flow 자체에는 pushd 가 필수
	// 아니지만 향후 시나리오 확장 (Bot-A 의 pushd long-poll 도 종료되는지) 의
	// 베이스라인으로 함께 띄움.
	pushdChat := harness.NextPort()
	pushdNoti := harness.NextPort()
	pushdPref := harness.NextPort()
	h.Spawn("pushd-10", bins.Pushd,
		[]string{
			fmt.Sprintf("PD_CHAT_BINDADDR=:%d", pushdChat),
			fmt.Sprintf("PD_NOTIFY_BINDADDR=:%d", pushdNoti),
			fmt.Sprintf("PD_PREFERENCE_BINDADDR=:%d", pushdPref),
			"PD_SQFLAKE_NODEID=10",
		},
		fmt.Sprintf("http://127.0.0.1:%d/health", pushdChat),
		15*time.Second,
	)

	// kaiju AppVersion. A1 와 동일 — gconf 미초기화 회피.
	gconf.RequiredVersions[cms.ClientPlatformBot] = [3]int{1, 0, 0}
	kaiju.Init("X-Secret-Session")

	// 같은 account/password — kaiju 는 매 instance 마다 새 deviceId 생성 → 서버
	// 측에서는 "이미 로그인된 계정이 다른 device 로 재로그인" = dup-login.
	// `it-` prefix 는 harness 의 cleanup 가 추적하는 마커 — 다음 실행에서
	// stale 잔재 자동 정리.
	account := harness.IntegrationAccountPrefix + random.Alphabet(6)
	password := "Pa1234$!"

	httpClient := &http.Client{Timeout: 8 * time.Second}
	botA := kaiju.New(&kaiju.FConfig{
		BaseUrl:    fmt.Sprintf("http://127.0.0.1:%d", portA),
		HttpClient: httpClient,
	})
	botA.DevLogin(account, password)
	if err := botA.GetLastErr(); err != nil {
		t.Fatalf("Bot-A devLogin (lobbyd-1): %v", err)
	}
	if !botA.IsAccountCreated() {
		t.Fatalf("Bot-A should have created the account on first dev login")
	}
	t.Logf("Bot-A logged into lobbyd-1 (nodeId=%d), account=%s", nodeIdA, account)

	// MySQL last_lobbyd_id 가 nodeIdA 인지 확인 (CAS claim).
	if got := queryLastLobbydId(t, account); got != nodeIdA {
		t.Fatalf("after Bot-A login: last_lobbyd_id=%d, want %d", got, nodeIdA)
	}

	// Bot-B 는 같은 account 로 lobbyd-2 에 접속. dup-login 검출 → lobbyd-1 의
	// session kick + last_lobbyd_id CAS update.
	botB := kaiju.New(&kaiju.FConfig{
		BaseUrl:    fmt.Sprintf("http://127.0.0.1:%d", portB),
		HttpClient: httpClient,
	})
	botB.DevLogin(account, password)
	if err := botB.GetLastErr(); err != nil {
		t.Fatalf("Bot-B devLogin (lobbyd-2): %v", err)
	}
	if botB.IsAccountCreated() {
		t.Fatalf("Bot-B should NOT create a new account — same credentials as Bot-A")
	}
	t.Logf("Bot-B logged into lobbyd-2 (nodeId=%d) — dup-login kick should have fired", nodeIdB)

	// CAS 결과: ownership 이 lobbyd-2 로 이동.
	assertEventually(t, 5*time.Second, "last_lobbyd_id flips to lobbyd-2", func() error {
		got := queryLastLobbydId(t, account)
		if got != nodeIdB {
			return fmt.Errorf("last_lobbyd_id=%d, want %d", got, nodeIdB)
		}
		return nil
	})

	// Bot-A 가 invalidate 됐는지 확인 — 임의 인증 endpoint (VerifySession) 가
	// 401 또는 session expired 류 응답이어야 함. kaiju 의 VerifySession 은
	// 성공 시 nil err. err != nil 이면 invalidate 됐다고 봄.
	assertEventually(t, 5*time.Second, "Bot-A session invalidated", func() error {
		botA.VerifySession()
		err := botA.GetLastErr()
		if err == nil {
			return fmt.Errorf("Bot-A VerifySession still succeeds — session not invalidated")
		}
		return nil
	})
	t.Logf("Bot-A session invalidated as expected: %v", botA.GetLastErr())

	// Bot-B 는 활성.
	botB.VerifySession()
	if err := botB.GetLastErr(); err != nil {
		t.Fatalf("Bot-B VerifySession failed: %v", err)
	}
	t.Logf("C1 dup-kick: ownership migrated lobbyd-1 → lobbyd-2, Bot-A invalidated, Bot-B active")
}
