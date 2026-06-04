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

// TestC2_StaleAckTargetMatch — C2 시나리오 (ack-on-no-session, UWO 정렬).
//
// 검증 invariant:
//   - lobbyd-1 (nodeId=1) 가 봇 로그인 받음 → users.last_lobbyd_id=1
//   - lobbyd-1 을 KillNow 후 **같은 nodeId=1 로 새 lobbyd-1 재시작** — wredis 에 새
//     entry, 자기 채널 lobbyd:kick:1 재구독, 그러나 session 은 없음
//   - 같은 account 가 lobbyd-2 로 로그인 → KickPrevLobbydAndWait 가 prev=1 채널로
//     publish. 재시작 lobbyd-1 (같은 nodeId, 채널 재구독) 만 그 메시지를 받음
//     (point-to-point). fnIsOnline(accountId)==false (재시작 후 session 없음) 라
//     **즉시 ack("clear")** 를 요청자(lobbyd-2)에게 회신 — UWO userManager.ts:152 의
//     offline 즉시 ack 와 동일.
//   - 따라서 lobbyd-2 의 로그인은 kick 3s timeout 을 타지 않고 빠르게 완료된다
//     (이전 설계는 silent return → ~3s timeout 이었음).
//   - users.last_lobbyd_id 가 nodeId=2 로 migrate
//
// 본 테스트는 "재시작 노드가 즉시 ack → 발신자 로그인이 timeout 없이 빠름" 을
// botB 로그인 wall-clock 으로 검증한다 (kick wait 만이 두 경로의 ~3s 차이를 만들고,
// 나머지 로그인 비용은 동일). handleKickReq 의 ack-on-no-session 자체는 단위 테스트
// (kick_subscriber_test.go: TestHandleKickReq_NoSession_AcksClearWithoutKickout) 가
// 직접 검증한다. 같은 nodeId 재시작 + 채널 재구독은 운영에서 자주 발생 (rolling restart).
func TestC2_StaleAckTargetMatch(t *testing.T) {
	h := harness.New(t)
	defer h.Teardown()

	bins := h.Binaries()

	realmdPort := harness.NextPort()
	h.Spawn("realmd", bins.Realmd,
		[]string{fmt.Sprintf("RM_ADMIN_BINDADDR=:%d", realmdPort)},
		fmt.Sprintf("http://127.0.0.1:%d/readyz", realmdPort),
		15*time.Second,
	)

	const (
		nodeIdA = 1
		nodeIdB = 2
	)
	portA := harness.NextPort()
	portB := harness.NextPort()
	lobbydA := h.Spawn("lobbyd-1-original", bins.Lobbyd,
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

	gconf.RequiredVersions[cms.ClientPlatformBot] = [3]int{1, 0, 0}
	kaiju.Init("X-Secret-Session")

	account := harness.IntegrationAccountPrefix + random.Alphabet(6)
	password := "Pa1234$!"
	httpClient := &http.Client{Timeout: 8 * time.Second}

	// --- 1. lobbyd-1 (원본) 에 로그인. ownership=1. ---
	botA := kaiju.New(&kaiju.FConfig{
		BaseUrl:    fmt.Sprintf("http://127.0.0.1:%d", portA),
		HttpClient: httpClient,
	})
	botA.DevLogin(account, password)
	if err := botA.GetLastErr(); err != nil {
		t.Fatalf("Bot-A devLogin (lobbyd-1 original): %v", err)
	}
	if got := queryLastLobbydId(t, account); got != nodeIdA {
		t.Fatalf("after Bot-A login: last_lobbyd_id=%d, want %d", got, nodeIdA)
	}

	// --- 2. lobbyd-1 KillNow → 같은 nodeId=1 로 새 lobbyd 재시작. ---
	lobbydA.KillNow()
	t.Logf("lobbyd-1 original KillNow")

	// 새 port (이전 port 가 OS TIME_WAIT 에 묶일 수 있음) 로 재시작. nodeId
	// 만 같으면 됨 — wredis key (`live:lobbyd:1`) 충돌 방지 위해 잠시 대기 후
	// 새 entry 가 같은 key 덮어쓰도록.
	//
	// wait 3s — Windows 의 NextPort `:port` listen+close 후 OS 가 TIME_WAIT
	// 잠시 holding 하는 사이 자식 process 가 같은 port 받는 race 회피. 500ms 는
	// 부족 (자식 spawn 의 ms-level 타이밍과 겹침).
	time.Sleep(3 * time.Second)
	portARestart := harness.NextPort()
	h.Spawn("lobbyd-1-restarted", bins.Lobbyd,
		[]string{
			fmt.Sprintf("LD_USER_BINDADDR=:%d", portARestart),
			fmt.Sprintf("LD_SQFLAKE_NODEID=%d", nodeIdA), // 같은 nodeId
		},
		fmt.Sprintf("http://127.0.0.1:%d/health", portARestart),
		20*time.Second,
	)
	t.Logf("lobbyd-1 restarted with same nodeId=%d on new port :%d", nodeIdA, portARestart)

	// --- 3. 같은 account 로 lobbyd-2 에 로그인. dup-kick 흐름 발생. 재시작 lobbyd-1
	// 의 kick subscriber 가 prev=1 메시지 받아 처리 (자기가 target). 봇 session 은
	// 없으므로 즉시 ack("clear") 회신 → lobbyd-2 가 timeout 없이 ownership claim. ---
	botB := kaiju.New(&kaiju.FConfig{
		BaseUrl:    fmt.Sprintf("http://127.0.0.1:%d", portB),
		HttpClient: httpClient,
	})
	loginStart := time.Now()
	botB.DevLogin(account, password)
	loginDur := time.Since(loginStart)
	if err := botB.GetLastErr(); err != nil {
		t.Fatalf("Bot-B devLogin (lobbyd-2): %v", err)
	}
	if botB.IsAccountCreated() {
		t.Fatalf("Bot-B should NOT create a new account — same credentials")
	}
	t.Logf("Bot-B login took %v (ack-on-no-session: should be well under the 3s kick timeout)", loginDur)

	assertEventually(t, 5*time.Second, "ownership migrates to lobbyd-2", func() error {
		got := queryLastLobbydId(t, account)
		if got != nodeIdB {
			return fmt.Errorf("last_lobbyd_id=%d, want %d", got, nodeIdB)
		}
		return nil
	})

	botB.VerifySession()
	if err := botB.GetLastErr(); err != nil {
		t.Fatalf("Bot-B VerifySession failed: %v", err)
	}

	// ack-on-no-session 검증 (핵심): 재시작 노드가 세션 없음에도 즉시 ack 했으므로
	// lobbyd-2 의 로그인은 kick 3s timeout 을 타지 않는다. 이전 설계(silent return)
	// 였다면 KickPrevLobbydAndWait 가 full 3s 를 소모해 botB 로그인이 ~3s+ 걸렸을 것.
	// kick wait 외 로그인 비용은 양 경로 동일하므로 2.5s 임계가 두 경로를 깨끗이 가른다
	// (실측 fast-path ~0.13s vs timeout-path ~3s+ — CI 부하 대비 여유).
	if loginDur > 2500*time.Millisecond {
		t.Fatalf("Bot-B login took %v — ack-on-no-session 이면 빠른 로그인이어야 함; "+
			">2.5s 는 kick 3s timeout 이 떴다(재시작 노드가 ack 안 함)는 신호", loginDur)
	}

	t.Logf("C2 ack-on-no-session: restarted same-nodeId lobbyd-1 had no session → acked clear immediately "+
		"(login %v, no 3s timeout); ownership migrated to lobbyd-2", loginDur)
}
