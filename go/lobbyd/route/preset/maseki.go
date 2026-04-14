package preset

/*
import (
	"errors"
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world"
	"fs1/lobbyd/world/witem"
	"fs1/lobbyd/world/wunlock"
	"fs1/proto/c2l"
	"fs1/proto/co"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

var gErrOutOfBoundsMasekiSlot = errors.New("out of bounds maseki slot index")
var gErrMasekiSlotMismatch = errors.New("maseki slot mismatch")
var gErrEmptyItemId = errors.New("empty item id")

func GetMaseki(s *session.FSession) (*genv.FMasekiPresets, error) {
	presets, err := wdb.GetMasekiPresets(s.UserId())
	if err != nil {
		return nil, err
	}

	myInven := s.Store().Inven // already checked in hero/status.go

	for i := range presets.Presets {
		entry := &presets.Presets[i]
		for j := range entry.Slots {
			itemId := entry.Slots[j]
			if itemId == cms.ItemIdInvalid {
				continue
			}
			item := myInven.MapByItemId[itemId]
			if item == nil {
				zapper.Warn("Maseki item not found", "AccountId",
					s.NumAccountId(), "UserId", s.NumUserId(),
					"Preset", i+1, "Slot", j+1)
				entry.Slots[j] = cms.ItemIdInvalid
				continue
			}
			if item.GetRow().ItemType != cms.ItemTypeMaseki {
				zapper.Warn("Maseki item type mismatch",
					"AccountId", s.NumAccountId(), "UserId", s.NumUserId(),
					"Preset", i+1, "Slot", j+1)
				entry.Slots[j] = cms.ItemIdInvalid
				continue
			}
			entry.Items[j] = item.ToUniqueItem()
		}
	}

	return presets, nil
}

func handleSetMasekiName(c *gin.Context) {
	packet := &c2l.FPresetSetMasekiName{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := validateSetMasekiName(c, packet)
	if s == nil {
		return
	}

	entry := &s.Store().User.MasekiPresets.Presets[packet.Preset]
	if err := wdb.SaveMasekiPresetName(s.UserId(), entry, packet.Name); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	entry.IsLoaded = true
	entry.Name = packet.Name

	world.SetHeroStatDirty(s, genv.UserStatFlagMaseki)

	rtutil.Log(c, zapper.Int("Preset", int(packet.Preset)), zapper.String("Name", packet.Name))

	out := &l2c.FPresetSetMasekiName{
		Preset: packet.Preset,
		Name:   packet.Name,
	}

	c.JSON(http.StatusOK, out)
}

func handleBindMaseki(c *gin.Context) {
	packet := &c2l.FPresetBindMaseki{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s, item := validateBindMaseki(c, packet)
	if s == nil {
		return
	}

	entry := &s.Store().User.MasekiPresets.Presets[packet.Preset]
	slot := int(packet.SlotIndex)
	if err := wdb.SaveMasekiPresetSlot(s.UserId(), entry, slot, packet.ItemId); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	entry.Slots[slot] = packet.ItemId
	entry.Items[slot] = item.ToUniqueItem()
	entry.IsLoaded = true

	world.SetHeroStatDirty(s, genv.UserStatFlagMaseki)

	rtutil.Log(c, zapper.Int("itemId", int(packet.ItemId)),
		zapper.Int("ItemNo", int(item.GetRow().No)),
		zapper.Int("Slot", slot+1))

	out := &l2c.FPresetBindMaseki{
		Preset:    packet.Preset,
		SlotIndex: packet.SlotIndex,
		ItemId:    packet.ItemId,
	}

	c.JSON(http.StatusOK, out)
}

func handleUnbindMaseki(c *gin.Context) {
	packet := &c2l.FPresetUnbindMaseki{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := validateUnbindMaseki(c, packet)
	if s == nil {
		return
	}

	entry := &s.Store().User.MasekiPresets.Presets[packet.Preset]
	slot := int(packet.SlotIndex)

	// for logging
	itemId := entry.Slots[slot]
	itemNo := cms.ItemNoInvalid
	if item := s.Store().Inven.MapByItemId[itemId]; item != nil {
		itemNo = item.GetRow().No
	}

	if err := wdb.SaveMasekiPresetSlot(s.UserId(), entry, slot, cms.ItemIdInvalid); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	entry.Slots[slot] = cms.ItemIdInvalid
	entry.Items[slot] = nil
	entry.IsLoaded = true

	world.SetHeroStatDirty(s, genv.UserStatFlagMaseki)

	rtutil.Log(c, zapper.Int("itemId", int(itemId)),
		zapper.Int("ItemNo", int(itemNo)),
		zapper.Int("Slot", slot+1))

	out := &l2c.FPresetUnbindMaseki{
		Preset:    packet.Preset,
		SlotIndex: packet.SlotIndex,
	}

	c.JSON(http.StatusOK, out)
}

func handleDecomposeMaseki(c *gin.Context) {
	packet := &c2l.FPresetDecomposeMaseki{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	if len(packet.ItemIds) == 0 {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, gErrEmptyItemId)
		return
	}

	s := validateMaInProgress(c)
	if s == nil {
		return
	}

	var removedAt []co.FMasekiPos
	var displayItems []co.FStackDropItem
	myPresets := s.Store().User.MasekiPresets.Presets[:]
	itemDiff := genv.NewItemDiff()

	for _, itemId := range packet.ItemIds {
		item := findMasekiToDecompose(s, itemId)
		if item == nil {
			continue
		}

		slot := int(item.GetRow().MasekiNoRow.Slot) - 1

		for i := range myPresets {
			entry := &myPresets[i]
			if entry.Slots[slot] == itemId {
				removedAt = append(removedAt, co.FMasekiPos{
					Preset:    entry.Preset,
					SlotIndex: int32(slot),
				})
			}
		}

		uitem := item.ToUniqueItem()

		witem.ConsumeUniqueItemToDiff(uitem, itemDiff)

		optionRow := cms.GetMasekiOptionByItemGrade(uitem.GetRow().ItemGrade)
		witem.IncItemGroupToDiff(s, &genv.FItem{
			Row:    optionRow.DecomposeItemNoRow,
			Amount: int(optionRow.DecomposeItemAmount),
		}, itemDiff)

		displayItems = append(displayItems, co.FStackDropItem{
			No:     optionRow.DecomposeItemNo,
			Amount: cms.FI64Id(optionRow.DecomposeItemAmount),
		})
	}

	if len(displayItems) == 0 {
		rtutil.JsonSerr(c, serr.CodeItemNotFound)
		return
	}

	if err := witem.ValidateDiff(c, s, itemDiff); err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}

	userId := s.UserId()

	if err := wdb.DecomposeMaseki(userId, itemDiff, removedAt); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	witem.ApplyToInventory(s, itemDiff)

	for _, pos := range removedAt {
		myPresets[pos.Preset].Slots[pos.SlotIndex] = cms.ItemIdInvalid
		myPresets[pos.Preset].Items[pos.SlotIndex] = nil
	}

	if len(removedAt) > 0 {
		world.SetHeroStatDirty(s, genv.UserStatFlagMaseki)
	}

	rtutil.Log(c, zapper.Int("Count", len(packet.ItemIds)), zapper.Int("RemovedSlots", len(removedAt)))

	out := &l2c.FPresetDecomposeMaseki{
		RemovedAt:      removedAt,
		DisplayResults: displayItems,
		ItemStatus:     witem.DiffToProtoStatus(s, itemDiff, s.Store().Inven),
	}

	c.JSON(http.StatusOK, out)
}

func validateSetMasekiName(c *gin.Context, packet *c2l.FPresetSetMasekiName) *session.FSession {
	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		rtutil.JsonSerr(c, serr.CodeInvalidState)
		return nil
	}

	if !cms.IsPresetInBounds(packet.Preset) {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, rtutil.GErrOutOfBoundsPreset)
		return nil
	}

	if !world.IsValidPresetName(packet.Name) {
		rtutil.JsonSerr(c, serr.CodeInvalidPresetNameLength)
		return nil
	}

	return s
}

func validateBindMaseki(c *gin.Context,
	packet *c2l.FPresetBindMaseki) (*session.FSession, genv.IItem) {

	s := validateMaInProgress(c)
	if s == nil {
		return nil, nil
	}

	if !cms.IsPresetInBounds(packet.Preset) {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, rtutil.GErrOutOfBoundsPreset)
		return nil, nil
	}

	if !isValidMasekiSlotIndex(packet.SlotIndex) {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, gErrOutOfBoundsMasekiSlot)
		return nil, nil
	}

	item := validateMasekiItem(c, s.Store().Inven, packet.ItemId)
	if item == nil {
		return nil, nil
	}

	if item.GetRow().MasekiNoRow.Slot != packet.SlotIndex+1 {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, gErrMasekiSlotMismatch)
		return nil, nil
	}

	return s, item
}

func validateUnbindMaseki(c *gin.Context, packet *c2l.FPresetUnbindMaseki) *session.FSession {
	s := validateMaInProgress(c)
	if s == nil {
		return nil
	}

	if !cms.IsPresetInBounds(packet.Preset) {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, rtutil.GErrOutOfBoundsPreset)
		return nil
	}

	if !isValidMasekiSlotIndex(packet.SlotIndex) {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, gErrOutOfBoundsMasekiSlot)
		return nil
	}

	entry := &s.Store().User.MasekiPresets.Presets[packet.Preset]
	if entry.Slots[packet.SlotIndex] == cms.ItemIdInvalid {
		rtutil.JsonSerr(c, serr.CodeAlreadyUnequipped)
		return nil
	}

	return s
}

func findMasekiToDecompose(s *session.FSession, itemId cms.FItemId) genv.IItem {
	myInven := s.Store().Inven
	item := myInven.MapByItemId[itemId]
	if item == nil {
		return nil
	}

	if item.GetRow().ItemType != cms.ItemTypeMaseki {
		return nil
	}

	opt := item.ToUniqueItem().OptObj.(*co.FUniqueItemOptMs)
	if opt.DecomposeLocked {
		return nil
	}

	return item
}

func validateMasekiPresetSlot(c *gin.Context, preset int32, slotIndex int32) *session.FSession {
	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		rtutil.JsonSerr(c, serr.CodeInvalidState)
		return nil
	}

	if !cms.IsPresetInBounds(preset) {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, rtutil.GErrOutOfBoundsPreset)
		return nil
	}

	if !isValidMasekiSlotIndex(slotIndex) {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, gErrOutOfBoundsMasekiSlot)
		return nil
	}

	return s
}

func isValidMasekiSlotIndex(slotIndex int32) bool {
	return slotIndex >= 0 && slotIndex < cms.MasekiSlotMax
}

func validateMasekiItem(c *gin.Context, myInven *genv.FInven, itemId cms.FItemId) genv.IItem {
	item := myInven.MapByItemId[itemId]
	if item == nil {
		rtutil.JsonSerr(c, serr.CodeItemNotFound)
		return nil
	}

	if item.GetRow().ItemType != cms.ItemTypeMaseki {
		rtutil.JsonSerrWithError(c, serr.CodeItemNotFound, rtutil.GErrNotMaseki)
		return nil
	}

	return item
}

func validateMaInProgress(c *gin.Context) *session.FSession {
	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return nil
	}

	if !wunlock.IsMasekiBindUnlocked(s.Store()) {
		rtutil.JsonSerr(c, serr.CodeUnlockFirst)
		return nil
	}

	return s
}
*/
