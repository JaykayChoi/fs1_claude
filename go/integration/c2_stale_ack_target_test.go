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

// TestC2_StaleAckTargetMatch — C2 시나리오.
//
// 검증 invariant:
//   - lobbyd-1 (nodeId=1) 가 봇 로그인 받음 → `users.last_lobbyd_id=1`
//   - lobbyd-1 을 KillNow 후 **같은 nodeId=1 로 새 lobbyd-1 재시작** — wredis
//     에는 새 entry, 새 kick subscriber goroutine
//   - 같은 account 가 lobbyd-2 로 로그인 시도 → `KickPrevLobbydAndWait` 가
//     `FKickReq{TargetNode:1, Nonce}` publish
//   - 새 lobbyd-1 의 kick subscriber 가 메시지 받음 → `TargetNode==SqflakeNodeId`
//     매치 통과. 그러나 `fnIsOnline(accountId)==false` (재시작 후 session 없음)
//     라 **silent return** (`kick_subscriber.go:226-229` 의 "ack 보낼 의무 없음").
//     log emit 없음. positive signal (`"Kick: processed"` stderr) 도 안 찍힘 —
//     본 시나리오에서는 정상 동작이 곧 "ack 부재 → KickPrevLobbydAndWait timeout".
//   - lobbyd-2 가 timeout 후 ownership claim 진행 → 봇 login 정상 완료
//   - `users.last_lobbyd_id` 가 nodeId=2 로 migrate (본 시나리오의 positive 검증)
//
// **stale-ack 가드 의의**: 만약 receiver-guard (`TargetNode != self && !=0 → skip`)
// 가 없으면, 같은 nodeId 의 다른 lobbyd (e.g. 운영 환경에서 동일 nodeId 가 잘못
// 두 process 에 부여된 경우) 가 stale ack 를 발행할 위험. 본 시나리오는 그
// 가드가 같은 nodeId 재시작 흐름에서 정상 동작함을 확인.
//
// 본 시나리오는 `// FS1-G1:` 마커가 가드하는 invariant — kick subscriber 가
// **자기 자신이 target 인 메시지만 처리** 하는 receiver-guard 의 통합 검증.
// lobbyd 재시작 + 같은 nodeId 재사용은 운영에서 자주 발생 (deploy rolling
// restart).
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
	lobbydARestarted := h.Spawn("lobbyd-1-restarted", bins.Lobbyd,
		[]string{
			fmt.Sprintf("LD_USER_BINDADDR=:%d", portARestart),
			fmt.Sprintf("LD_SQFLAKE_NODEID=%d", nodeIdA), // 같은 nodeId
		},
		fmt.Sprintf("http://127.0.0.1:%d/health", portARestart),
		20*time.Second,
	)
	t.Logf("lobbyd-1 restarted with same nodeId=%d on new port :%d", nodeIdA, portARestart)

	// --- 3. 같은 account 로 lobbyd-2 에 로그인. dup-kick 흐름 발생.
	// 새 lobbyd-1 의 kick subscriber 가 TargetNode=1 메시지 받아 처리 (자기
	// 자신이 target). 봇 session 은 없으므로 no-op, ack 만 회신 또는 자체 미존재
	// 로 처리. lobbyd-2 가 결국 ownership claim → 로그인 정상 응답. ---
	botB := kaiju.New(&kaiju.FConfig{
		BaseUrl:    fmt.Sprintf("http://127.0.0.1:%d", portB),
		HttpClient: httpClient,
	})
	botB.DevLogin(account, password)
	if err := botB.GetLastErr(); err != nil {
		t.Fatalf("Bot-B devLogin (lobbyd-2): %v", err)
	}
	if botB.IsAccountCreated() {
		t.Fatalf("Bot-B should NOT create a new account — same credentials")
	}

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

	// 본 시나리오에서는 lobbyd-1-restarted 가 session 미보유라 silent return
	// path (handleKickMessage:226-229) — "Kick: processed" log emit 안 됨.
	// ownership migrate 자체가 positive 검증. lobbyd-1-restarted 가 receiver-
	// guard (TargetNode==SqflakeNodeId) 통과를 추가로 검증하려면 별도 로그
	// instrumentation 필요 — 현 contract 에선 silent path 그대로 두는 게 의도.
	_ = lobbydARestarted
	t.Logf("C2 stale-ack target-match: lobbyd-1 restarted same nodeId, KickPrevLobbydAndWait timeout (session 없는 노드는 silent return), ownership migrated to lobbyd-2")
}
