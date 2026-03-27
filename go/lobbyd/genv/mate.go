package genv

// FS1: 이전 프로젝트의 메이트 시스템 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fs1/cms"
	"fs1/proto/co"
)

const (
	MatePresetFlagAutoSwitch = 1 << iota
	MatePresetFlagNone       = 0
	MatePresetFlagDefault    = MatePresetFlagAutoSwitch
	MatePresetFlagAll        = MatePresetFlagAutoSwitch
)

type FMatePresetEntry struct {
	co.FMatePreset
	IsLoaded bool
}

type FMate struct {
	co.FMate
	Item     *FStackItem
	IsLoaded bool
}

type FMateReg struct {
	LvRow   *cms.FMateLvRow
	DuelLv  int
	Adv     *FMateAdv
	Presets [cms.PresetMax]FMatePresetEntry
}

type FMateItemMap map[cms.FMateNo]*FMate

func NewMateReg() *FMateReg {
	mate := &FMateReg{}
	for i := range mate.Presets {
		entry := &mate.Presets[i]
		entry.Preset = int32(i)
		entry.Flag = MatePresetFlagDefault
		entry.GirlSlots = make([]cms.FMateNo, cms.MateSlotMax)
		entry.LordSlots = make([]cms.FMateNo, cms.MateSlotMax)
	}
	return mate
}

func NewMate(item *FStackItem) *FMate {
	gearLvSlots := make([]int32, cms.MateGearSlotTypeMax)
	for i := range gearLvSlots {
		gearLvSlots[i] = 1
	}

	return &FMate{
		Item: item,
		FMate: co.FMate{
			No:          item.Row.MateNoRow.No,
			WearingCos:  item.Row.MateNoRow.DefaultCos,
			Placement:   -1,
			SkillSlots:  make([]cms.FMateSkillNo, cms.MateSkillSlotMax),
			GearLvSlots: gearLvSlots,
			SpCoolSec:   -1,
		},
	}
}

func NewViewMate(itemNo cms.FItemNo, itemLv int, itemRow *cms.FItemRow) *co.FViewMate {
	gearLvSlots := make([]int32, cms.MateGearSlotTypeMax)
	for i := range gearLvSlots {
		gearLvSlots[i] = 1
	}

	return &co.FViewMate{
		Item: co.FLvItem{
			No: itemNo,
			Lv: int32(itemLv),
		},
		WearingCos:  itemRow.MateNoRow.DefaultCos,
		SkillSlots:  make([]cms.FMateSkillNo, cms.MateSkillSlotMax),
		GearLvSlots: gearLvSlots,
	}
}

func (this *FMate) IsUnlockedCos(cosNo cms.FMateCosNo) bool {
	for _, c := range this.UnlockedCoss {
		if c == cosNo {
			return true
		}
	}

	return false
}
*/
