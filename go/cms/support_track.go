package cms

// 적립형(accumulating) 트래킹 타입 여부.
// 적립형은 행동(아이템 획득 등) 시점의 훅으로 카운트가 누적되고,
// current-state 타입(Production/HasItem)은 보상 시점에 현재 상태를 직접 검사한다.
// japchae 의 IsAccumulatingTrackingType 포팅 — fs1 은 3-type 모델이라 GetItem 만 적립형.
func IsAccumulatingTrackingType(trackingType ETrackingType) bool {
	switch trackingType {
	case TrackingTypeGetItem:
		return true
	}
	return false
}
