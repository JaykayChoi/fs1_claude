package selector

import (
	"math"
	"testing"
)

// FAppVersion 의 4 함수는 클라 강제업데이트 / 리뷰빌드 판정의 핵심 로직이다.
// Phase E1 rename 후에도 동작이 그대로임을 보장하고, 향후 변경 시 의도된
// 거동을 명시적으로 잠궈둔다. 외부 의존 없는 pure 함수만 다룬다.
//
// 테스트 그룹:
//   [Decode]     valid / invalid / known limitation / overflow / leading-zero / whitespace
//   [Encode]     format / roundtrip
//   [LessThan]   major/minor/tiny 우선순위, equality, boundary
//   [Match]      exact match
//   [Construct]  NewAppVersion

// ────────────────────────────────────────────────────────────────────────
// Decode
// ────────────────────────────────────────────────────────────────────────

func TestDecodeAppVersion_Valid(t *testing.T) {
	cases := []struct {
		in   string
		want FAppVersion
	}{
		{"1.2.3", FAppVersion{1, 2, 3}},
		{"0.0.0", FAppVersion{0, 0, 0}},
		{"100.200.300", FAppVersion{100, 200, 300}},
		{"99.99.99", FAppVersion{99, 99, 99}},
	}
	for _, tc := range cases {
		got, err := DecodeAppVersion(tc.in)
		if err != nil {
			t.Errorf("DecodeAppVersion(%q) unexpected err: %v", tc.in, err)
			continue
		}
		if got != tc.want {
			t.Errorf("DecodeAppVersion(%q) = %+v, want %+v", tc.in, got, tc.want)
		}
	}
}

func TestDecodeAppVersion_Invalid(t *testing.T) {
	bad := []struct {
		in     string
		reason string
	}{
		{"", "empty"},
		{"1", "single component"},
		{"1.2", "two components"},
		{"1.2.3.4", "four components"},
		{"a.b.c", "non-numeric"},
		{"1.x.3", "non-numeric middle"},
		{"1..3", "empty component"},
		{".1.2", "leading dot"},
		{"1.2.", "trailing dot"},
		{" 1.2.3", "leading whitespace"},
		{"1.2.3 ", "trailing whitespace"},
		{"1 . 2 . 3", "embedded whitespace"},
	}
	for _, tc := range bad {
		if _, err := DecodeAppVersion(tc.in); err == nil {
			t.Errorf("DecodeAppVersion(%q) [%s]: expected error, got nil", tc.in, tc.reason)
		}
	}
}

// 음수 버전은 strconv.Atoi 가 허용하므로 DecodeAppVersion 도 현재 통과시킨다.
// 이 테스트가 *실패하면* 거동이 바뀐 것이며, 의도된 변경인지 확인하고
// 이 테스트를 업데이트 (또는 삭제) 하라.
//
// 배경: semver 의미상 음수는 잘못된 입력이라 reject 하는 게 깔끔하지만,
// Phase E1 스코프 밖이라 보류. 후속 작업에서 거동 변경 시 이 테스트가
// 가드 역할.
func TestDecodeAppVersion_NegativesAcceptedAsLockedKnownLimitation(t *testing.T) {
	cases := []struct {
		in   string
		want FAppVersion
	}{
		{"-1.0.0", FAppVersion{-1, 0, 0}},
		{"1.-2.0", FAppVersion{1, -2, 0}},
		{"1.0.-3", FAppVersion{1, 0, -3}},
	}
	for _, tc := range cases {
		got, err := DecodeAppVersion(tc.in)
		if err != nil {
			t.Errorf("DecodeAppVersion(%q): LOCKED behavior (accept) changed — got err=%v. "+
				"If intentional, update or remove this test.", tc.in, err)
			continue
		}
		if got != tc.want {
			t.Errorf("DecodeAppVersion(%q) = %+v, want %+v", tc.in, got, tc.want)
		}
	}
}

// 매우 큰 숫자 (int 오버플로) 는 strconv.NumError 반환. 거동 잠금.
func TestDecodeAppVersion_OverflowRejected(t *testing.T) {
	overflow := "99999999999999999999.0.0"
	if _, err := DecodeAppVersion(overflow); err == nil {
		t.Errorf("DecodeAppVersion(%q) expected overflow error, got nil", overflow)
	}
}

// strconv.Atoi 는 "01" 을 1 로 받아들임 — 클라가 leading-zero 보내도 정상
// 동작하는지 잠금. 깨지면 일부 클라가 강제업데이트 판정에서 fail 가능.
func TestDecodeAppVersion_LeadingZerosAccepted(t *testing.T) {
	cases := []struct {
		in   string
		want FAppVersion
	}{
		{"01.02.03", FAppVersion{1, 2, 3}},
		{"00.00.00", FAppVersion{0, 0, 0}},
		{"001.002.003", FAppVersion{1, 2, 3}},
	}
	for _, tc := range cases {
		got, err := DecodeAppVersion(tc.in)
		if err != nil {
			t.Errorf("DecodeAppVersion(%q): leading zeros LOCKED accepted, got err=%v", tc.in, err)
			continue
		}
		if got != tc.want {
			t.Errorf("DecodeAppVersion(%q) = %+v, want %+v", tc.in, got, tc.want)
		}
	}
}

// ────────────────────────────────────────────────────────────────────────
// Encode
// ────────────────────────────────────────────────────────────────────────

func TestEncode_Format(t *testing.T) {
	cases := []struct {
		v    FAppVersion
		want string
	}{
		{FAppVersion{1, 2, 3}, "1.2.3"},
		{FAppVersion{0, 0, 0}, "0.0.0"},
		{FAppVersion{100, 200, 300}, "100.200.300"},
		// 음수도 그대로 직렬화 (current locked behavior)
		{FAppVersion{-1, 0, 0}, "-1.0.0"},
	}
	for _, tc := range cases {
		if got := tc.v.Encode(); got != tc.want {
			t.Errorf("(%+v).Encode() = %q, want %q", tc.v, got, tc.want)
		}
	}
}

func TestEncodeDecodeRoundtrip(t *testing.T) {
	versions := []FAppVersion{
		{0, 0, 0},
		{1, 2, 3},
		{99, 99, 99},
		{1, 0, 0},
		{0, 1, 0},
		{0, 0, 1},
	}
	for _, v := range versions {
		s := v.Encode()
		got, err := DecodeAppVersion(s)
		if err != nil {
			t.Errorf("roundtrip %+v: encode→decode err: %v", v, err)
			continue
		}
		if got != v {
			t.Errorf("roundtrip %+v: got %+v after encode→%q→decode", v, got, s)
		}
	}
}

// ────────────────────────────────────────────────────────────────────────
// LessThan
// ────────────────────────────────────────────────────────────────────────

func TestLessThan(t *testing.T) {
	cases := []struct {
		a, b FAppVersion
		want bool
		desc string
	}{
		// Major 우선
		{FAppVersion{1, 0, 0}, FAppVersion{2, 0, 0}, true, "major lesser"},
		{FAppVersion{2, 0, 0}, FAppVersion{1, 99, 99}, false, "major dominates lesser minor/tiny"},
		// Minor (major 동일)
		{FAppVersion{1, 1, 0}, FAppVersion{1, 2, 0}, true, "minor lesser"},
		{FAppVersion{1, 2, 99}, FAppVersion{1, 1, 0}, false, "minor dominates lesser tiny"},
		// Tiny (major+minor 동일)
		{FAppVersion{1, 2, 3}, FAppVersion{1, 2, 4}, true, "tiny lesser"},
		{FAppVersion{1, 2, 5}, FAppVersion{1, 2, 4}, false, "tiny greater"},
		// Equality boundary
		{FAppVersion{1, 2, 3}, FAppVersion{1, 2, 3}, false, "equal — strict less-than is false"},
		{FAppVersion{0, 0, 0}, FAppVersion{0, 0, 0}, false, "zero equal"},
		// Zero boundary
		{FAppVersion{0, 0, 0}, FAppVersion{0, 0, 1}, true, "zero vs almost-zero"},
		// Large values
		{FAppVersion{math.MaxInt32 - 1, 0, 0}, FAppVersion{math.MaxInt32, 0, 0}, true, "near-max int"},
	}
	for _, tc := range cases {
		if got := tc.a.LessThan(tc.b); got != tc.want {
			t.Errorf("(%+v).LessThan(%+v) = %v, want %v [%s]", tc.a, tc.b, got, tc.want, tc.desc)
		}
	}
}

// LessThan 은 비-대칭(asymmetric) 이어야 함: a < b 면 b < a 는 거짓 (또는 둘 다 거짓 - 동등 시)
// 이 invariant 가 깨지면 forceUpdate/needUpdate 판정이 양방향 모두 true 가능 → 강제 무한루프.
func TestLessThan_Antisymmetry(t *testing.T) {
	cases := []struct{ a, b FAppVersion }{
		{FAppVersion{1, 2, 3}, FAppVersion{1, 2, 4}},
		{FAppVersion{1, 2, 3}, FAppVersion{2, 0, 0}},
		{FAppVersion{0, 0, 0}, FAppVersion{99, 99, 99}},
		{FAppVersion{1, 2, 3}, FAppVersion{1, 2, 3}}, // equal
	}
	for _, tc := range cases {
		ab := tc.a.LessThan(tc.b)
		ba := tc.b.LessThan(tc.a)
		if ab && ba {
			t.Errorf("antisymmetry violated: %+v < %+v AND %+v < %+v both true", tc.a, tc.b, tc.b, tc.a)
		}
	}
}

// ────────────────────────────────────────────────────────────────────────
// IsMatchingVersion
// ────────────────────────────────────────────────────────────────────────

func TestIsMatchingVersion(t *testing.T) {
	cases := []struct {
		a, b FAppVersion
		want bool
		desc string
	}{
		{FAppVersion{1, 2, 3}, FAppVersion{1, 2, 3}, true, "exact"},
		{FAppVersion{1, 2, 3}, FAppVersion{1, 2, 4}, false, "tiny diff"},
		{FAppVersion{1, 2, 3}, FAppVersion{1, 3, 3}, false, "minor diff"},
		{FAppVersion{1, 2, 3}, FAppVersion{2, 2, 3}, false, "major diff"},
		{FAppVersion{0, 0, 0}, FAppVersion{0, 0, 0}, true, "zero match"},
	}
	for _, tc := range cases {
		if got := tc.a.IsMatchingVersion(tc.b); got != tc.want {
			t.Errorf("(%+v).IsMatchingVersion(%+v) = %v, want %v [%s]", tc.a, tc.b, got, tc.want, tc.desc)
		}
	}
}

// Match 는 대칭(symmetric) 이어야 함: a == b ⇔ b == a.
func TestIsMatchingVersion_Symmetry(t *testing.T) {
	cases := []struct{ a, b FAppVersion }{
		{FAppVersion{1, 2, 3}, FAppVersion{1, 2, 3}},
		{FAppVersion{1, 2, 3}, FAppVersion{1, 2, 4}},
		{FAppVersion{1, 2, 3}, FAppVersion{2, 2, 3}},
		{FAppVersion{0, 0, 0}, FAppVersion{99, 99, 99}},
	}
	for _, tc := range cases {
		ab := tc.a.IsMatchingVersion(tc.b)
		ba := tc.b.IsMatchingVersion(tc.a)
		if ab != ba {
			t.Errorf("symmetry violated: (%+v).Match(%+v)=%v vs (%+v).Match(%+v)=%v", tc.a, tc.b, ab, tc.b, tc.a, ba)
		}
	}
}

// ────────────────────────────────────────────────────────────────────────
// Construct
// ────────────────────────────────────────────────────────────────────────

func TestNewAppVersion(t *testing.T) {
	v := NewAppVersion(1, 2, 3)
	if v == nil {
		t.Fatal("NewAppVersion returned nil")
	}
	if *v != (FAppVersion{1, 2, 3}) {
		t.Errorf("NewAppVersion(1,2,3) = %+v, want {1,2,3}", *v)
	}
}

func TestNewAppVersion_ZeroAndNegative(t *testing.T) {
	cases := []struct {
		major, minor, tiny int
		want               FAppVersion
	}{
		{0, 0, 0, FAppVersion{0, 0, 0}},
		{-1, -2, -3, FAppVersion{-1, -2, -3}}, // 음수도 그대로 (locked)
	}
	for _, tc := range cases {
		v := NewAppVersion(tc.major, tc.minor, tc.tiny)
		if v == nil || *v != tc.want {
			t.Errorf("NewAppVersion(%d,%d,%d) = %+v, want %+v", tc.major, tc.minor, tc.tiny, v, tc.want)
		}
	}
}
