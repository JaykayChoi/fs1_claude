package preset

/*
import (
	"fmt"
	"fs1/cms"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

func Route(secure *gin.RouterGroup) {
	secure.POST("/preset/setCpSubType", handleSetCpSubType)
	secure.POST("/preset/setCpContent", handleSetCpContent)
	secure.POST("/preset/setCpName", handleSetCpName)
	secure.POST("/preset/setMasekiName", handleSetMasekiName)
	secure.POST("/preset/bindMaseki", handleBindMaseki)
	secure.POST("/preset/unbindMaseki", handleUnbindMaseki)
	secure.POST("/preset/decomposeMaseki", handleDecomposeMaseki)
}

func GetCombat(s *session.FSession) (*genv.FCombatPreset, error) {
	myCp, err := wdb.GetCombatPreset(s.UserId())
	if err != nil {
		return nil, err
	}

	// always start after creating preset 0
	first := &myCp.Entries[0]
	if first.IsLoaded {
		return myCp, nil
	}

	first.SubPresets[cms.CpSubTypeGirlWeaponLook] = int32(world.MagicDefaultEquip.No)
	first.SubPresets[cms.CpSubTypeLordWeaponLook] = int32(world.PhysicalDefaultEquip.No)

	if err = wdb.CreateDefaultCpEntry(s.UserId(), first); err != nil {
		return nil, err
	}

	first.IsLoaded = true
	return myCp, nil
}

func handleSetCpSubType(c *gin.Context) {
	packet := &c2l.FPresetSetCpSubType{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	preset := packet.Sub.Preset
	if !cms.IsPresetInBounds(preset) {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, rtutil.GErrOutOfBoundsPreset)
		return
	}
	sub := &packet.Sub
	if !isValidSubPreset(s, sub.SubType, sub.SubPreset) {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam,
			fmt.Errorf("invalid sub: %v %d", sub.SubType, sub.SubPreset))
		return
	}

	dbCp := world.PrepareDbCpSubTypeByPreset(s, preset, sub.SubType, sub.SubPreset)
	if err := wdb.SaveCpSubType(dbCp); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}
	world.ApplyCpSubType(s, dbCp)

	out := &l2c.FPresetSetCpSubType{
		Sub: packet.Sub,
	}

	c.JSON(http.StatusOK, out)
}

func handleSetCpContent(c *gin.Context) {
	packet := &c2l.FPresetSetCpContent{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	myHero := s.Store().Hero

	ctype := packet.Content.ContentType
	preset := packet.Content.Preset
	if !cms.IsPresetInBounds(preset) {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, rtutil.GErrOutOfBoundsPreset)
		return
	}
	if !cms.IsValidCpContent(int32(ctype)) {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, rtutil.GErrInvalidCpContent)
		return
	}

	curEntry := myHero.GetCpEntryByContent(ctype)
	if curEntry.Preset == preset {
		rtutil.JsonSerr(c, serr.CodeAlreadySelected)
		return
	}

	dbContent := world.PrepareDbCpContent(s, ctype, preset)

	if err := wdb.ChangeCpContent(dbContent); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	myHero.CpContents[ctype] = preset
	if dbContent.ShouldFill {
		dbContent.Entry.IsLoaded = true
		for i, subType := range wdb.GCpSubTypesToFill {
			dbContent.Entry.SubPresets[subType] = dbContent.SubPresets[i]
		}
	}

	world.SetHeroStatDirty(s, genv.HeroStatFlagCp)

	if ctype == cms.CpContentAdv {
		world.ApplyCpToEquip(dbContent.Entry, s.Store().Hero.Equip)
	}

	out := &l2c.FPresetSetCpContent{
		Content:      packet.Content,
		CombatPreset: dbContent.Entry.FCombatPreset,
	}

	c.JSON(http.StatusOK, out)
}

func handleSetCpName(c *gin.Context) {
	packet := &c2l.FPresetSetCpName{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	myHero := s.Store().Hero

	preset := packet.Preset
	if !cms.IsPresetInBounds(preset) {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, rtutil.GErrOutOfBoundsPreset)
		return
	}

	if !world.IsValidPresetName(packet.Name) {
		rtutil.JsonSerr(c, serr.CodeInvalidPresetNameLength)
		return
	}

	entry := myHero.GetCpEntry(preset)
	if err := wdb.SaveCpName(s.UserId(), entry, packet.Name); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	entry.IsLoaded = true
	entry.Name = packet.Name

	world.SetHeroStatDirty(s, genv.HeroStatFlagCp)

	out := &l2c.FPresetSetCpName{
		Preset: preset,
		Name:   packet.Name,
	}

	c.JSON(http.StatusOK, out)
}

func isValidSubPreset(s *session.FSession, subType cms.ECpSubType, preset int32) bool {
	switch subType {
	case cms.CpSubTypeGirlTalent:
		return cms.IsPresetInBounds(preset)
	case cms.CpSubTypeGirlSkill:
		return isValidGirlSkillPreset(preset)
	case cms.CpSubTypeGirlWeaponLook:
		return isValidGirlWeapon(s.Store().Inven, cms.FEquipNo(preset))
	case cms.CpSubTypeGirlAcc:
		return isValidGirlAcc(s.Store().Inven, cms.FEquipNo(preset))
	case cms.CpSubTypeGirlMaseki:
		return cms.IsPresetInBounds(preset)
	case cms.CpSubTypeGirlLumi:
		return cms.IsPresetInBounds(preset)
	case cms.CpSubTypeLordTalent:
		return cms.IsPresetInBounds(preset)
	case cms.CpSubTypeLordSkill:
		return isValidLordSkillPreset(preset)
	case cms.CpSubTypeLordWeaponLook:
		return isValidLordWeapon(s.Store().Inven, cms.FEquipNo(preset))
	case cms.CpSubTypeLordAcc:
		return isValidLordAcc(s.Store().Inven, cms.FEquipNo(preset))
	case cms.CpSubTypeLordMaseki:
		return cms.IsPresetInBounds(preset)
	case cms.CpSubTypeLordLumi:
		return cms.IsPresetInBounds(preset)
	case cms.CpSubTypeCostume:
		return isValidCostume(s.Store().Inven, cms.FEquipNo(preset))
	case cms.CpSubTypeMate:
		return cms.IsPresetInBounds(preset)
	default:
		return false
	}
}

func isValidGirlSkillPreset(preset int32) bool {
	return preset >= 0 && preset < cms.PresetMax
}

func isValidLordSkillPreset(preset int32) bool {
	return preset >= cms.PresetLordOffset && preset < cms.PresetLordOffset+cms.PresetMax
}

func isValidGirlWeapon(myInven *genv.FInven, no cms.FEquipNo) bool {
	item, ok := myInven.MapByEquipNo[no]
	if !ok {
		return false
	}
	return item.Row.EquipNoRow.EquipPackNoRow.Slot == cms.EquipSlotTypeWeaponM
}

func isValidGirlAcc(myInven *genv.FInven, no cms.FEquipNo) bool {
	item, ok := myInven.MapByEquipNo[no]
	if !ok {
		return false
	}
	return item.Row.EquipNoRow.EquipPackNoRow.Slot == cms.EquipSlotTypeAccM
}

func isValidLordWeapon(myInven *genv.FInven, no cms.FEquipNo) bool {
	item, ok := myInven.MapByEquipNo[no]
	if !ok {
		return false
	}
	return item.Row.EquipNoRow.EquipPackNoRow.Slot == cms.EquipSlotTypeWeaponP
}

func isValidLordAcc(myInven *genv.FInven, no cms.FEquipNo) bool {
	item, ok := myInven.MapByEquipNo[no]
	if !ok {
		return false
	}
	return item.Row.EquipNoRow.EquipPackNoRow.Slot == cms.EquipSlotTypeAccP
}

func isValidCostume(myInven *genv.FInven, no cms.FEquipNo) bool {
	item, ok := myInven.MapByEquipNo[no]
	if !ok {
		return false
	}

	return item.Row.EquipNoRow.EquipPackNoRow.Slot == cms.EquipSlotTypeCostumeM ||
		item.Row.EquipNoRow.EquipPackNoRow.Slot == cms.EquipSlotTypeCostumeP
}
*/
