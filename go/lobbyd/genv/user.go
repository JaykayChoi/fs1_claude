package genv

import (
	"fs1/common/zapper"
	"fs1/proto/co"
)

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

	// FS1: LvRow, Pvp, GirlCombatPower, LordCombatPower, DarkLv, PaidInstallment,
	// TalentStatus, Equip, WeaponMastery, MasekiAlchemy, Lumi, Collection,
	// LastLogoutTime, SkillPresets, MasekiPresets, CombatPreset, CpContents,
	// LastUpdated, Stat/BaseStat/TalentStat/EquipStat/SkillStat/JobStat/MasteryStat/
	// MateStat/DgStat/MasekiStat, ContentStat 미구현

	// Reside only in the memory
	DirtyStatFlags int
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
	return &FUser{}
}

func (this *FUser) IsLookupSavedAll() bool {
	return this.RegServer.ServerFlag&ServerFlagLookupSavedAll != 0
}

func (this *FUser) IsRegisteredRanking() bool {
	return this.RegServer.ServerFlag&ServerFlagRegisteredRanking != 0
}

func (this *FUser) IsRegisteredArena() bool {
	return this.RegServer.ServerFlag&ServerFlagRegisteredArena != 0
}

func (this *FUser) CombatPower() float64 {
	// FS1: Stat 미구현
	return 0
}

func (this *FUser) CombatPowerLogField() zapper.Field {
	// FS1: Stat 미구현
	return zapper.Float64("CombatPower", 0)
}
