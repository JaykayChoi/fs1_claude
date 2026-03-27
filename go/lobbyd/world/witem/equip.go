package witem

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"database/sql"
	"errors"
	"fs1/cms"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/wdb"
)

func Clear(equip *genv.FEquip, slot cms.EEquipSlotType) {
	equipSlot := equip.EquipSlot[slot]

	equipSlot.EffectNo = cms.EquipNoInvalid
	equipSlot.LookNo = cms.EquipNoInvalid

	equipSlot.EffectRow = nil
	equipSlot.LookRow = nil
}

func ClearLook(equip *genv.FEquip, slotType cms.EEquipSlotType) {
	equipSlot := equip.EquipSlot[slotType]
	equipSlot.LookNo = cms.EquipNoInvalid
	equipSlot.LookRow = nil
}

func GetEquip(userId cms.FUserId) (*genv.FEquip, error) {
	equipNos := [cms.EquipSlotTypeMax]cms.FEquipNo{}

	err := wdb.GetEquip(userId, &equipNos)
	if err != nil && !errors.Is(err, sql.ErrNoRows) {
		return nil, err
	}

	return genv.ToEquip(&equipNos), nil
}
*/
