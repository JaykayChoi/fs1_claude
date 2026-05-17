package gconf

import "testing"

// Phase E1 rename 의 회귀 가드. 이 file 의 모든 test 는 외부 의존 (config 파일,
// S3, redis, mysql) 없이 *순수 const + helper 함수* 의 값만 검증한다.
//
// 가드 layer 2개:
//   1. 상수 가드 — AppName/AppShortName/UserSvcName/GmSvcName 의 *값* 회귀 잡기
//   2. 동작 가드 — applyDefaultSvcNames() 가 *실제로* 그 상수를 사용해서
//      UserSvcConfig.Name / GmSvcConfig.Name 을 설정하는지 잡기 ← literal bypass 방지

// ────────────────────────────────────────────────────────────────────────
// Layer 1 — Constants
// ────────────────────────────────────────────────────────────────────────

func TestAppNameRenamed(t *testing.T) {
	if AppName != "gatewayd" {
		t.Errorf("AppName = %q, want %q", AppName, "gatewayd")
	}
}

func TestAppShortNameRenamed(t *testing.T) {
	if AppShortName != "GW" {
		t.Errorf("AppShortName = %q, want %q", AppShortName, "GW")
	}
}

func TestUserSvcName(t *testing.T) {
	if UserSvcName != "UserSvc" {
		t.Errorf("UserSvcName = %q, want %q", UserSvcName, "UserSvc")
	}
}

func TestGmSvcName(t *testing.T) {
	if GmSvcName != "GmSvc" {
		t.Errorf("GmSvcName = %q, want %q", GmSvcName, "GmSvc")
	}
}

// ────────────────────────────────────────────────────────────────────────
// Layer 2 — Runtime assignment behavior
// ────────────────────────────────────────────────────────────────────────

// applyDefaultSvcNames 가 *상수* 를 통해 UserSvcConfig.Name/GmSvcConfig.Name 을
// 설정함을 확인한다. 누군가 helper 안에서 const 참조를 string literal 로
// 되돌리면 (e.g. `UserSvcConfig.Name = "EtcSvc"`) 이 test 가 잡는다.
//
// Layer 1 const test 만으로는 막을 수 없는 회귀:
//   - const UserSvcName 값은 "UserSvc" 그대로지만
//   - helper 안에서 직접 literal 을 쓰면 UserSvcConfig.Name 은 literal 값이 됨
// 이 test 는 helper 의 *효과* 를 검증해 그 우회를 차단한다.
func TestApplyDefaultSvcNames(t *testing.T) {
	// Setup: 의도적으로 sentinel 값으로 더럽혀 둠 — applyDefaultSvcNames 가
	// 정상적으로 덮어쓰는지 확인 가능.
	const sentinel = "__test_pollution__"
	origUserName := UserSvcConfig.Name
	origGmName := GmSvcConfig.Name
	defer func() {
		UserSvcConfig.Name = origUserName
		GmSvcConfig.Name = origGmName
	}()

	UserSvcConfig.Name = sentinel
	GmSvcConfig.Name = sentinel

	applyDefaultSvcNames()

	if UserSvcConfig.Name != UserSvcName {
		t.Errorf("after applyDefaultSvcNames(): UserSvcConfig.Name = %q, want UserSvcName=%q",
			UserSvcConfig.Name, UserSvcName)
	}
	if GmSvcConfig.Name != GmSvcName {
		t.Errorf("after applyDefaultSvcNames(): GmSvcConfig.Name = %q, want GmSvcName=%q",
			GmSvcConfig.Name, GmSvcName)
	}
	// 추가 검증: literal bypass 회귀에 더 명시적인 메시지를 위한 stale 이름 확인.
	if UserSvcConfig.Name == "EtcSvc" {
		t.Errorf("UserSvcConfig.Name regressed to stale literal %q", "EtcSvc")
	}
}

// 상수-vs-할당 일치성 직접 검증. UserSvcConfig.Name 이 UserSvcName 과
// 동일한 값을 갖는지 (i.e. applyDefaultSvcNames 가 호출된 직후 상태) 보장.
func TestSvcConfigNamesMatchConstants(t *testing.T) {
	origUserName := UserSvcConfig.Name
	origGmName := GmSvcConfig.Name
	defer func() {
		UserSvcConfig.Name = origUserName
		GmSvcConfig.Name = origGmName
	}()

	applyDefaultSvcNames()

	pairs := []struct {
		field, want, got string
	}{
		{"UserSvcConfig.Name vs UserSvcName", UserSvcName, UserSvcConfig.Name},
		{"GmSvcConfig.Name vs GmSvcName", GmSvcName, GmSvcConfig.Name},
	}
	for _, p := range pairs {
		if p.got != p.want {
			t.Errorf("%s mismatch: got %q, want %q", p.field, p.got, p.want)
		}
	}
}
