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

// TestA1_SmokeFullStackRoundTrip — A1 시나리오.
//
// 검증 invariant:
//   - 3 개 서버 바이너리 (realmd → lobbyd → pushd) 가 다른 포트로 boot 하여
//     각자 /health(z) 200 반환
//   - kaiju 봇이 lobbyd 에 직접 /devLogin 호출 → 신규 계정 생성 + session
//   - 모든 자식 프로세스가 graceful kill
//
// gatewayd 는 본 smoke 범위에서 제외 — selector 가 S3 의 versionInfo 에 강하게
// binding 되어 있어 dev local 에서 boot 하려면 selector 의 별도 dev-mode 추가가
// 필요. /endpoint/status 경유 routing 검증은 B1 P2C 시나리오에서 selector dev
// 작업과 함께 land.
//
// 실패 시: harness 가 자식 stderr 를 본 process stderr 로 multi-write — 어느
// 바이너리가 boot fail 했는지 즉시 확인 가능.
func TestA1_SmokeFullStackRoundTrip(t *testing.T) {
	h := harness.New(t)
	defer h.Teardown()

	bins := h.Binaries()

	// --- ports ---
	realmdPort := harness.NextPort()
	lobbydPort := harness.NextPort()
	pushdChatPort := harness.NextPort()
	pushdNotifyPort := harness.NextPort()
	pushdPrefPort := harness.NextPort()

	// --- realmd: deep health 가 wredis + wdb ping 둘 다 검증. 인프라 ready 의
	//     가장 빠른 증명점. ---
	h.Spawn("realmd", bins.Realmd,
		[]string{
			fmt.Sprintf("RM_ADMIN_BINDADDR=:%d", realmdPort),
		},
		fmt.Sprintf("http://127.0.0.1:%d/readyz", realmdPort),
		15*time.Second,
	)

	// --- lobbyd: nodeId=1, user service port override. sqflake.nodeId 는
	//     1 (다른 인스턴스와 충돌 회피 위해 lobbyd 가 사용). ---
	h.Spawn("lobbyd", bins.Lobbyd,
		[]string{
			fmt.Sprintf("LD_USER_BINDADDR=:%d", lobbydPort),
			"LD_SQFLAKE_NODEID=1",
		},
		fmt.Sprintf("http://127.0.0.1:%d/health", lobbydPort),
		20*time.Second,
	)

	// --- pushd: chat / noti / pref 3 개 service 가 각자 bind 한다. wredis
	//     register 도 두 가지 service type (pushd + pushd-notify) 양쪽. ---
	h.Spawn("pushd", bins.Pushd,
		[]string{
			fmt.Sprintf("PD_CHAT_BINDADDR=:%d", pushdChatPort),
			fmt.Sprintf("PD_NOTIFY_BINDADDR=:%d", pushdNotifyPort),
			fmt.Sprintf("PD_PREFERENCE_BINDADDR=:%d", pushdPrefPort),
			"PD_SQFLAKE_NODEID=2",
			// development 환경이라 serverIds 가드는 [1] fallback 적용.
		},
		fmt.Sprintf("http://127.0.0.1:%d/health", pushdChatPort),
		15*time.Second,
	)

	// --- 봇 round-trip: lobbyd 직접 (gatewayd skip). /devLogin → session ---
	lobbydURL := fmt.Sprintf("http://127.0.0.1:%d", lobbydPort)
	t.Logf("targeting lobbyd directly at %s", lobbydURL)

	// kaiju 는 AppVersion 을 gconf.RequiredVersions[Bot] 에서 읽는다. integration
	// 테스트 프로세스는 lobbyd 의 gconf.InitAfterApp 을 거치지 않아 default zero
	// (= 0.0.0) → 자식 lobbyd 가 InvalidAppVersion 으로 거절. lobbyd yml 의
	// version.etc.required = "1.0.0" 와 매치시켜 1.0.0 으로 set.
	gconf.RequiredVersions[cms.ClientPlatformBot] = [3]int{1, 0, 0}

	kaiju.Init("X-Secret-Session")
	bot := kaiju.New(&kaiju.FConfig{
		BaseUrl:    lobbydURL,
		HttpClient: &http.Client{Timeout: 5 * time.Second},
	})
	bot.DevLogin(random.Alphabet(8), "Pa1234$!")
	if err := bot.GetLastErr(); err != nil {
		t.Fatalf("/devLogin failed: %v", err)
	}
	if !bot.IsAccountCreated() {
		t.Fatalf("new account should be created on first dev login")
	}

	// VerifySession 은 추가 round-trip — 응답이 session 헤더로 인증되는지 확인.
	bot.VerifySession()
	if err := bot.GetLastErr(); err != nil {
		t.Fatalf("VerifySession after devLogin failed: %v", err)
	}

	t.Logf("A1 smoke: 3 binaries boot + 1 bot direct round-trip OK")
}
