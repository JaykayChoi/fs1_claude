package cms

import "testing"

// IsAccumulatingTrackingType 분류기 테스트 — 상태형(current-state) vs 적립형(accumulating)
// 구분이 트래킹 타입별로 정확한지 검증한다. whitelist-false 패턴: 알려진 current-state
// 타입(Production/HasItem/PlaceFacility)만 false, 그 외(GetItem 적립형 + 미구현/미정의
// ArrivePort/HasCargo/향후 타입)는 기본 true.
func TestIsAccumulatingTrackingType(t *testing.T) {
	cases := []struct {
		name string
		tt   ETrackingType
		want bool
	}{
		// current-state(상태형): 보상 시점에 현재 상태를 직접 검사 — 누적 아님.
		{"Production", TrackingTypeProduction, false},
		{"HasItem", TrackingTypeHasItem, false},
		{"PlaceFacility", TrackingTypePlaceFacility, false},
		// 적립형 + 미구현/미정의 타입은 기본 누적형.
		{"GetItem", TrackingTypeGetItem, true},
		{"ArrivePort (unimplemented)", TrackingTypeArrivePort, true},
		{"HasCargo (unimplemented)", TrackingTypeHasCargo, true},
		{"unknown/future default", ETrackingType(255), true},
	}
	for _, c := range cases {
		if got := IsAccumulatingTrackingType(c.tt); got != c.want {
			t.Errorf("%s: IsAccumulatingTrackingType(%v) = %v, want %v",
				c.name, c.tt, got, c.want)
		}
	}
}
