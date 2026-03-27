package world

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fmt"
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/social/lookup"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/wjob"
	"fs1/proto/co"
	"math"
	"time"
)

// called by final step of loading (adv/status)
// it does not save lookup stat to db, redis
func ResetHeroStat(s genv.ISession) {
	if gconf.HeroStatUpdateMode == cms.HeroStatUpdateModeNone {
		return
	}

	if s.Store().Hero.CombatPower() != 0 {
		return
	}

	updateHeroStatFirst(s.Store(), genv.HeroStatFlagAll)
	updateHeroStatSecond(s.Store())
	s.Store().Hero.LastUpdated = time.Now()
}

func UpdateHeroStat(s genv.ISession, force bool) {
	myHero := s.Store().Hero

	if myHero == nil {
		return
	}
	if myHero.DirtyStatFlags == 0 {
		return
	}
	if !force && time.Since(myHero.LastUpdated) < gconf.HeroStatMinUpdateInterval {
		return
	}

	if !myHero.RegServer.ServerId.IsInvalid() {
		if err := lookup.SaveDirtyComplexFields(s); err != nil {
			zapper.Warn("Failed to save dirty stat to redis",
				"AccountId", s.NumAccountId(), "UserId", s.NumUserId(), "Error", err)
		} else {
			zapper.Debug("Saved dirty stat", "AccountId", s.NumAccountId(), "UserId", s.NumUserId())
		}
	}

	if gconf.HeroStatUpdateMode != cms.HeroStatUpdateModeNone {
		updateHeroStatFirst(s.Store(), myHero.DirtyStatFlags)
		updateHeroStatSecond(s.Store())
	}

	myHero.DirtyStatFlags = 0
	myHero.LastUpdated = time.Now()
}

// called when hero stat needs to be updated
// saves data to db(lv), redis
func SetHeroStatDirty(s genv.ISession, flags int) {
	myHero := s.Store().Hero
	if myHero == nil {
		// item status may give initial equipments and will trigger this before hero is ready
		return
	}

	myHero.DirtyStatFlags |= flags

	if flags&genv.HeroStatFlagBase == 0 {
		return
	}

	// immediately save lookup stat to db (only lv now)
	if err := SaveLookupStat(s.UserId(), myHero); err != nil {
		zapper.Warn("Failed to save lookup stat to db", "AccountId",
			s.NumAccountId(), "UserId", s.NumUserId(), "Error", err)
	} else {
		zapper.Debug("Saved lookup stat", "AccountId", s.NumAccountId(), "UserId", s.NumUserId())
	}
}

func SaveLookupStat(userId cms.FUserId, myHero *genv.FHero) error {
	if err := wdb.UpdateHeroLookupStat(userId, myHero); err != nil {
		return err
	}

	// save to redis only if registered
	if !myHero.RegServer.ServerId.IsInvalid() {
		if err := lookup.SaveStat(userId, myHero); err != nil {
			return err
		}
	}

	return nil
}

// only compute for girl stance, now
func updateHeroStatFirst(store *genv.FStore, flags int) {
	myHero := store.Hero

	updateHeroStatFirstBase(store, flags)
	updateHeroStatFirstMastery(store, flags)
	updateHeroStatFirstTalent(store, flags)
	updateHeroStatFirstEquip(store, flags)
	updateHeroStatFirstSkill(store, flags)
	updateHeroStatFirstJob(store, flags)
	updateHeroStatFirstMate(store, flags)
	updateHeroStatFirstDg(store, flags)
	updateHeroStatFirstMaseki(store, flags)

	stat := &myHero.Stat
	stat.Assign(&myHero.BaseStat)
	stat.Add(&myHero.MasteryStat)
	stat.Add(&myHero.TalentStat)
	stat.Add(&myHero.EquipStat)
	stat.Add(&myHero.SkillStat)
	stat.Add(&myHero.JobStat)
	stat.Add(&myHero.DgStat)
	stat.Add(&myHero.MasekiStat)
}

func updateHeroStatFirstBase(store *genv.FStore, flags int) {
	if flags&genv.HeroStatFlagBase == 0 {
		return
	}

	myHero := store.Hero
	lvRow := myHero.LvRow

	stat := &myHero.BaseStat // array should be referenced by pointer
	stat.Assign(&cms.HeroStatBase)

	debugHeroHp("Base", myHero, stat)

	stat[cms.HeroStatTypeMaxHp] += lvRow.MaxHpAcc
	stat[cms.HeroStatTypeMaxMp] += lvRow.MaxMpAcc
	stat[cms.HeroStatTypeAllAttackPower] += lvRow.AllAttackPowerAcc
	stat[cms.HeroStatTypeAllDefencePower] += lvRow.AllDefencePowerAcc

	debugHeroHp("Base+Lv", myHero, stat)
}

func updateHeroStatFirstTalent(store *genv.FStore, flags int) {
	if flags&genv.HeroStatFlagTalent == 0 {
		return
	}

	myHero := store.Hero
	stat := &myHero.TalentStat
	stat.Clear()

	preset := myHero.GetCurrentTalentPreset(cms.HeroStanceGirl)
	talentPreset := myHero.TalentStatus.PresetInfo.TalentPresets[preset]
	if talentPreset == nil {
		return
	}

	for _, talent := range talentPreset.Talents {
		for _, s := range talent.Base {
			stat[s.StatType] += s.StatVal
		}
		for _, s := range talent.Rand {
			stat[s.StatType] += s.StatVal
		}
	}

	debugHeroHp("Talent", myHero, stat)
}

func updateHeroStatFirstEquip(store *genv.FStore, flags int) {
	if flags&genv.HeroStatFlagEquip == 0 {
		return
	}

	myHero := store.Hero
	stat := &myHero.EquipStat
	stat.Clear()

	equip := myHero.Equip

	for i, slot := range equip.EquipSlot {
		if slot.EffectRow == nil {
			continue
		}
		slotType := cms.EEquipSlotType(i)
		if slotType == cms.EquipSlotTypeCostumeP {
			continue
		}
		if !cms.IsEffectiveEquipSlotOfStance(slotType, cms.HeroStanceGirl) {
			continue
		}

		item, ok := store.Inven.MapByEquipNo[slot.EffectRow.No]
		if !ok {
			zapper.Error("Equip has no item for effect",
				"SlotType", slotType.String(), "EquipNo", slot.EffectRow.No)
			continue
		}
		lvStats, ok := cms.EquipNoToStatMap[slot.EffectRow.No]
		if !ok {
			zapper.Error("Equip has no stat for effect",
				"SlotType", slotType.String(), "EquipNo", item.Row.No, "ItemNo", item.Row.No)
			continue
		}
		itemStat := lvStats[item.Lv]
		for _, s := range itemStat.Equipped {
			stat[s.Type] += s.Val
			debugHeroStat(myHero, "Equipped stat", "EquipSlot", slotType,
				"EquipNo", slot.EffectRow.No, "ItemNo", item.Row.No,
				"StatType", s.Type, "StatVal", s.Val)
		}
	}

	// owned stat
	for equipNo, item := range store.Inven.MapByEquipNo {
		lvStats, ok := cms.EquipNoToStatMap[equipNo]
		if !ok {
			zapper.Error("Equip has no stat", "EquipNo", equipNo, "ItemNo", item.Row.No)
			continue
		}
		itemStat := lvStats[item.Lv]
		for _, s := range itemStat.Owned {
			stat[s.Type] += s.Val
			debugHeroStat(myHero, "Owned stat",
				"EquipNo", equipNo, "ItemNo", item.Row.No, "StatType", s.Type, "StatVal", s.Val)
		}
	}

	debugHeroHp("Equip", myHero, stat)
}

func updateHeroStatFirstSkill(store *genv.FStore, flags int) {
	if flags&genv.HeroStatFlagSkill == 0 {
		return
	}

	myHero := store.Hero
	stat := &myHero.SkillStat
	stat.Clear()

	for sitemNo, item := range store.Inven.MapBySkillItemNo {
		applyOwnedEquipStat(item.Row.SkillItemNoRow.EquipAttributePackNo, item.Lv, stat,
			func() string {
				return fmt.Sprintf("skill item %d has no stat", sitemNo)
			},
			func(s *cms.FHeroStatVal) {
				debugHeroStat(myHero, "Skill stat", "SkillItemNo", sitemNo,
					"StatType", s.Type, "StatVal", s.Val)
			})
	}

	debugHeroHp("Skill", myHero, stat)
}

func updateHeroStatFirstJob(store *genv.FStore, flags int) {
	if flags&genv.HeroStatFlagJob == 0 {
		return
	}

	myHero := store.Hero
	stat := &myHero.JobStat
	stat.Clear()

	// temporary, only calculate girl stance
	jobRow := store.Job.GirlJobRow

	if jobRow.JobSkillPackNoRow != nil {
		for _, skillRow := range jobRow.JobSkillPackNoRow.JobSkillNoRows {
			if skillRow.LockJobSkill {
				continue
			}
			if skillRow.DtSkillNo == int32(cms.SkillNoInvalid) {
				continue
			}
			stat[skillRow.StatType] += skillRow.Value
		}
	}
	if jobRow.JobAttributePackNoRow != nil {
		for _, attrRow := range jobRow.JobAttributePackNoRow.JobAttributeNoRows {
			stat[attrRow.StatType] += attrRow.Value
		}
	}

	for _, entry := range store.JobAwak.Entries {
		if !entry.IsOpened {
			continue
		}
		if !wjob.CanUseAwakEntryByStance(entry, store.Job) {
			continue
		}
		groupRow := entry.Row.AttributePackNoRow.JobAwakeningAttributeGroupNoRows[0]
		enchantLv := entry.Groups[0].Lv
		stat[groupRow.HeroStatType] += cms.GetJobAwakAttrStatVal(groupRow, enchantLv)
	}

	debugHeroHp("Job", myHero, stat)
}

func updateHeroStatFirstMastery(store *genv.FStore, flags int) {
	if flags&genv.HeroStatFlagMastery == 0 {
		return
	}

	myHero := store.Hero
	stat := &myHero.MasteryStat
	stat.Clear()

	// weapon mastery
	totalBonus := float64(0)
	for i, slots := range myHero.WeaponMastery {
		for _, mastery := range slots {
			row := cms.GetWeaponMastery(cms.EWeaponMasteryType(i), mastery.MasterySlot)
			totalBonus += cms.GetWeaponMasteryStatVal(row, mastery.Step, mastery.Lv)
		}
	}

	stat[cms.HeroStatTypeAllAttackPowerRatio] = totalBonus
	stat[cms.HeroStatTypeAllDefencePowerRatio] = totalBonus
	stat[cms.HeroStatTypeMaxHpRatio] = totalBonus

	// shrine of luminess
	myLumi := store.Hero.Lumi
	preset := myHero.GetCurrentLumiPreset(cms.HeroStanceGirl)
	slots := myLumi.Presets[preset].Slots
	for i := range slots {
		slot := &slots[i]
		stat[slot.Stat.StatType] += slot.Stat.StatVal
	}

	// hunt training
	myHuntTrainingInfo := store.HuntContent.TrainingInfo

	for _, training := range myHuntTrainingInfo.Trainings {
		for _, groupRow := range training.Row.HuntTrainingAttrPackNoRow.HuntTrainingAttrGroupNoRows {
			statType := groupRow.HeroStatType
			statVal := cms.GetHeroStatFromHuntTrainingAttrVal(training.Row,
				myHuntTrainingInfo.Grade, myHuntTrainingInfo.Lv, training.Step)
			if statType != cms.HeroStatTypeNone {
				stat[statType] += statVal
			}
		}
	}

	debugHeroHp("Mastery", myHero, stat, zapper.Float64("TotalBonus", totalBonus))
}

func updateHeroStatFirstMate(store *genv.FStore, flags int) {
	if flags&genv.HeroStatFlagMate == 0 {
		return
	}

	myHero := store.Hero
	stat := &myHero.MateStat
	stat.Clear()

	for _, mate := range store.Inven.MapByMateNo {
		applyOwnedEquipStat(mate.Item.Row.MateNoRow.EquipAttributePackNo, mate.Item.Lv, stat,
			func() string {
				return fmt.Sprintf("mate %d has no stat", mate.No)
			},
			func(s *cms.FHeroStatVal) {
				debugHeroStat(myHero, "Mate stat", "MateNo", mate.No, "StatType", s.Type, "StatVal", s.Val)
			})
	}

	for msNo, mateSkill := range store.Inven.MapByMateSkillNo {
		applyOwnedEquipStat(mateSkill.Row.MateSkillNoRow.EquipAttributePackNo1, mateSkill.Lv, stat,
			func() string {
				return fmt.Sprintf("mate skill %d has no stat(PackNo1)", msNo)
			},
			func(s *cms.FHeroStatVal) {
				debugHeroStat(myHero, "Mate skill stat 1", "MateSkillNo", msNo,
					"StatType", s.Type, "StatVal", s.Val)
			})

		if mateSkill.Row.MateSkillNoRow.EquipAttributePackNo2.IsInvalid() {
			continue
		}

		applyOwnedEquipStat(mateSkill.Row.MateSkillNoRow.EquipAttributePackNo2, mateSkill.Lv, stat,
			func() string {
				return fmt.Sprintf("mate skill %d has no stat(PackNo2)", msNo)
			},
			func(s *cms.FHeroStatVal) {
				debugHeroStat(myHero, "Mate skill stat 2", "MateSkillNo", msNo,
					"StatType", s.Type, "StatVal", s.Val)
			})
	}

	debugHeroHp("Mate", myHero, stat)
}

func updateHeroStatFirstDg(store *genv.FStore, flags int) {
	if flags&genv.HeroStatFlagDg == 0 {
		return
	}

	myHero := store.Hero
	myDungeon := store.Dungeon

	stat := &myHero.DgStat
	stat.Clear()

	for _, training := range myDungeon.Trainings {
		row := cms.DgTraining[training.TrainingNo]
		if row.Attribute != cms.HeroStatTypeNone {
			stat[row.Attribute] += row.Value * float64(training.Lv)
		}
	}

	for _, facility := range myDungeon.Facilities {
		statType, statVal := cms.GetHeroStatFromDgAttr(facility.Row.DgAttributePackNoRow, facility.Lv)
		if statType != cms.HeroStatTypeNone {
			stat[statType] += statVal
		}
	}

	for _, attr := range myDungeon.Shelter.Attrs {
		statType, statVal := cms.GetHeroStatFromDgAttr(attr.Row.DgAttributePackNoRow, attr.Lv)
		if statType != cms.HeroStatTypeNone {
			stat[statType] += statVal
		}
	}

	debugHeroHp("Dg", myHero, stat)
}

func updateHeroStatFirstMaseki(store *genv.FStore, flags int) {
	if flags&genv.HeroStatFlagMaseki == 0 {
		return
	}

	myHero := store.Hero
	stat := &myHero.MasekiStat
	stat.Clear()

	myMa := store.Hero.MasekiAlchemy

	index := cms.GetMaEnchantIndex(myMa.Grade, myMa.Lv, myMa.Step)
	maStat := cms.MaEnchantToStat[index]
	for _, s := range maStat.Hero {
		stat[s.Type] += s.Val
	}

	preset := myHero.GetCurrentMasekiPreset(cms.HeroStanceGirl)
	mp := &myHero.MasekiPresets.Presets[preset]
	for _, item := range mp.Items {
		if item == nil {
			continue
		}
		applyBoundMasekiStat(item, stat)
	}

	debugHeroHp("Maseki", myHero, stat)
}

func updateHeroStatSecond(store *genv.FStore) {
	myHero := store.Hero
	stat := &myHero.Stat

	stat[cms.HeroStatTypeMaxHp] = math.RoundToEven(
		stat[cms.HeroStatTypeMaxHp] * (1 + stat[cms.HeroStatTypeMaxHpRatio]) *
			(1 + stat[cms.HeroStatTypeFinalMaxHpRatio]))

	if gconf.HeroStatUpdateMode == cms.HeroStatUpdateModeMaxHpOnly {
		stat[cms.HeroStatTypeCombatPower] = stat[cms.HeroStatTypeMaxHp]
		debugHeroHp("Final", myHero, stat)
		return
	}

	stat[cms.HeroStatTypeMaxMp] = math.RoundToEven(
		stat[cms.HeroStatTypeMaxMp] * (1 + stat[cms.HeroStatTypeMaxMpRatio]))
	stat[cms.HeroStatTypeMagicAttackPower] = math.RoundToEven(
		stat[cms.HeroStatTypeMagicAttackPower] * (1 + stat[cms.HeroStatTypeMagicAttackPowerRatio]))
	stat[cms.HeroStatTypePhysicalAttackPower] = math.RoundToEven(
		stat[cms.HeroStatTypePhysicalAttackPower] * (1 + stat[cms.HeroStatTypePhysicalAttackPowerRatio]))
	stat[cms.HeroStatTypeAllAttackPower] = math.RoundToEven(
		stat[cms.HeroStatTypeAllAttackPower] * (1 + stat[cms.HeroStatTypeAllAttackPowerRatio]))
	stat[cms.HeroStatTypeMagicDefencePower] = math.RoundToEven(
		stat[cms.HeroStatTypeMagicDefencePower] * (1 + stat[cms.HeroStatTypeMagicDefencePowerRatio]))
	stat[cms.HeroStatTypePhysicalDefencePower] = math.RoundToEven(
		stat[cms.HeroStatTypePhysicalDefencePower] * (1 + stat[cms.HeroStatTypePhysicalDefencePowerRatio]))
	stat[cms.HeroStatTypeAllDefencePower] = math.RoundToEven(
		stat[cms.HeroStatTypeAllDefencePower] * (1 + stat[cms.HeroStatTypeAllDefencePowerRatio]))

	stat[cms.HeroStatTypeCombatPower] = stat[cms.HeroStatTypeMaxHp] + stat[cms.HeroStatTypeMaxMp] +
		stat[cms.HeroStatTypeMagicAttackPower] + stat[cms.HeroStatTypePhysicalAttackPower] +
		stat[cms.HeroStatTypeAllAttackPower] +
		stat[cms.HeroStatTypeMagicDefencePower] + stat[cms.HeroStatTypePhysicalDefencePower] +
		stat[cms.HeroStatTypeAllDefencePower]

	debugHeroHp("Final", myHero, stat)
}

func applyOwnedEquipStat(packNo cms.FEquipAttributePackNo, lv int, stat *cms.FHeroStat,
	onPanic func() string, onStat func(*cms.FHeroStatVal)) {

	lvStats, ok := cms.LvEquipStatMap[packNo]
	if !ok {
		panic(onPanic())
	}

	itemStat := lvStats[lv]
	for i := range itemStat.Owned {
		s := &itemStat.Owned[i]
		onStat(s)
		stat[s.Type] += s.Val
	}
}

func applyBoundMasekiStat(item *genv.FUniqueItem, stat *cms.FHeroStat) {
	opt := item.OptObj.(*co.FUniqueItemOptMs)
	if opt == nil {
		panic(fmt.Sprintf("item no %d id %d has no opt", item.GetRow().No, item.Id))
	}

	for _, s := range opt.Native {
		stat[s.StatType] += s.StatVal
	}
	for _, s := range opt.Bonus {
		stat[s.StatType] += s.StatVal
	}
	for _, s := range opt.Enchant {
		stat[s.StatType] += s.StatVal
	}
}

func debugHeroStat(_ *genv.FHero, msg string, keysAndValues ...interface{}) {
	if !gconf.HeroStatDebug {
		return
	}

	zapper.Debug(msg, keysAndValues...)
}

func debugHeroHp(msg string, _ *genv.FHero, stat *cms.FHeroStat, fields ...zapper.Field) {
	if !gconf.HeroStatDebug {
		return
	}

	zapper.GlobalLogger().Debug(msg, append(stat.HpLogFields(), fields...)...)
}
*/
