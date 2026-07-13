package cms

import "testing"

// IsAccumulatingTrackingType 분류기 테스트 — 비적립형(non-accumulating) vs 적립형(accumulating)
// 구분이 트래킹 타입별로 정확한지 검증한다. whitelist-false 패턴: 비적립형 타입을 명시적으로
// false 로 두고, 적립형(GetItem)만 기본 true. EnterInn/ArrivePort/HasCargo/HireCrew 는
// 값 계산이 미구현(GetNonAccumulatingValue // TODO)이지만 분류상 비적립형이다 — 적립 소스가
// 없어 Count 판정 시 영원히 미완료가 되므로 비적립형으로 고정한다.
func TestIsAccumulatingTrackingType(t *testing.T) {
	cases := []struct {
		name string
		tt   ETrackingType
		want bool
	}{
		// 비적립형(상태형/이벤트성): 완료 시점에 GetNonAccumulatingValue 로 현재 값 계산.
		{"Production", TrackingTypeProduction, false},
		{"HasItem", TrackingTypeHasItem, false},
		{"PlaceFacility", TrackingTypePlaceFacility, false},
		// 이벤트성 — 값 계산은 미구현(// TODO)이나 분류는 비적립형으로 고정.
		{"ArrivePort", TrackingTypeArrivePort, false},
		{"HasCargo", TrackingTypeHasCargo, false},
		{"EnterInn", TrackingTypeEnterInn, false},
		{"EnterAuction", TrackingTypeEnterAuction, false},
		// ExpandTile = 공관 확장 횟수(users.homestead_expansion_count)를 완료 값으로 읽는 상태형.
		{"ExpandTile", TrackingTypeExpandTile, false},
		// 적립형은 GetItem 하나. unknown/future 는 기본 적립형(true) 유지.
		{"GetItem", TrackingTypeGetItem, true},
		{"unknown/future default", ETrackingType(255), true},
	}
	for _, c := range cases {
		if got := IsAccumulatingTrackingType(c.tt); got != c.want {
			t.Errorf("%s: IsAccumulatingTrackingType(%v) = %v, want %v",
				c.name, c.tt, got, c.want)
		}
	}
}
