package wdb

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fmt"
	"fs1/cms"
	"fs1/common/dbe"
	"fs1/lobbyd/genv"
	"strings"
)

const EquipMaxSlotInDBSchema = 9

var getEquipQuery string
var upsertEquipQuery string

func GetEquip(userId cms.FUserId, equip *[cms.EquipSlotTypeMax]cms.FEquipNo) error {
	// Prepare a slice of empty interfaces for Scan
	args := make([]interface{}, EquipMaxSlotInDBSchema)
	for i := 0; i < EquipMaxSlotInDBSchema; i++ {
		args[i] = &equip[i]
	}

	// Execute the query
	err := gDbe.QueryRow(getEquipQuery, userId).Scan(args...)
	if err != nil {
		return err
	}

	return nil
}

func SetEquip(userId cms.FUserId, slot int32, equipNo cms.FEquipNo, cpSubType *FCpSubTypeToSave) error {
	query := fmt.Sprintf("UPDATE equips SET slot_%d = ? WHERE user_id = ?", slot)

	if cpSubType == nil && equipNo != cms.EquipNoInvalid {
		return gDbe.ModifySingle(query, equipNo, userId)
	}
	if cpSubType != nil && equipNo == cms.EquipNoInvalid {
		return SaveCpSubType(cpSubType)
	}

	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	batch.ModifySingle(query, equipNo, userId)
	saveCpSubTypeBatch(cpSubType, batch)

	return batch.End()
}

// 전투 설정과 연결되지 않은(equips 테이블에만 저장) 장비를 해제할 수 있음
func UnsetEquip(userId cms.FUserId, slot int32) error {
	query := fmt.Sprintf("UPDATE equips SET slot_%d = 0 WHERE user_id = ?", slot)

	return gDbe.ModifySingle(query, userId)
}

func CreateEquipItem(userId cms.FUserId, diff *genv.FItemDiff, equipNos *[cms.EquipSlotTypeMax]cms.FEquipNo) error {
	if diff.OkCount == 0 {
		return nil
	}

	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	saveInventoryBatch(userId, diff, batch)
	CreateEquipBatch(userId, equipNos, batch)

	return batch.End()
}

func CreateEquip(userId cms.FUserId, equipNos *[cms.EquipSlotTypeMax]cms.FEquipNo) error {
	args := make([]interface{}, EquipMaxSlotInDBSchema+1)
	args[0] = userId
	for i := 0; i < EquipMaxSlotInDBSchema; i++ {
		args[1+i] = int32(equipNos[i])
	}

	return gDbe.ModifySingle(upsertEquipQuery, args...)
}

func CreateEquipBatch(userId cms.FUserId, equipNos *[cms.EquipSlotTypeMax]cms.FEquipNo,
	batch dbe.IBatch) {

	args := make([]interface{}, EquipMaxSlotInDBSchema+1)
	args[0] = userId
	for i := 0; i < EquipMaxSlotInDBSchema; i++ {
		args[1+i] = int32(equipNos[i])
	}

	batch.ModifySingle(upsertEquipQuery, args...)
}

func initEquipQueries() {
	const baseGetQuery = "SELECT %s FROM equips WHERE user_id = ?"
	const baseUpsertQuery = "INSERT INTO equips %s ON DUPLICATE KEY UPDATE %s"

	getEquipColumns := func() string {
		var colParts []string
		for i := 0; i < EquipMaxSlotInDBSchema; i++ {
			colParts = append(colParts, fmt.Sprintf("slot_%d", i))
		}
		return strings.Join(colParts, ", ")
	}()

	insertEquipColumns := func() string {
		// 컬럼 이름 생성
		targetStr := fmt.Sprintf("user_id, %s", getEquipColumns)

		// 플레이스홀더 생성
		placeHolders := make([]string, 0, EquipMaxSlotInDBSchema+1)
		for i := 0; i < EquipMaxSlotInDBSchema+1; i++ { // user_id 포함
			placeHolders = append(placeHolders, "?")
		}

		// 플레이스홀더를 문자열로 결합
		valueStr := strings.Join(placeHolders, ", ")

		// 최종 문자열 생성
		return fmt.Sprintf("(%s) VALUES (%s)", targetStr, valueStr)
	}()

	updateEquipColumns := func() string {
		var colParts []string
		for i := 0; i < EquipMaxSlotInDBSchema; i++ {
			colParts = append(colParts, fmt.Sprintf("slot_%d = VALUES(slot_%d)", i, i))
		}
		return strings.Join(colParts, ", ")
	}()

	getEquipQuery = fmt.Sprintf(baseGetQuery, getEquipColumns)
	upsertEquipQuery = fmt.Sprintf(baseUpsertQuery, insertEquipColumns, updateEquipColumns)
}
*/
