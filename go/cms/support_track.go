package cms

// 적립형(accumulating) 트래킹 타입 여부.
// 적립형은 행동(아이템 획득 등) 시점의 훅으로 카운트가 누적되고,
// current-state 타입은 보상 시점에 현재 상태를 직접 검사한다(저장 count 미사용).
// japchae 의 IsAccumulatingTrackingType 포팅 — whitelist-false 패턴:
// 알려진 current-state 타입을 명시적으로 false 로 두고, 그 외(GetItem 적립형 +
// 아직 미구현/미정의 타입 ArrivePort/HasCargo/향후)는 기본 적립형(true)으로 간주한다.
func IsAccumulatingTrackingType(trackingType ETrackingType) bool {
	switch trackingType {
	// current-state(상태형): Production/HasItem 은 fs1 오리지널, PlaceFacility 는
	// 배치된(state>=Placed) 시설 수를 보상 시점에 검사. 누적 카운트가 아니다.
	case TrackingTypeProduction, TrackingTypeHasItem, TrackingTypePlaceFacility:
		return false
	}
	return true
}
