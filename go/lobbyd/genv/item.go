package genv

// FS1: 이전 프로젝트의 아이템 시스템 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fmt"
	"fs1/cms"
	"fs1/common/num"
	"fs1/common/random"
	"fs1/common/zapper"
	"fs1/proto/co"
	"runtime"
)

type EItemDiffState uint8

const (
	ItemDiffStateCreated EItemDiffState = iota
	ItemDiffStateSaved
	ItemDiffStateApplied
	ItemDiffStatePacketized
	MaxItemDiffState
)

type FItemDiff struct {
	State             EItemDiffState
	Actions           []IItemAction
	OkCount           int
	OverflowItems     []cms.FItemNo // it's OK to add to nil slice
	InsufficientItems []cms.FItemNo
	BadUniqueItems    []cms.FItemNo
	MultiFailedItems  []cms.FItemNo // failed to consume item several times
	Rng               *random.FGen
}

type FItem struct {
	Row    *cms.FItemRow
	Amount int
	Lv     int
	Opt    any
}

type FStackItem struct {
	Id     cms.FItemId
	Row    *cms.FItemRow
	Amount int
	Lv     int
}

type FUniqueItem struct {
	Id     cms.FItemId
	Lv     int
	Opt    string
	OptObj any
	Group  *FUniqueItemGroup
}

type FUniqueItemGroup struct {
	Row   *cms.FItemRow
	Items map[cms.FItemId]*FUniqueItem
}

// ItemTypeMaseki, ItemTypePermContract: empty
// for others, see co.yml
type FUniqueItemOptEmpty struct {
}

type IItem interface {
	GetId() cms.FItemId
	GetRow() *cms.FItemRow
	GetAmount() int
	GetLv() int
	GetOpt() string
	MaxAmount() int
	ToStackItem() *FStackItem
	ToUniqueItem() *FUniqueItem
	IsVaultType() bool
}

type IItemGroup interface {
	GetRow() *cms.FItemRow
	GetAmount() int
	MaxAmount() int
	ToStackItem() *FStackItem
	ToUniqueGroup() *FUniqueItemGroup
	IsVaultType() bool
	CanIncAmount(amount int) error
	CanDecAmount(amount int) error
}

// FStackItem or FUniqueItem
type FItemIdMap map[cms.FItemId]IItem

// FStackItem or FUniqueItemGroup
type FItemNoMap map[cms.FItemNo]IItemGroup

// owned equip items, equip item should be stack item
type FEquipItemMap map[cms.FEquipNo]*FStackItem

// working same as equip item
type FSkillItemMap map[cms.FSkillItemNo]*FStackItem
type FMateSkillItemMap map[cms.FMateSkillNo]*FStackItem
type FMonToFindItemMap map[cms.FMonToFindNo]*FStackItem

type FInven struct {
	MapByItemId        FItemIdMap
	MapByItemNo        FItemNoMap
	MapByEquipNo       FEquipItemMap
	MapBySkillItemNo   FSkillItemMap
	MapByMateSkillNo   FMateSkillItemMap
	MapByMateNo        FMateItemMap
	MapByMonToFindNo   FMonToFindItemMap
	DpTransformedItems map[cms.FItemNo]bool
}

type FHuntRewards struct {
	Items []co.FItem
}

type FEquipSlotEx struct {
	co.FEquipSlot
	EffectRow *cms.FEquipRow
	LookRow   *cms.FEquipRow
}

type FEquip struct {
	EquipSlot [cms.EquipSlotTypeMax]*FEquipSlotEx
}

type FMateAdvDropDailyLimit struct {
	ResetCounter int
	DropCounts   map[cms.FMateAdvDropDailyLimitPackNo]int
}

var gStrsItemDiffState = [...]string{
	"Created",
	"Saved",
	"Applied",
	"Packetized",
}

var gDefaultRngForRandomItem *random.FGen = random.NewLocked()

func NewItemDiff() *FItemDiff {
	return &FItemDiff{
		State:   ItemDiffStateCreated,
		Actions: make([]IItemAction, 0),
		Rng:     gDefaultRngForRandomItem,
	}
}

func NewItemDiffWithRng(rng *random.FGen) *FItemDiff {
	return &FItemDiff{
		State:   ItemDiffStateCreated,
		Actions: make([]IItemAction, 0),
		Rng:     rng,
	}
}

func NewInventory() *FInven {
	return &FInven{
		MapByItemId:        make(FItemIdMap),
		MapByItemNo:        make(FItemNoMap),
		MapByEquipNo:       make(FEquipItemMap),
		MapBySkillItemNo:   make(FSkillItemMap),
		MapByMateSkillNo:   make(FMateSkillItemMap),
		MapByMateNo:        make(FMateItemMap),
		MapByMonToFindNo:   make(FMonToFindItemMap),
		DpTransformedItems: make(map[cms.FItemNo]bool),
	}
}

func NewHuntRewards() *FHuntRewards {
	return &FHuntRewards{}
}

func NewEquip() *FEquip {
	return &FEquip{}
}

func IsHighestStageRenewal(adv *FAdv) bool {
	return IsCommonHighestStageRenewal(&adv.FAdvCommon)
}

func IsCommonHighestStageRenewal(adv *FAdvCommon) bool {
	if adv.Difficulty > adv.HighestStageDiff {
		return true
	}

	if adv.Difficulty < adv.HighestStageDiff {
		return false
	}

	return adv.CurrentStageRow.No > adv.HighestStageNo
}

func IsEmptyItemDiff(itemDiff *FItemDiff) bool {
	return len(itemDiff.Actions) == 0 || itemDiff.OkCount == 0
}

func LogInvalidItemDiffState(itemDiff *FItemDiff, userId cms.FUserId) {
	var firstActionType string
	var firstActionItemNo cms.FItemNo

	if len(itemDiff.Actions) > 0 {
		firstActionType = itemDiff.Actions[0].Type().String()
		firstActionItemNo = itemDiff.Actions[0].No()
	} else {
		firstActionType = "None"
	}

	var buf [4096]byte
	n := runtime.Stack(buf[:], false)
	stackTrace := string(buf[:n])
	lines := 0
	for i, c := range stackTrace {
		if c == '\n' {
			lines++
			if lines == 10 {
				stackTrace = stackTrace[:i]
				break
			}
		}
	}

	zapper.Error(
		"Invalid item diff state",
		"UserId", userId,
		"State", itemDiff.State,
		"FirstActionType", firstActionType,
		"FirstActionItemNo", firstActionItemNo,
		"StackTraceTop10", stackTrace,
	)
}

func (this EItemDiffState) String() string {
	if this < MaxItemDiffState {
		return gStrsItemDiffState[this]
	}

	return fmt.Sprintf("EItemDiffState(%d)", this)
}

func (this *FStackItem) GetId() cms.FItemId {
	return this.Id
}

func (this *FStackItem) GetRow() *cms.FItemRow {
	return this.Row
}

func (this *FStackItem) GetAmount() int {
	return this.Amount
}

func (this *FStackItem) GetLv() int {
	return this.Lv
}

func (this *FStackItem) GetOpt() string {
	return ""
}

func (this *FStackItem) MaxAmount() int {
	return cms.GetItemMaxAmount(this.Row)
}

func (this *FStackItem) ToStackItem() *FStackItem {
	return this
}

func (this *FStackItem) ToUniqueItem() *FUniqueItem {
	return nil
}

func (this *FStackItem) ToUniqueGroup() *FUniqueItemGroup {
	return nil
}

func (this *FStackItem) IsVaultType() bool {
	return cms.IsVaultType(this.Row.ItemType)
}

func (this *FStackItem) CanIncAmount(amount int) error {
	return cms.CanIncItemAmount(this.Amount, amount, this.MaxAmount())
}

// use after CanIncAmount
func (this *FStackItem) ApplyInc(amount int) {
	this.Amount = this.Amount + amount
}

func (this *FStackItem) CanDecAmount(amount int) error {
	return cms.CanDecItemAmount(this.Amount, amount)
}

// use after CanDecAmount
func (this *FStackItem) ApplyDec(amount int) {
	this.Amount = this.Amount - amount
}

func (this *FStackItem) SetLv(lv int) {
	this.Lv = lv
}

func (this *FUniqueItem) GetId() cms.FItemId {
	return this.Id
}

func (this *FUniqueItem) GetRow() *cms.FItemRow {
	return this.Group.Row
}

func (this *FUniqueItem) GetAmount() int {
	return 1
}

func (this *FUniqueItem) GetLv() int {
	return this.Lv
}

func (this *FUniqueItem) GetOpt() string {
	return this.Opt
}

func (this *FUniqueItem) MaxAmount() int {
	return 1
}

func (this *FUniqueItem) ToStackItem() *FStackItem {
	return nil
}

func (this *FUniqueItem) ToUniqueItem() *FUniqueItem {
	return this
}

func (this *FUniqueItem) IsVaultType() bool {
	return false
}

func (this *FUniqueItem) SetLv(lv int) {
	this.Lv = lv
}

func (this *FUniqueItemGroup) GetRow() *cms.FItemRow {
	return this.Row
}

func (this *FUniqueItemGroup) GetAmount() int {
	return len(this.Items)
}

func (this *FUniqueItemGroup) MaxAmount() int {
	return cms.GetItemMaxAmount(this.Row)
}

func (this *FUniqueItemGroup) CanIncAmount(amount int) error {
	if err := cms.CanIncItemAmount(this.GetAmount(), amount, this.MaxAmount()); err != nil {
		return fmt.Errorf("%w: unique item no %d", err, this.Row.No)
	}

	return nil
}

func (this *FUniqueItemGroup) CanDecAmount(amount int) error {
	if err := cms.CanDecItemAmount(this.GetAmount(), amount); err != nil {
		return fmt.Errorf("%w: unique item no %d", err, this.Row.No)
	}

	return nil
}

func (this *FUniqueItemGroup) ToStackItem() *FStackItem {
	return nil
}

func (this *FUniqueItemGroup) ToUniqueGroup() *FUniqueItemGroup {
	return this
}

func (this *FUniqueItemGroup) IsVaultType() bool {
	return false
}

func (this *FEquipSlotEx) ClearLook() {
	this.LookNo = cms.EquipNoInvalid
	this.LookRow = nil
}

func EstimateAllowedMaxLvEquipEnchantCount(equipRow *cms.FEquipRow, inAmount int) int {
	cnt := (inAmount - 1) / int(equipRow.MaxLvAfterAmount)
	if cnt < 1 {
		return 0
	}

	if equipRow.MaxLvAfterBonusItemNoRow.ItemType == cms.ItemTypeRandomItem {
		candItemCnt := num.Clamp(cnt*int(equipRow.MaxLvAfterBonusItemAmount), 0, int(cms.AllowedEnchantRandItemCnt))
		cnt = candItemCnt / int(equipRow.MaxLvAfterBonusItemAmount)
	}

	return cnt
}

func EstimateAllowedMaxLvSkillEnchantCount(skillItemRow *cms.FSkillItemRow, inAmount int) int {
	cnt := (inAmount - 1) / int(skillItemRow.MaxLvAfterAmount)
	if cnt < 1 {
		return 0
	}

	if skillItemRow.MaxLvAfterBonusItemNoRow.ItemType == cms.ItemTypeRandomItem {
		candItemCnt := num.Clamp(cnt*int(skillItemRow.MaxLvAfterBonusItemAmount), 0, int(cms.AllowedEnchantRandItemCnt))
		cnt = candItemCnt / int(skillItemRow.MaxLvAfterBonusItemAmount)
	}

	return cnt
}
*/
