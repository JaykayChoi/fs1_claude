package item

/*
import (
	"errors"
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

var gErrInvalidSlotType = errors.New("invalid slot type")
var gErrUnknownEquip = errors.New("unknown equip")
var gErrInvalidEquip = errors.New("invalid equip")
var gErrNoEquipItem = errors.New("no equip item")
var gErrLordCustomError = errors.New("costume equip slot of lord must be empty")
var gErrAccEffectLookMismatch = errors.New("accessory slot must have same effect and look value")

func handleSetEquip(c *gin.Context) {
	packet := &c2l.FEquipSet{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := validateEquipInProgress(c)
	if s == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidState)
		return
	}

	myHero := s.Store().User
	myEquip := myHero.Equip
	myInven := s.Store().Inven
	slotType := packet.SlotType

	// check validity of parameter
	if !cms.IsValidEquipSlotType(int32(slotType)) {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, gErrInvalidSlotType)
		return
	}

	if cms.IsWeaponEquipSlot(slotType) || cms.IsArmorEquipSlot(slotType) {
		// effect, look 둘다 항상 존재함
		if packet.Change.EffectNo == cms.EquipNoInvalid || packet.Change.LookNo == cms.EquipNoInvalid {
			rtutil.JsonSerr(c, serr.CodeInvalidParam)
			return
		}
	} else if cms.IsAccessoryEquipSlot(slotType) {
		// effect, look 둘다 항상 존재함
		if packet.Change.EffectNo == cms.EquipNoInvalid || packet.Change.LookNo == cms.EquipNoInvalid {
			rtutil.JsonSerr(c, serr.CodeInvalidParam)
			return
		}
		// 악세서리는 effect와 look이 같아야 한다.
		if packet.Change.LookNo != packet.Change.EffectNo {
			rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, gErrAccEffectLookMismatch)
			return
		}
	} else {
		if packet.Change.EffectNo == cms.EquipNoInvalid && packet.Change.LookNo == cms.EquipNoInvalid {
			rtutil.JsonSerr(c, serr.CodeInvalidParam)
			return
		}
	}

	// combat preset
	var dbCp *wdb.FCpSubTypeToSave
	cpSub := world.NewInvalidCpSub()
	// equips table
	dbEquipNo := cms.EquipNoInvalid

	// effect 슬롯
	if packet.Change.EffectNo != cms.EquipNoInvalid {
		effectRow := cms.Equip[packet.Change.EffectNo]
		if effectRow == nil {
			rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, gErrUnknownEquip)
			return
		}
		if !isValidEquipType(effectRow, slotType) {
			rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, gErrInvalidEquip)
			return
		}
		if _, ok := myInven.MapByEquipNo[effectRow.No]; !ok {
			rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, gErrNoEquipItem)
			return
		}

		// 의상과 장신구는 effect가 combat preset에 저장된다.
		// 나머지 무기, 마왕기, 방어구는 effect가 equips 테이블에 저장된다.
		if cms.IsCostumeEquipSlot(slotType) || cms.IsAccessoryEquipSlot(slotType) {
			cpSub.Preset = s.Store().User.CpContents[cms.CpContentAdv]
			cpSub.SubType = cms.EquipSlotTypeToCpSubType(slotType)
			cpSub.SubPreset = int32(packet.Change.EffectNo)
			dbCp = world.PrepareDbCpSubTypeByContent(s, cms.CpContentAdv, cpSub.SubType, cpSub.SubPreset)
		} else {
			if myEquip.EquipSlot[slotType].EffectNo != packet.Change.EffectNo {
				dbEquipNo = packet.Change.EffectNo
			}
		}
	}

	// look 슬롯
	if packet.Change.LookNo != cms.EquipNoInvalid {
		lookRow := cms.Equip[packet.Change.LookNo]
		if lookRow == nil {
			rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, gErrUnknownEquip)
			return
		}
		if !isValidEquipType(lookRow, slotType) {
			rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, gErrInvalidEquip)
			return
		}
		if _, ok := myInven.MapByEquipNo[lookRow.No]; !ok {
			rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, gErrNoEquipItem)
			return
		}

		// 방어구와 장신구는 look이 없으므로 처리하지 않는다.
		// 의상은 look이 equip 테이블에 저장된다.
		// 무기와 마왕기는 look이 combat preset에 저장된다.
		if cms.IsCostumeEquipSlot(slotType) {
			if myEquip.EquipSlot[slotType].LookNo != packet.Change.LookNo {
				dbEquipNo = packet.Change.LookNo
			}
		} else if !cms.IsArmorEquipSlot(slotType) && !cms.IsAccessoryEquipSlot(slotType) {
			cpSub.Preset = s.Store().User.CpContents[cms.CpContentAdv]
			cpSub.SubType = cms.EquipSlotTypeToCpSubType(slotType)
			cpSub.SubPreset = int32(packet.Change.LookNo)
			dbCp = world.PrepareDbCpSubTypeByContent(s, cms.CpContentAdv, cpSub.SubType, cpSub.SubPreset)
		}
	}

	// packet.Change.EffectNo와 LookNo가 모두 Invalid인 경우
	if dbEquipNo.IsInvalid() && dbCp == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidParamIgnored)
		return
	}

	if err := wdb.SetEquip(s.UserId(), int32(slotType), dbEquipNo, dbCp); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	equipSlot := genv.ToEquipSlot(&packet.Change)

	myEquip.EquipSlot[slotType] = equipSlot
	if dbCp != nil {
		world.ApplyCpSubType(s, dbCp)
	}
	if packet.Change.EffectNo != cms.EquipNoInvalid {
		world.SetHeroStatDirty(s, genv.UserStatFlagEquip)
	}

	rtutil.Log(c,
		zapper.String("SlotType", slotType.String()),
		zapper.Int("EffectNo", int(packet.Change.EffectNo)),
		zapper.Int("LookNo", int(packet.Change.LookNo)),
		myHero.CombatPowerLogField(),
	)

	out := &l2c.FEquipSet{
		SlotType: packet.SlotType,
		Change:   packet.Change,
		CpSub:    cpSub,
	}

	c.JSON(http.StatusOK, out)
}

func isValidEquipType(row *cms.FEquipRow, slotType cms.EEquipSlotType) bool {
	if cms.IsCostumeEquipSlot(slotType) {
		return row.EquipPackNoRow.Slot == cms.EquipSlotTypeCostumeM || row.EquipPackNoRow.Slot == cms.EquipSlotTypeCostumeP
	} else if cms.IsAccessoryEquipSlot(slotType) {
		return row.EquipPackNoRow.Slot == cms.EquipSlotTypeAccM || row.EquipPackNoRow.Slot == cms.EquipSlotTypeAccP
	}
	return row.EquipPackNoRow.Slot == slotType
}
*/
