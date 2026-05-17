package wdb

// https://github.com/go-sql-driver/mysql?tab=readme-ov-file
// http://go-database-sql.org

import (
	"context"
	"errors"
	"fs1/common/dbe"
	"fs1/common/zapper"
	"fs1/lobbyd/gconf"
)

var gDbe *dbe.FEnv

// Init 은 lobbyd 의 gconf.WdbConfig 로 연결. lobbyd binary 전용.
func Init() error {
	return InitWithConfig(&gconf.WdbConfig)
}

// InitWithConfig 는 caller 가 직접 dbe.FConfig 를 제공하는 형태 — realmd 같이
// lobbyd/gconf 의존성 없이 wdb 패키지의 함수만 재사용하려는 binary 가 사용.
// 이 함수가 호출되면 wdb 의 gDbe 가 그 config 로 연결되고, 동일 process 내의
// 모든 wdb 함수가 즉시 사용 가능.
//
// double-init 보호: gDbe 가 이미 설정돼 있으면 에러 반환. 두 번째 호출이 첫
// 번째의 *sql.DB 연결 풀을 leak 시키는 footgun 방지. test 환경에서 같은 wdb
// 패키지를 두 번 Init 하려는 경우 명시적 Cleanup 후 재Init 필요.
func InitWithConfig(cfg *dbe.FConfig) error {
	if gDbe != nil {
		return errors.New("wdb.InitWithConfig: already initialized; call Cleanup first")
	}
	var err error
	if gDbe, err = dbe.New(cfg); err != nil {
		return err
	}
	zapper.Debug("World database connected")

	/*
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
	*/

	return nil
}

func Cleanup() {
	if gDbe == nil {
		return
	}
	gDbe.Cleanup()
	gDbe = nil // double-init guard 가 다시 init 허용하도록 reset
	zapper.Debug("World database closed")
}

func GetDbe() *dbe.FEnv {
	return gDbe
}

// Ping verifies the DB connection with a trivial `SELECT 1`. ctx 가 cancel /
// deadline 되면 query 도 중단 — caller 가 timeout 강제 (realmd /readyz 의 500ms).
// 없으면 driver default timeout (수 초) 까지 stall 가능.
func Ping(ctx context.Context) error {
	if gDbe == nil {
		return errors.New("wdb: not initialized")
	}
	var n int
	if err := gDbe.QueryRowContext(ctx, "SELECT 1").Scan(&n); err != nil {
		return err
	}
	return nil
}

/*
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
