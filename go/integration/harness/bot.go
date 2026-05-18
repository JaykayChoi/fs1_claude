//go:build integration

package harness

import (
	"fmt"
	"net/http"
	"time"

	"fs1/botm/kaiju"
	"fs1/cms"
	"fs1/common/random"
	"fs1/common/zapper"
)

// PrepareDevToPlay — 통합 / load test 봇의 표준 boot 함수. lobbyd_test 의
// in-process `prepareDevToPlay` 패턴을 real HTTP client + 통합 테스트 환경에
// 맞춰 wrap.
//
// 흐름:
//
//	1. kaiju.New (real http.Client, baseURL = lobbyd 의 user service)
//	2. DevLogin (random account, prefix `it-` 로 cleanup 추적)
//	3. nickname 미보유 시 RegisterNickname (auto-nickname 이 부여되면 skip)
//	4. ReqStatus — Item/Facility/Crew/Fleet 4 status sequence. 새 status 추가
//	   시 `kaiju.ReqStatus()` 한 곳만 갱신 → 본 함수 자동 통합.
//
// 사용 패턴 (test 안):
//
//	k, err := harness.PrepareDevToPlay(lobbydURL)
//	if err != nil { t.Fatalf(...) }
//	defer harness.RemoveKaijuFromDb(k)
//	// k.AccountId(), k.UserId() ... 로 검증
//
// `RemoveKaijuFromDb` 와 분리 유지 — defer 패턴이 정공법. 통합 시 defer 못 씀.
// 자세한 규약은 `.claude/rules/GO_TEST_POLICY.md`.
func PrepareDevToPlay(baseURL string) (*kaiju.FKaiju, error) {
	// kaiju 의 packet handler 들 (예: onItemStatus) 이 zapper.Warn 호출 →
	// zapper.nextLogId 가 sqflake.gIdGen 사용. 통합 테스트 process 는
	// zapper.Init 를 거치지 않아 gIdGen=nil → nil deref panic. InitForTest 가
	// no-op logger + sqflake.NewGen(0) 으로 안전 default 설정.
	zapper.InitForTest()
	kaiju.Init("X-Secret-Session")
	k := kaiju.New(&kaiju.FConfig{
		BaseUrl:    baseURL,
		HttpClient: &http.Client{Timeout: 8 * time.Second},
	})

	account := IntegrationAccountPrefix + random.Alphabet(6)
	password := random.Alphabet(6) + "$!"
	k.DevLogin(account, password)
	if err := k.GetLastErr(); err != nil {
		return nil, fmt.Errorf("DevLogin(%s): %w", account, err)
	}

	// auto-nickname 이 dev login 응답에 포함되면 skip. 미포함 시 random 닉네임.
	if len(k.Nickname()) == 0 {
		k.RegisterNickname(random.Alphabet(int(cms.NicknameMaxLength)))
		if err := k.GetLastErr(); err != nil {
			return nil, fmt.Errorf("RegisterNickname for account %s: %w", account, err)
		}
	}

	// ReqStatus — Item/Facility/Crew/Fleet sequence. 봇이 로그인 직후 자기
	// 상태를 한꺼번에 로드 (클라이언트 PostLoginGameStateLoader.cs 와 1:1).
	k.ReqStatus()
	if err := k.GetLastErr(); err != nil {
		return nil, fmt.Errorf("ReqStatus for account %s: %w", account, err)
	}
	return k, nil
}

// PrepareDevToPlayWithChat — `PrepareDevToPlay` + `ReqRegisterChat` 까지. 봇이
// pushd 와 sticky register 까지 마쳐 봇별 pushd URL (`k.PushdUrl()`) 이 채워짐.
// load test 의 multi-pushd 분산 검증에 사용.
//
// 봇이 long-poll chat fetch 까지 시작하진 않음 — RegisterChat 응답에 담긴
// PushdUrl 만 받고 끝. chat fetch 까지 검증이 필요한 시나리오는 별도 helper.
func PrepareDevToPlayWithChat(baseURL string) (*kaiju.FKaiju, error) {
	k, err := PrepareDevToPlay(baseURL)
	if err != nil {
		return nil, err
	}
	k.ReqRegisterChat()
	if err := k.GetLastErr(); err != nil {
		return k, fmt.Errorf("ReqRegisterChat for account %s: %w", k.DevAccount(), err)
	}
	return k, nil
}
