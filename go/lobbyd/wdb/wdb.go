package wdb

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
// https://github.com/go-sql-driver/mysql?tab=readme-ov-file
// http://go-database-sql.org

import (
	"fmt"
	"fs1/cms"
	"fs1/common/dbe"
	"fs1/common/zapper"
	"fs1/lobbyd/gconf"
)

var gDbe *dbe.FEnv

func Init() error {
	var err error
	if gDbe, err = dbe.New(&gconf.WdbConfig); err != nil {
		return err
	}
	zapper.Debug("World database connected")

	if cms.TalentBaseStatCnt != 5 || cms.TalentRandStatCnt != 5 {
		return fmt.Errorf("check talent option count")
	}

	if cms.EquipSlotTypeMax != EquipMaxSlotInDBSchema {
		return fmt.Errorf("equips DB schema mismatches with cms.EquipSlotTypeMax.")
	}

	if cms.WeaponMasteryTypeMax != WeaponMasteryMaxTypeInDBSchema {
		return fmt.Errorf("weapon mastery type mismatches with table DB schema.")
	}
	for i := 0; i < int(cms.WeaponMasteryTypeMax); i++ {
		wmType := cms.EWeaponMasteryType(i)
		if cms.GetWeaponMasteryMaxSlots(wmType) != WeaponMasteryMaxSlotInDBSchema[i] {
			return fmt.Errorf("weapon mastery %s size mismatches with DB schema", wmType.String())
		}
	}

	if cms.SkillSlotMax != SkillSlotMaxInDBSchema {
		return fmt.Errorf("skill_slots table DB schema mismatches with cms.SkillSlotMax")
	}

	if cms.PresetMax != TalentPresetMaxInDBSchema {
		return fmt.Errorf("talent_preset_names table DB schema mismatches with cms.TalentPresetMax")
	}

	if cms.MateSlotMax != MateSlotMaxInDBSchema {
		return fmt.Errorf("mates table DB schema mismatches with cms.MateSlotMax")
	}

	if cms.MateSkillSlotMax != MateSkillSlotMaxInDBSchema {
		return fmt.Errorf("mate_skill_slots table DB schema mismatches with cms.MateSkillSlotMax")
	}

	initQueries()

	zapper.Info("Moving deleted mails")

	if err := MoveDeletedMails(); err != nil {
		err := fmt.Errorf("Moving deleted mails failed: %w", err)
		return err
	}

	zapper.Info("Removing old item tickets and items to linked to them")

	if err := RemoveOldItemTicketsAndItems(); err != nil {
		err := fmt.Errorf("Removing old item tickets and items failed: %w", err)
		return err
	}

	return nil
}

func Cleanup() {
	gDbe.Cleanup()
	zapper.Debug("World database closed")
}

func GetDbe() *dbe.FEnv {
	return gDbe
}

func initQueries() {
	initEquipQueries()
	initHeroQueries()
	initTalentPresetQueries()
	initWeaponMasteryQueries()
	initSkillQueries()
	initJobQueries()
	initSocialQueries()
	initPresetQueries()
	initMateQueries()
	initDgShelterQueries()
	initHuntTrainingQueries()
}
*/
