package genv

import (
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/proto/co"
)

// type FTalentPresetEx struct {
// 	Preset  int32
// 	Name    string
// 	Talents map[int32]*co.FTalent
// }

// type FTalentAutoCfgEx struct {
// 	Grade cms.ETalentGradeType
// 	Batch int32
// 	Cfgs  map[int32]co.FTalentAutoCfgProperty
// }

// type FTalentPresets map[int32]*FTalentPresetEx
// type FTalentPresetInfo struct {
// 	TalentPresets FTalentPresets
// 	AutoCfgs      *FTalentAutoCfgEx
// }

// type FSkillPresets map[int32]*co.FSkillPreset
// type FWeaponMastery [cms.WeaponMasteryTypeMax]map[int32]*co.FWeaponMasterySlot

// type FTalentStatus struct {
// 	PresetInfo *FTalentPresetInfo
// 	Rng        *random.FGen

// 	// Reside only in the memory
// 	TalentCandi            *co.FTalent
// 	TalentRndSeed          []byte
// 	GradesOfDroppedTalents []cms.ETalentGradeType
// 	lastReqTime            time.Time
// }

// type FMasekiAlchemy struct {
// 	Grade            int
// 	Lv               int
// 	Step             int
// 	CreateFinishTime time.Time
// 	IsLoaded         bool
// }

// type FMasekiPresetEntry struct {
// 	co.FMasekiPreset
// 	Items    []*FUniqueItem
// 	IsLoaded bool
// }

// type FMasekiPresets struct {
// 	Presets [cms.PresetMax]FMasekiPresetEntry
// }

// type FLumi struct {
// 	co.FLumiLv
// 	Presets  [cms.PresetMax]co.FLumiPreset
// 	IsLoaded bool
// }

// type FCollection struct {
// 	Entries map[cms.FCollectionNo]co.FCollectionEntry
// }

// type FCpEntry struct {
// 	co.FCombatPreset
// 	IsLoaded bool
// }

// type FCombatPreset struct {
// 	Entries [cms.PresetMax]FCpEntry
// }

type FDetectedHack struct {
	Color  cms.EHackColor
	Reason cms.EHackReason
}

// type FArena struct {
// 	// status and refresh
// 	ResetCounter   int
// 	RankingRecords map[cms.ERankingType][]co.FArenaRecord

// 	// candidates
// 	RankingType   cms.ERankingType
// 	MyRank        *co.FArenaRank
// 	CandiPool     []co.FArenaRank
// 	Candidates    []co.FArenaRank
// 	CandiPoolTime time.Time

// 	// enter
// 	OppId     cms.FUserId // opponent index in candidates
// 	EnterTime time.Time

// 	// logging
// 	OppLp any // dependency problem: *lookup.FUser
// }

// type FPvp struct {
// 	Arena *FArena
// }

type FUser struct {
	// from FUserProfile
	Name            string
	NameChangeCount int

	HomesteadExpansionCount int

	// True once the user has watched the prologue cutscene. Mirrored from
	// wdb.FUser at login (session.onLogin) and flipped in-memory by the
	// /user/prologueCompleted handler right after its DB UPDATE commits, so the
	// handler's idempotent short-circuit reads the value it writes.
	IsPrologueSeen bool

	RegServer co.FRegServer
	// LvRow           *cms.FHeroLvRow
	// Pvp             *FPvp
	// GirlCombatPower float64 // combat power from the client
	// LordCombatPower float64
	// DarkLv          int
	// PaidInstallment int
	// TalentStatus    *FTalentStatus
	// Equip           *FEquip
	// WeaponMastery   *FWeaponMastery
	// MasekiAlchemy   *FMasekiAlchemy
	// Lumi            *FLumi
	// Collection      *FCollection
	UserGuild *co.FUserGuild
	// LastLogoutTime time.Time
	// SkillPresets   *FSkillPresets
	// MasekiPresets  *FMasekiPresets
	// CombatPreset   *FCombatPreset
	// CpContents     []int32

	// Reside only in the memory
	DirtyStatFlags int
	// LastUpdated    time.Time
	// Stat           cms.FHeroStat
	// BaseStat       cms.FHeroStat
	// TalentStat     cms.FHeroStat
	// EquipStat      cms.FHeroStat
	// SkillStat      cms.FHeroStat
	// JobStat        cms.FHeroStat
	// MasteryStat    cms.FHeroStat // weapon mastery, lumi
	// MateStat       cms.FHeroStat
	// DgStat         cms.FHeroStat
	// MasekiStat     cms.FHeroStat

	// Reside only in the memory
	// ContentStat         cms.FContentStat
	// TrainingContentStat cms.FContentStat
	// FacilityContentStat cms.FContentStat
	// MaContentStat       cms.FContentStat
	// ItemContentStat     cms.FContentStat
}

const (
	ServerFlagLookupSavedAll = 1 << iota
	ServerFlagRegisteredRanking
	ServerFlagRegisteredArena
	ServerFlagNone = 0
)

const (
	UserStatFlagBase = 1 << iota
	UserStatFlagTalent
	UserStatFlagEquip
	UserStatFlagJob
	UserStatFlagMastery
	UserStatFlagSkill
	UserStatFlagMate
	UserStatFlagCp
	UserStatFlagDg
	UserStatFlagMaseki
	UserStatFlagAll = UserStatFlagBase | UserStatFlagTalent | UserStatFlagEquip |
		UserStatFlagJob | UserStatFlagMastery | UserStatFlagSkill | UserStatFlagMate | UserStatFlagCp |
		UserStatFlagDg | UserStatFlagMaseki
)

const (
	ContentStatFlagTraining = 1 << iota
	ContentStatFlagFacility
	ContentStatFlagMa // MasekiAlchemy
	ContentStatFlagItem
	ContentStatFlagAll = ContentStatFlagTraining | ContentStatFlagFacility | ContentStatFlagMa |
		ContentStatFlagItem
)

func NewUser() *FUser {
	// ret := &FUser{
	// 	Pvp: &FPvp{
	// 		Arena: &FArena{
	// 			RankingType: cms.RankingTypeMax,
	// 		},
	// 	},
	// 	TalentStatus: &FTalentStatus{
	// 		Rng: random.NewUnlocked(),
	// 	},
	// 	CpContents: make([]int32, cms.CpContentMax),
	// }
	// ret.TalentStatus.TalentRndSeed = ret.TalentStatus.Rng.State()
	// return ret

	return &FUser{}
}

// // NewWeaponMastery creates a new instance of FWeaponMastery and initializes its slots.
// func NewWeaponMastery() *FWeaponMastery {
// 	mastery := &FWeaponMastery{}
// 	for i := 0; i < int(cms.WeaponMasteryTypeMax); i++ {
// 		masteryType := cms.EWeaponMasteryType(i)
// 		maxSlot := cms.GetWeaponMasteryMaxSlots(masteryType)
// 		mastery[i] = make(map[int32]*co.FWeaponMasterySlot)
// 		for j := 1; j <= maxSlot; j++ {
// 			mastery[i][int32(j)] = &co.FWeaponMasterySlot{
// 				MasterySlot: int32(j),
// 				Lv:          1, // Lv 초기값 설정
// 			}
// 		}
// 	}
// 	return mastery
// }

// func NewTalentPresetInfo() *FTalentPresetInfo {
// 	return &FTalentPresetInfo{
// 		TalentPresets: NewTalentPresets(),
// 		AutoCfgs:      nil,
// 	}
// }

// func NewTalentPresets() FTalentPresets {
// 	return make(FTalentPresets)
// }

// func NewTalentPresetEx(preset int32) *FTalentPresetEx {
// 	return &FTalentPresetEx{
// 		Preset:  preset,
// 		Talents: make(map[int32]*co.FTalent),
// 	}
// }

// func NewFTalentAutoCfgEx() *FTalentAutoCfgEx {
// 	return &FTalentAutoCfgEx{
// 		Grade: cms.TalentGradeTypeCommon,
// 		Batch: 1,
// 		Cfgs:  make(map[int32]co.FTalentAutoCfgProperty),
// 	}
// }

// func NewMasekiAlchemy() *FMasekiAlchemy {
// 	return &FMasekiAlchemy{
// 		Grade: 1,
// 		Lv:    1,
// 		Step:  1,
// 	}
// }

// func NewLumi() *FLumi {
// 	lumi := &FLumi{}
// 	for i := range lumi.Presets {
// 		entry := &lumi.Presets[i]
// 		entry.Preset = int32(i)
// 	}
// 	return lumi
// }

// func NewCollection() *FCollection {
// 	return &FCollection{
// 		Entries: make(map[cms.FCollectionNo]co.FCollectionEntry),
// 	}
// }

// func NewCollectionEntry(no cms.FCollectionNo) co.FCollectionEntry {
// 	return co.FCollectionEntry{
// 		No:   no,
// 		Star: 1,
// 		Lv:   1,
// 	}
// }

// func NewSkillPresets() *FSkillPresets {
// 	skillPresets := FSkillPresets(make(map[int32]*co.FSkillPreset))
// 	return &skillPresets
// }

// func NewCombatPreset() *FCombatPreset {
// 	cp := &FCombatPreset{}
// 	for i := range cp.Entries {
// 		entry := &cp.Entries[i]
// 		entry.Preset = int32(i)
// 		entry.SubPresets = make([]int32, cms.CpSubTypeMax)
// 		entry.SubPresets[cms.CpSubTypeLordSkill] = cms.PresetLordOffset
// 	}
// 	return cp
// }

// func NewMasekiPresets() *FMasekiPresets {
// 	presets := &FMasekiPresets{}

// 	for i := range presets.Presets {
// 		entry := &presets.Presets[i]
// 		entry.Preset = int32(i)
// 		entry.Slots = make([]cms.FItemId, cms.MasekiSlotMax)
// 		entry.Items = make([]*FUniqueItem, cms.MasekiSlotMax)
// 	}

// 	return presets
// }

// func ToEquip(equipNos *[cms.EquipSlotTypeMax]cms.FEquipNo) *FEquip {
// 	ret := NewEquip()

// 	// 방어구일 경우는 effect와 look 공통이고 코스튬일 경우는 look, 장신구는 스킵하고, 그외 슬롯타입을 effect 데이터이다.
// 	for i, equipNo := range equipNos {
// 		slotType := cms.EEquipSlotType(i)
// 		var equipRow *cms.FEquipRow
// 		if !equipNo.IsInvalid() {
// 			equipRow = cms.Equip[equipNo]
// 		}

// 		switch slotType {
// 		case cms.EquipSlotTypeArmor:
// 			ret.EquipSlot[i] = NewEquipSlot(equipRow, equipRow)
// 		case cms.EquipSlotTypeCostumeM, cms.EquipSlotTypeCostumeP:
// 			ret.EquipSlot[i] = NewEquipSlot(nil, equipRow)
// 		case cms.EquipSlotTypeAccM, cms.EquipSlotTypeAccP:
// 			ret.EquipSlot[i] = NewEquipSlot(nil, nil)
// 		default:
// 			ret.EquipSlot[i] = NewEquipSlot(equipRow, nil)
// 		}
// 	}

// 	return ret
// }

// func NewEquipSlot(effectRow, lookRow *cms.FEquipRow) *FEquipSlotEx {
// 	slot := &FEquipSlotEx{}
// 	if effectRow != nil {
// 		slot.EffectRow = effectRow
// 		slot.EffectNo = effectRow.No
// 	}
// 	if lookRow != nil {
// 		slot.LookRow = lookRow
// 		slot.LookNo = lookRow.No
// 	}
// 	return slot
// }

// func ToEquipSlot(equipSlot *co.FEquipSlot) *FEquipSlotEx {
// 	if equipSlot == nil {
// 		return nil
// 	}

// 	return &FEquipSlotEx{
// 		FEquipSlot: *equipSlot,
// 		EffectRow:  cms.Equip[equipSlot.EffectNo],
// 		LookRow:    cms.Equip[equipSlot.LookNo],
// 	}
// }

// func (this *FUser) GetGoldRatio() int32 {
// 	return int32(this.Stat[cms.HeroStatTypeGetGoldRatio])
// }

func (this *FUser) IsLookupSavedAll() bool {
	return this.RegServer.ServerFlag&ServerFlagLookupSavedAll != 0
}

func (this *FUser) IsRegisteredRanking() bool {
	return this.RegServer.ServerFlag&ServerFlagRegisteredRanking != 0
}

func (this *FUser) IsRegisteredArena() bool {
	return this.RegServer.ServerFlag&ServerFlagRegisteredArena != 0
}

// func (this *FUser) EmplaceTalent(talent *co.FTalent) {
// 	if talent == nil {
// 		return
// 	}
// 	this.TalentStatus.PrepareTalentPresetIfnotExists(talent.Preset)
// 	talentPreset := this.TalentStatus.PresetInfo.TalentPresets[talent.Preset]
// 	talentPreset.Talents[talent.Slot] = talent
// }

// func (this *FUser) CancelTalentCreation() {
// 	this.TalentStatus.TalentCandi = nil
// 	this.TalentStatus.GradesOfDroppedTalents = []cms.ETalentGradeType{}
// 	this.TalentStatus.lastReqTime = time.Time{}
// }

func (this *FUser) CombatPower() float64 {
	// return this.Stat[cms.HeroStatTypeCombatPower]
	return 0
}

func (this *FUser) CombatPowerLogField() zapper.Field {
	// return this.Stat.LargeToLogField(cms.HeroStatTypeCombatPower)
	return zapper.Float64("CombatPower", 0)
}

// func (this *FUser) ClientCombatPowerLogField() zapper.Field {
// 	return zapper.String("ClientCombatPower",
// 		num.FormatLargeFloat64(this.GirlCombatPower+this.LordCombatPower))
// }

// func (this *FUser) GetCpEntryByContent(content cms.ECpContent) *FCpEntry {
// 	preset := this.CpContents[content]
// 	return this.GetCpEntry(preset)
// }

// func (this *FUser) GetCpEntry(preset int32) *FCpEntry {
// 	return &this.CombatPreset.Entries[preset]
// }

// func (this *FUser) GetCurrentTalentPreset(stance cms.EHeroStance) int32 {
// 	cpEntry := this.GetCpEntryByContent(cms.CpContentAdv)

// 	subPresetType := cms.CpSubTypeGirlTalent
// 	if stance == cms.HeroStanceLord {
// 		subPresetType = cms.CpSubTypeLordTalent
// 	}

// 	talentPreset := cpEntry.SubPresets[subPresetType]
// 	this.TalentStatus.PrepareTalentPresetIfnotExists(talentPreset)

// 	return talentPreset
// }

// func (this *FUser) GetCurrentMasekiPreset(stance cms.EHeroStance) int32 {
// 	cpEntry := this.GetCpEntryByContent(cms.CpContentAdv)

// 	subPresetType := cms.CpSubTypeGirlMaseki
// 	if stance == cms.HeroStanceLord {
// 		subPresetType = cms.CpSubTypeLordMaseki
// 	}

// 	return cpEntry.SubPresets[subPresetType]
// }

// func (this *FUser) GetCurrentLumiPreset(stance cms.EHeroStance) int32 {
// 	cpEntry := this.GetCpEntryByContent(cms.CpContentAdv)

// 	subPresetType := cms.CpSubTypeGirlLumi
// 	if stance == cms.HeroStanceLord {
// 		subPresetType = cms.CpSubTypeLordLumi
// 	}

// 	return cpEntry.SubPresets[subPresetType]
// }

// func (this *FTalentStatus) PrepareTalentPresetIfnotExists(preset int32) {
// 	if _, ok := this.PresetInfo.TalentPresets[preset]; !ok {
// 		this.PresetInfo.TalentPresets[preset] = NewTalentPresetEx(preset)
// 	}
// }

// func (this *FTalentStatus) SetLastReqTime(t time.Time) {
// 	this.lastReqTime = t
// }

// func (this *FTalentStatus) CheckCreationCooltime() error {
// 	if this.lastReqTime.IsZero() {
// 		return nil
// 	}

// 	timeInterval := time.Since(this.lastReqTime)
// 	if timeInterval < gconf.TalentCreateCooltime {
// 		return fmt.Errorf("Talent create interval: %v", timeInterval)
// 	}
// 	return nil
// }

// func (this *FMasekiAlchemy) CanEnchant() bool {
// 	if this.Grade != int(cms.MaxMasekiAlchemyGrade) {
// 		return true
// 	}
// 	if this.Lv != int(cms.MaxMasekiAlchemyLv) {
// 		return true
// 	}
// 	if this.Step != int(cms.MaxMasekiAlchemyStep) {
// 		return true
// 	}

// 	return false
// }

// func (this *FMasekiAlchemy) PredictEnchant() (int, int, int) {
// 	if this.Step < int(cms.MaxMasekiAlchemyStep) {
// 		return this.Grade, this.Lv, this.Step + 1
// 	}

// 	if this.Lv < int(cms.MaxMasekiAlchemyLv) {
// 		return this.Grade, this.Lv + 1, 1
// 	}

// 	if this.Grade < int(cms.MaxMasekiAlchemyGrade) {
// 		return this.Grade + 1, 1, 1
// 	}

// 	panic("cannot step up maseki alchemy")
// }

// func (this *FMasekiAlchemy) ApplyEnchant() {
// 	this.Grade, this.Lv, this.Step = this.PredictEnchant()
// }

// func (this *FWeaponMastery) GetMasteryLargestStep(wmType cms.EWeaponMasteryType) int32 {
// 	ret := int32(0)

// 	slots := this[wmType]
// 	for _, mastery := range slots {
// 		ret = num.Max(ret, mastery.Step)
// 	}
// 	return ret
// }

// func (this *FWeaponMastery) Reset(wmType cms.EWeaponMasteryType) {
// 	slots := this[wmType]

// 	for _, mastery := range slots {
// 		mastery.Step = 0
// 		mastery.Lv = 1
// 		mastery.PaidInstallment = 0
// 	}
// }
