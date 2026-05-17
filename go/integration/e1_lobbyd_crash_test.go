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

// TestE1_LobbydCrashFailover — E1 시나리오 (crash failover).
//
// 검증 invariant:
//   - 봇이 lobbyd-1 에 로그인 → ownership claim (`users.last_lobbyd_id=1`)
//   - lobbyd-1 을 **KillNow** (즉시 SIGKILL — shutdown hook 실행 못함, wredis
//     unregister 안 됨, heartbeat 갱신 끊김) — 진짜 crash 모사
//   - 봇이 **같은 account** 로 lobbyd-2 에 재로그인 시도
//   - lobbyd-2 가 `KickPrevLobbydAndWait` 로 lobbyd-1 에 kick 메시지 publish.
//     lobbyd-1 이 죽었으므로 ack 안 옴 → **kick wait 가 lobbyd 의 timeout
//     상한까지 대기 후 ownership claim 진행** (= timeout-then-claim path)
//   - 봇이 정상 login 응답 받고, MySQL `users.last_lobbyd_id` 가 lobbyd-2 의
//     nodeId 로 settle
//
// 본 시나리오는 "노드 1대 갑작스러운 종료" 후 클러스터 정확성 회복의 핵심
// 경로. wredis 의 `live:lobbyd:1` entry 는 KillNow 직후 heartbeat 갱신이 끊겼지만
// `lastHeartbeat` 가 stale 까지 RegistryTTL (30s) 가 걸려 즉시 IsLive=false 로
// 떨어지지 않음 — 따라서 lobbyd-2 는 IsLive=true 를 받고 dup-kick 을 시도하며,
// ack 없이 timeout 으로 떨어진 뒤 claim. (RegistryTTL 만료 후의 IsLive=false
// skip path 는 본 test 의 5s 윈도우 밖이라 검증 대상 아님.)
//
// realmd 가 stale row 를 일괄 정리하는 동작은 H1 별도 시나리오에서.
func TestE1_LobbydCrashFailover(t *testing.T) {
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
	lobbydA := h.Spawn("lobbyd-1", bins.Lobbyd,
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

	// `it-` prefix — harness 의 자동 cleanup 마커.
	account := harness.IntegrationAccountPrefix + random.Alphabet(6)
	password := "Pa1234$!"
	httpClient := &http.Client{Timeout: 8 * time.Second}

	// --- 1단계: lobbyd-1 에 로그인. ownership=1. ---
	botA := kaiju.New(&kaiju.FConfig{
		BaseUrl:    fmt.Sprintf("http://127.0.0.1:%d", portA),
		HttpClient: httpClient,
	})
	botA.DevLogin(account, password)
	if err := botA.GetLastErr(); err != nil {
		t.Fatalf("Bot-A devLogin (lobbyd-1): %v", err)
	}
	if !botA.IsAccountCreated() {
		t.Fatalf("Bot-A should create the account on first dev login")
	}
	if got := queryLastLobbydId(t, account); got != nodeIdA {
		t.Fatalf("after Bot-A login: last_lobbyd_id=%d, want %d", got, nodeIdA)
	}
	t.Logf("Bot-A logged into lobbyd-1, account=%s, ownership=%d", account, nodeIdA)

	// --- 2단계: lobbyd-1 즉시 SIGKILL — shutdown hook 실행 못하므로 wredis
	// 가 lobbyd-1 의 stale entry 를 그대로 보유 (heartbeat 만 끊김). 진짜 crash
	// 모사. ---
	lobbydA.KillNow()
	t.Logf("lobbyd-1 KillNow (no shutdown hook)")

	// --- 3단계: 같은 account 로 lobbyd-2 재로그인. dup-kick 이 발생하지만
	// lobbyd-1 이 죽었으므로 ack 안 옴 → kick wait timeout → lobbyd-2 가
	// CAS 로 ownership claim. 봇은 정상 login 응답 받음. ---
	botB := kaiju.New(&kaiju.FConfig{
		BaseUrl:    fmt.Sprintf("http://127.0.0.1:%d", portB),
		HttpClient: httpClient,
	})
	// Bot-B 의 login 은 dup-kick wait 가 timeout 하기까지 추가 지연 가능 — http
	// client timeout 을 충분히 크게.
	botB.DevLogin(account, password)
	if err := botB.GetLastErr(); err != nil {
		t.Fatalf("Bot-B devLogin (lobbyd-2) after lobbyd-1 crash: %v", err)
	}
	if botB.IsAccountCreated() {
		t.Fatalf("Bot-B should NOT create a new account — same credentials as Bot-A")
	}

	// ownership 이 lobbyd-2 로 migrate.
	assertEventually(t, 5*time.Second, "ownership migrates to lobbyd-2", func() error {
		got := queryLastLobbydId(t, account)
		if got != nodeIdB {
			return fmt.Errorf("last_lobbyd_id=%d, want %d", got, nodeIdB)
		}
		return nil
	})

	// Bot-B 의 session 이 활성인지 마지막 확인 — VerifySession 200.
	botB.VerifySession()
	if err := botB.GetLastErr(); err != nil {
		t.Fatalf("Bot-B VerifySession on lobbyd-2 failed: %v", err)
	}

	t.Logf("E1 crash failover: lobbyd-1 dead → lobbyd-2 claims ownership, Bot-B active")
}
