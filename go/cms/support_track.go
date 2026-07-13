package cms

// 적립형(accumulating) 트래킹 타입 여부.
// 적립형은 행동(아이템 획득 등) 시점의 훅으로 카운트가 누적되고,
// 비적립형(non-accumulating) 타입은 완료 시점에 GetNonAccumulatingValue 로 현재 값을
// 직접 계산한다(저장 count 미사용). whitelist-false 패턴: 비적립형 타입을 명시적으로 false 로
// 두고, 적립형(GetItem)만 기본 true 다.
// 적립형은 사실상 GetItem 하나뿐 — 그 외 모든 타입은 비적립형이며 완료 값을
// GetNonAccumulatingValue(wtrack) 에서 가져온다. EnterInn/ArrivePort/HasCargo/HireCrew 는
// 아직 값 계산이 미구현이지만(GetNonAccumulatingValue 의 // TODO), 분류상 비적립형이다 —
// 진짜 적립 소스(GetItem 훅)가 없으므로 Count 로 완료를 판정하면 영원히 미완료가 되기 때문이다.
func IsAccumulatingTrackingType(trackingType ETrackingType) bool {
	switch trackingType {
	// 비적립형(non-accumulating): 완료 시점에 GetNonAccumulatingValue 가 현재 값을 계산.
	// Production/HasItem/PlaceFacility/ExpandTile 은 상태형 구현, EnterInn/EnterAuction 은
	// 입장=완료 이벤트성이라 서버 값 항상 1, ArrivePort/HasCargo 는 상태형 구현 —
	// 모두 분류는 비적립형으로 고정한다.
	// (ExpandTile = 공관 확장 횟수 users.homestead_expansion_count 를 완료 값으로 읽는 상태형.)
	// IMPORTANT: 비적립형 타입이 추가될 때 반드시 여기에 등록해야 한다.
	// 누락 시 잘못된 적립형 경로(Count 판정 → 영원히 미완료)로 흘러도 컴파일 오류가 없다.
	case TrackingTypeProduction, TrackingTypeHasItem, TrackingTypePlaceFacility,
		TrackingTypeEnterInn, TrackingTypeEnterAuction, TrackingTypeArrivePort,
		TrackingTypeHasCargo, TrackingTypeExpandTile:
		return false
	}
	return true
}
