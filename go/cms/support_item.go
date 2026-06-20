package cms

import (
	"errors"
	"fs1/common/timeop"
	"math"
)

const (
	ItemTypeUniqueBegin = ItemTypeMaseki     // EItemType = 9
	ItemTypeUniqueEnd   = ItemTypeSeasonPass // EItemType = 14
)

// FS1: const_gen.go에 미생성된 상수. CMS 데이터 설정 후 const_gen.go로 이동 예정.
const (
	TimeRewardAdBonusSec  int32 = 7200
	TimeRewardIntervalSec int32 = 600
	TalentCreateCooltimeSec int32 = 2
)

var gErrItemInvalidAmount = errors.New("invalid amount")
var gErrItemMaxAmount = errors.New("maximum amount exceeded")
var gErrItemInsufficient = errors.New("insufficient amount")

// IsVaultType: Money와 Exp는 vaults 테이블에 저장
func IsVaultType(itemType EItemType) bool {
	return itemType == ItemTypeMoney || itemType == ItemTypeExp
}

// IsFacilityType: Facility 타입 아이템은 facilities 테이블에 저장
// Invariant: IsVaultType, IsFacilityType, IsCrewType, IsDefaultType 은 disjoint+exhaustive (support_item_test.go 참조)
func IsFacilityType(itemType EItemType) bool {
	return itemType == ItemTypeFacility
}

// IsCrewType: Crew 타입 아이템은 crews 테이블에 저장
func IsCrewType(itemType EItemType) bool {
	return itemType == ItemTypeCrew
}

// IsDefaultType: Vault도 Facility도 Crew도 아닌 일반 items 테이블 저장 타입
func IsDefaultType(itemType EItemType) bool {
	return !IsVaultType(itemType) && !IsFacilityType(itemType) && !IsCrewType(itemType)
}

// IsUniqueType: Maseki ~ SeasonPass
func IsUniqueType(itemType EItemType) bool {
	return itemType >= ItemTypeUniqueBegin && itemType <= ItemTypeUniqueEnd
}

// IsSimpleUniqueItemOpt: SeasonPass만 별도 생성 필요, 나머지는 단순 생성 가능
func IsSimpleUniqueItemOpt(itemRow *FItemRow) bool {
	return itemRow.ItemType != ItemTypeSeasonPass
}

// GetItemMaxAmount: MaxAmount=0이면 무제한
func GetItemMaxAmount(row *FItemRow) int {
	if row.MaxAmount == 0 {
		return math.MaxInt
	}
	return int(row.MaxAmount)
}

// CanIncItemAmount: 아이템 수량 증가 가능 여부.
// Rejects when the post-grant total would EXCEED maxAmount (owned+amount > max).
// The pre-fix semantics only rejected when already over (owned > max), which let a
// single grant cross the cap — e.g. a MaxAmount=1 facility could be bought twice
// (count 1 -> 2), breaking generic uniqueness (storage AC1). owned+amount == max
// still passes. The candi <= owned guard catches int overflow before the cap
// comparison (maxAmount is math.MaxInt for unlimited items, so the cap test alone
// cannot detect a wrapped sum).
func CanIncItemAmount(owned, amount, maxAmount int) error {
	if amount <= 0 {
		return gErrItemInvalidAmount
	}
	candi := owned + amount
	if candi <= owned {
		return gErrItemMaxAmount
	}
	if candi > maxAmount {
		return gErrItemMaxAmount
	}
	return nil
}

// CanDecItemAmount: 아이템 수량 감소 가능 여부
func CanDecItemAmount(owned, amount int) error {
	if amount <= 0 {
		return gErrItemInvalidAmount
	}
	if owned < amount {
		return gErrItemInsufficient
	}
	return nil
}

// GetTimeContractDurationSec: 시간 계약 아이템의 지속 시간(초)
func GetTimeContractDurationSec(itemType EItemType) int64 {
	switch itemType {
	case ItemTypeDailyContract:
		return timeop.DayInSeconds
	case ItemTypeWeeklyContract:
		return timeop.WeekInSeconds
	case ItemTypeMonthlyContract:
		return timeop.MonthInSeconds
	default:
		return 0
	}
}
