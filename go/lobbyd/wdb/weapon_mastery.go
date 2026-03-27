package wdb

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fmt"
	"fs1/cms"
	"fs1/common/dbe"
	"fs1/lobbyd/genv"
	"fs1/proto/co"
	"strings"
)

const WeaponMasteryMaxTypeInDBSchema = 2

// 기획적으로 P slot과 M slot의 갯수가 다를 수 있다고 한다.
var WeaponMasteryMaxSlotInDBSchema = [WeaponMasteryMaxTypeInDBSchema]int{5, 5}

var getWeaponMasteryQuery string
var resetWeaponMasteryQuery [WeaponMasteryMaxTypeInDBSchema]string
var masteryColumnCnt int

func GetWeaponMastery(userId cms.FUserId) (*genv.FWeaponMastery, error) {
	weaponMastery := genv.NewWeaponMastery()

	// Prepare a slice of empty interfaces for Scan
	args := make([]interface{}, masteryColumnCnt)
	pointers := make([]*co.FWeaponMasterySlot, 0, masteryColumnCnt)

	index := 0
	for j := 0; j < WeaponMasteryMaxTypeInDBSchema; j++ {
		masteryType := cms.EWeaponMasteryType(j)
		for i := 1; i <= WeaponMasteryMaxSlotInDBSchema[j]; i++ {
			val := weaponMastery[masteryType][int32(i)]
			pointers = append(pointers, val)

			args[index] = &val.Step
			index++
			args[index] = &val.Lv
			index++
			args[index] = &val.PaidInstallment
			index++
		}
	}

	// Execute the query
	err := gDbe.QueryRow(getWeaponMasteryQuery, userId).Scan(args...)
	if err != nil {
		return nil, fmt.Errorf("failed to get weapon mastery: %w", err)
	}
	return weaponMastery, nil
}

func CreateWeaponMastery(userId cms.FUserId) error {
	const insertQuery = "INSERT INTO weapon_masteries (user_id) VALUES (?)"
	return gDbe.ModifySingle(insertQuery, userId)
}

func EnchantWeaponMastery(userId cms.FUserId, weaponMasteryType cms.EWeaponMasteryType, masterySlot int,
	step int32, lv int32, paidInstallment int32, diff *genv.FItemDiff, trackDiff *genv.FTrackDiff) error {

	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	saveInventoryBatch(userId, diff, batch)
	UpdateWeaponMasteryBatch(userId, weaponMasteryType, masterySlot, step, lv, paidInstallment, batch)
	saveTrackDiffBatch(userId, trackDiff, batch)

	return batch.End()
}

func ResetWeaponMastery(userId cms.FUserId, wmType cms.EWeaponMasteryType, diff *genv.FItemDiff) error {

	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	saveInventoryBatch(userId, diff, batch)

	if wmType < WeaponMasteryMaxTypeInDBSchema {
		resetQuery := resetWeaponMasteryQuery[wmType]
		batch.ModifySingle(resetQuery, userId)
	}

	return batch.End()
}

func UpdateWeaponMasteryBatch(userId cms.FUserId, weaponMasteryType cms.EWeaponMasteryType,
	masterySlot int, step int32, lv int32, paidInstallment int32, batch dbe.IBatch) {

	prefix := getWeaponMasteryDBFieldPrefix(weaponMasteryType, masterySlot)
	query := fmt.Sprintf("UPDATE weapon_masteries SET %s_step = ?, %s_lv = ?, %s_paid = ? WHERE user_id = ?", prefix, prefix, prefix)

	batch.ModifySingle(query, step, lv, paidInstallment, userId)
}

func initWeaponMasteryQueries() {
	initWeaponMasteryGetQueries()
	initWeaponMasteryResetQueries()
}

func initWeaponMasteryGetQueries() {
	const baseGetQuery = "SELECT %s FROM weapon_masteries WHERE user_id = ?"

	getWeaponMasteryColumns := func() string {
		var colParts []string
		for j := 0; j < WeaponMasteryMaxTypeInDBSchema; j++ {
			for i := 1; i <= WeaponMasteryMaxSlotInDBSchema[j]; i++ {
				masteryType := cms.EWeaponMasteryType(j)
				prefix := getWeaponMasteryDBFieldPrefix(masteryType, i)
				colParts = append(colParts,
					fmt.Sprintf("%s_step", prefix),
					fmt.Sprintf("%s_lv", prefix),
					fmt.Sprintf("%s_paid", prefix))
			}
		}
		return strings.Join(colParts, ", ")
	}()

	masteryColumnCnt = 0
	for j := 0; j < WeaponMasteryMaxTypeInDBSchema; j++ {
		for i := 1; i <= WeaponMasteryMaxSlotInDBSchema[j]; i++ {
			masteryColumnCnt += 3
		}
	}

	getWeaponMasteryQuery = fmt.Sprintf(baseGetQuery, getWeaponMasteryColumns)
}

func initWeaponMasteryResetQueries() {
	const baseResetQuery = "UPDATE weapon_masteries SET %s WHERE user_id = ?"

	resetWeaponMasteryColumnsM := func() string {
		var colParts []string
		masteryType := cms.WeaponMasteryTypeMagic
		for i := 1; i <= WeaponMasteryMaxSlotInDBSchema[masteryType]; i++ {
			prefix := getWeaponMasteryDBFieldPrefix(masteryType, i)
			colParts = append(colParts,
				fmt.Sprintf("%s_step = 0", prefix),
				fmt.Sprintf("%s_lv = 1", prefix),
				fmt.Sprintf("%s_paid = 0", prefix))
		}
		return strings.Join(colParts, ", ")
	}()
	resetWeaponMasteryColumnsP := func() string {
		var colParts []string
		masteryType := cms.WeaponMasteryTypePhysical
		for i := 1; i <= WeaponMasteryMaxSlotInDBSchema[masteryType]; i++ {
			prefix := getWeaponMasteryDBFieldPrefix(masteryType, i)
			colParts = append(colParts,
				fmt.Sprintf("%s_step = 0", prefix),
				fmt.Sprintf("%s_lv = 1", prefix),
				fmt.Sprintf("%s_paid = 0", prefix))
		}
		return strings.Join(colParts, ", ")
	}()

	resetWeaponMasteryQuery[cms.WeaponMasteryTypeMagic] = fmt.Sprintf(baseResetQuery, resetWeaponMasteryColumnsM)
	resetWeaponMasteryQuery[cms.WeaponMasteryTypePhysical] = fmt.Sprintf(baseResetQuery, resetWeaponMasteryColumnsP)
}

func getWeaponMasteryDBFieldPrefix(masteryType cms.EWeaponMasteryType, masterySlot int) string {
	switch masteryType {
	case cms.WeaponMasteryTypeMagic:
		return fmt.Sprintf("m%d", masterySlot)
	case cms.WeaponMasteryTypePhysical:
		return fmt.Sprintf("p%d", masterySlot)
	default:
		return ""
	}
}
*/
