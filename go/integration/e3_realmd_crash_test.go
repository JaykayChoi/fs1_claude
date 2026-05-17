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
	"fs1/common/wredis"
	"fs1/integration/harness"
	"fs1/lobbyd/gconf"
)

// TestE3_RealmdCrashBacklogRecovery — E3 시나리오 (축약).
//
// 검증 invariant:
//   - lobbyd 1대 + realmd 1대 boot, 봇 로그인 → users.last_lobbyd_id=1 set
//   - realmd KillNow → cleanup loop 중단
//   - lobbyd-1 KillNow → wredis 의 lobbyd-1 entry 가 stale (RegistryTTL 후 cutoff),
//     but `users.last_lobbyd_id=1` 행은 자동으로 0 으로 안 떨어짐 (realmd 가 죽어서
//     cleanup 미실행)
//   - 위 stale row 가 누적된 상태에서 realmd 재시작 + `cleanupPeriodSec` 만큼
//     대기 → cleanup cycle 가 실 wdb.ClearLastLobbydIdForNode 호출 → row 가
//     last_lobbyd_id=0 으로 정리됨
//
// 본 시나리오는 realmd 가 "downtime 동안 누적된 stale ownership row 를 restart
// 후 cleanup 으로 회수" 하는 contract 의 가드. 본 test 는 단일 lobbyd / 단일
// user 만으로 backlog → recovery 흐름의 가장 작은 가드.
func TestE3_RealmdCrashBacklogRecovery(t *testing.T) {
	h := harness.New(t)
	defer h.Teardown()

	bins := h.Binaries()

	realmdPort := harness.NextPort()
	// realmd cleanup 주기 5초로 짧게 — backlog recovery 가 1 cycle 안에
	// 일어나도록 test 시간 단축.
	realmd := h.Spawn("realmd", bins.Realmd,
		[]string{
			fmt.Sprintf("RM_ADMIN_BINDADDR=:%d", realmdPort),
			"RM_CLEANUP_PERIODSEC=5",
		},
		fmt.Sprintf("http://127.0.0.1:%d/readyz", realmdPort),
		15*time.Second,
	)

	const nodeIdA = 1
	portA := harness.NextPort()
	lobbydA := h.Spawn("lobbyd-1", bins.Lobbyd,
		[]string{
			fmt.Sprintf("LD_USER_BINDADDR=:%d", portA),
			fmt.Sprintf("LD_SQFLAKE_NODEID=%d", nodeIdA),
		},
		fmt.Sprintf("http://127.0.0.1:%d/health", portA),
		20*time.Second,
	)

	gconf.RequiredVersions[cms.ClientPlatformBot] = [3]int{1, 0, 0}
	kaiju.Init("X-Secret-Session")

	account := harness.IntegrationAccountPrefix + random.Alphabet(6)
	password := "Pa1234$!"

	bot := kaiju.New(&kaiju.FConfig{
		BaseUrl:    fmt.Sprintf("http://127.0.0.1:%d", portA),
		HttpClient: &http.Client{Timeout: 8 * time.Second},
	})
	bot.DevLogin(account, password)
	if err := bot.GetLastErr(); err != nil {
		t.Fatalf("bot devLogin: %v", err)
	}
	if got := queryLastLobbydId(t, account); got != nodeIdA {
		t.Fatalf("after login: last_lobbyd_id=%d, want %d", got, nodeIdA)
	}

	// realmd 먼저 죽이고, 그 다음 lobbyd 죽임. realmd 가 lobbyd cutoff 이후
	// cleanup 시도 못 함.
	realmd.KillNow()
	t.Logf("realmd KillNow — cleanup loop halted")
	time.Sleep(500 * time.Millisecond)
	lobbydA.KillNow()
	t.Logf("lobbyd-1 KillNow — wredis entry will become stale, but no cleanup running")

	// wredis 의 lobbyd-1 entry 가 RegistryTTL 후 cutoff 되도록 polling. test
	// 가 cleanup 진행 가능 시점부터 진행 — hard sleep 보다 실 invariant 강화
	// (cutoff 가 일어났음 + lobbyd-1 도 lobbyd-3 도 죽었음).
	if err := wredis.Init(&wredis.FConfig{Addr: "localhost:6379"}); err != nil {
		t.Fatalf("wredis.Init: %v", err)
	}
	defer wredis.Close()
	assertEventually(t, 40*time.Second, "lobbyd-1 cutoff from ListLive (realmd down)", func() error {
		nodes, err := wredis.ListLive("lobbyd")
		if err != nil {
			return err
		}
		for _, n := range nodes {
			if n.NodeId == nodeIdA {
				return fmt.Errorf("lobbyd-%d still in ListLive (cutoff not reached)", nodeIdA)
			}
		}
		return nil
	})
	// realmd 가 죽어있으므로 cutoff 됐어도 stale row 그대로 — backlog 확인.
	if got := queryLastLobbydId(t, account); got != nodeIdA {
		t.Fatalf("backlog gate: last_lobbyd_id=%d, want %d (realmd was down, nothing should clear)",
			got, nodeIdA)
	}
	t.Logf("backlog confirmed: lobbyd-1 cutoff, last_lobbyd_id=%d uncleaned (realmd was down)", nodeIdA)

	// realmd 재시작. 첫 cleanup cycle 안에 backlog 회수.
	h.Spawn("realmd-restarted", bins.Realmd,
		[]string{
			fmt.Sprintf("RM_ADMIN_BINDADDR=:%d", realmdPort),
			"RM_CLEANUP_PERIODSEC=5",
		},
		fmt.Sprintf("http://127.0.0.1:%d/readyz", realmdPort),
		15*time.Second,
	)
	t.Logf("realmd restarted — waiting for first cleanup cycle to recover backlog")

	// cleanupPeriodSec=5 + 안전 마진. 첫 cycle 안에 정리되어야.
	assertEventually(t, 20*time.Second, "realmd cleanup recovers backlog", func() error {
		got := queryLastLobbydId(t, account)
		if got != 0 {
			return fmt.Errorf("last_lobbyd_id=%d, want 0 (cleanup not yet run)", got)
		}
		return nil
	})
	t.Logf("E3 realmd backlog recovery: last_lobbyd_id cleared after restart + 1 cleanup cycle")
}
