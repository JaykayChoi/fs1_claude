package session

import (
	"testing"
)

// Phase F4 옵션 C 정책 layer 검증 — shouldReleaseOwnership 매핑이 변경되면
// race-safety 가 깨질 수 있어 명시적 테스트.
//
// UWO 의 kickReasonThatShouldChangeIsOnline 패턴을 차용한 결과로,
// Duplicate / Race 만 false (이미 다른 lobbyd 가 take-over 했으므로 prev 가
// ownership 컬럼을 건드리지 않아야 함).

func TestShouldReleaseOwnership(t *testing.T) {
	cases := []struct {
		reason ELogoutReason
		want   bool
		why    string
	}{
		{LogoutReasonHandler, true, "일반 종료 — ownership 정리"},
		{LogoutReasonGm, true, "GM 강제 종료 — ownership 정리"},
		{LogoutReasonRelink, true, "계정 link 변경 — ownership 정리"},
		{LogoutReasonRequest, true, "사용자 요청 logout — ownership 정리"},
		{LogoutReasonDelete, true, "계정 삭제 — ownership 정리"},
		{LogoutReasonDuplicate, false, "새 owner 가 이미 take-over"},
		{LogoutReasonRace, false, "post-Login race 복구 — 새 owner 보호"},
		{LogoutReasonExpire, true, "idle expire — 정말 offline"},
		{LogoutReasonShutdown, true, "서버 shutdown — 정리. IfOwner 메커니즘이 take-over 된 row 보호"},
	}
	for _, tc := range cases {
		t.Run(tc.reason.String(), func(t *testing.T) {
			got := shouldReleaseOwnership(tc.reason)
			if got != tc.want {
				t.Errorf("shouldReleaseOwnership(%v) = %v, want %v (%s)",
					tc.reason, got, tc.want, tc.why)
			}
		})
	}
}
