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

	"github.com/iancoleman/strcase"
)

type FCpSubTypeToSave struct {
	UserId    cms.FUserId
	Entry     *genv.FCpEntry
	SubType   cms.ECpSubType
	SubPreset int32
}

type FCpContentToSave struct {
	UserId     cms.FUserId
	Content    cms.ECpContent
	ShouldFill bool
	Entry      *genv.FCpEntry
	SubPresets [len(GCpSubTypesToFill)]int32
	// if ShouldFill is false, combat_presets table is not updated, ignoring SubPresets
	// fill means that the default SubPreset(0) is updated with the value of previous combat preset
}

var GCpSubTypesToFill = [...]cms.ECpSubType{
	cms.CpSubTypeGirlWeaponLook,
	cms.CpSubTypeGirlAcc,
	cms.CpSubTypeLordWeaponLook,
	cms.CpSubTypeLordAcc,
	cms.CpSubTypeCostume,
}

var gCpSubTypeFields = [cms.CpSubTypeMax]string{}
var gQueryGetCp string
var gQueryUpdateCpOnChangeContent string

var gQueryGetMasekiPresets string
var gQueryUpdateMasekiPresetSlot [cms.MasekiSlotMax]string
var gQueryInsertMasekiPresetSlot [cms.MasekiSlotMax]string

func GetCombatPreset(userId cms.FUserId) (*genv.FCombatPreset, error) {
	rows, err := gDbe.Query(gQueryGetCp, userId)
	if err != nil {
		return nil, err
	}
	defer rows.Close()

	myCp := genv.NewCombatPreset()

	var preset int32
	var name string
	var sub [cms.CpSubTypeMax]int32
	dests := make([]interface{}, 0, len(sub)+2)
	dests = append(dests, &preset, &name)
	for i := 0; i < len(sub); i++ {
		dests = append(dests, &sub[i])
	}

	for rows.Next() {
		err := rows.Scan(dests...)
		if err != nil {
			return nil, err
		}

		entry := &myCp.Entries[preset]
		entry.Name = name
		copy(entry.SubPresets, sub[:])
		entry.IsLoaded = true
	}

	return myCp, rows.Err()
}

func CreateDefaultCpEntry(userId cms.FUserId, entry *genv.FCpEntry) error {
	batch := gDbe.NewImmedate()

	createCpEntryBatch(userId, entry, batch)

	return batch.End()
}

func SaveCpSubType(save *FCpSubTypeToSave) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	saveCpSubTypeBatch(save, batch)
	return batch.End()
}

func SaveCpName(userId cms.FUserId, entry *genv.FCpEntry, name string) error {
	const query string = `
		UPDATE combat_presets SET name = ?, updated_dt = CURRENT_TIMESTAMP()
		WHERE user_id = ? AND preset = ?
	`

	if entry.IsLoaded {
		return gDbe.ModifySingle(query, name, userId, entry.Preset)
	}

	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	createCpEntryBatch(userId, entry, batch)
	batch.ModifySingle(query, name, userId, entry.Preset)

	return batch.End()
}

func ChangeCpContent(save *FCpContentToSave) error {
	if !save.ShouldFill {
		batch := gDbe.NewImmedate()
		updateHeroCpContentBatch(save.UserId, save.Content, save.Entry.Preset, batch)
		return batch.End()
	}

	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	updateHeroCpContentBatch(save.UserId, save.Content, save.Entry.Preset, batch)

	if !save.Entry.IsLoaded {
		createCpEntryBatch(save.UserId, save.Entry, batch)
	}

	args := make([]interface{}, 0, len(save.SubPresets)+2)
	for _, subPreset := range save.SubPresets {
		args = append(args, subPreset)
	}
	args = append(args, save.UserId, save.Entry.Preset)

	batch.ModifySingle(gQueryUpdateCpOnChangeContent, args...)
	return batch.End()
}

func GetMasekiPresets(userId cms.FUserId) (*genv.FMasekiPresets, error) {
	rows, err := gDbe.Query(gQueryGetMasekiPresets, userId)
	if err != nil {
		return nil, err
	}
	defer rows.Close()

	myPresets := genv.NewMasekiPresets()

	var preset int32
	var name string
	var slots [cms.MasekiSlotMax]cms.FItemId
	dests := make([]interface{}, 0, len(slots)+2)
	dests = append(dests, &preset, &name)
	for i := 0; i < len(slots); i++ {
		dests = append(dests, &slots[i])
	}

	for rows.Next() {
		err := rows.Scan(dests...)
		if err != nil {
			return nil, err
		}

		entry := &myPresets.Presets[preset]
		entry.Name = name
		copy(entry.Slots, slots[:])
		entry.IsLoaded = true
	}

	return myPresets, rows.Err()
}

func SaveMasekiPresetSlot(userId cms.FUserId, entry *genv.FMasekiPresetEntry,
	slot int, itemId cms.FItemId) error {

	if entry.IsLoaded {
		return gDbe.ModifySingle(gQueryUpdateMasekiPresetSlot[slot], itemId, userId, entry.Preset)
	} else {
		return gDbe.ModifySingle(gQueryInsertMasekiPresetSlot[slot], userId, entry.Preset, itemId)
	}
}

func SaveMasekiPresetName(userId cms.FUserId, entry *genv.FMasekiPresetEntry,
	name string) error {

	const query string = `
		UPDATE maseki_presets SET name = ?, updated_dt = CURRENT_TIMESTAMP()
		WHERE user_id = ? AND preset = ?
	`

	if entry.IsLoaded {
		return gDbe.ModifySingle(query, name, userId, entry.Preset)
	}

	const query2 string = `
		INSERT INTO maseki_presets(user_id, preset, name)
		VALUES (?, ?, ?)
	`

	return gDbe.ModifySingle(query2, userId, entry.Preset, name)
}

func DecomposeMaseki(userId cms.FUserId, itemDiff *genv.FItemDiff,
	removedAt []co.FMasekiPos) error {

	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	saveInventoryBatch(userId, itemDiff, batch)

	for _, pos := range removedAt {
		batch.ModifySingle(gQueryUpdateMasekiPresetSlot[pos.SlotIndex], cms.ItemIdInvalid,
			userId, pos.Preset)
	}

	return batch.End()
}

func UpdateCpSubType(save *FCpSubTypeToSave) error {
	const query string = `
		UPDATE combat_presets SET %s = ?, updated_dt = CURRENT_TIMESTAMP()
		WHERE user_id = ? AND preset = ?
	`

	field := gCpSubTypeFields[save.SubType]
	return gDbe.ModifySingle(fmt.Sprintf(query, field), save.SubPreset, save.UserId, save.Entry.Preset)
}

func saveCpSubTypeBatch(save *FCpSubTypeToSave, batch dbe.IBatch) {
	if !save.Entry.IsLoaded {
		createCpEntryBatch(save.UserId, save.Entry, batch)
	}

	updateCpSubTypeBatch(save, batch)
}

func createCpEntryBatch(userId cms.FUserId, entry *genv.FCpEntry, batch dbe.IBatch) {
	const query string = `
		INSERT INTO combat_presets(user_id, preset, girl_weapon_look, lord_weapon_look)
		VALUES (?, ?, ?, ?)
	`

	look0 := entry.SubPresets[cms.CpSubTypeGirlWeaponLook]
	look1 := entry.SubPresets[cms.CpSubTypeLordWeaponLook]
	batch.ModifySingle(query, userId, entry.Preset, look0, look1)
}

func updateCpSubTypeBatch(save *FCpSubTypeToSave, batch dbe.IBatch) {
	const query string = `
		UPDATE combat_presets SET %s = ?, updated_dt = CURRENT_TIMESTAMP()
		WHERE user_id = ? AND preset = ?
	`

	field := gCpSubTypeFields[save.SubType]
	batch.ModifySingle(fmt.Sprintf(query, field), save.SubPreset, save.UserId, save.Entry.Preset)
}

func initPresetQueries() {
	for i := 0; i < int(cms.CpSubTypeMax); i++ {
		gCpSubTypeFields[i] = strcase.ToSnake(cms.ECpSubType(i).String())
	}

	const queryGetCpFmt string = `
		SELECT preset, name, %s
		FROM combat_presets WHERE user_id = ? ORDER BY preset
	`

	fields := strings.Join(gCpSubTypeFields[:], ", ")
	gQueryGetCp = fmt.Sprintf(queryGetCpFmt, fields)

	subTypeFieldsToFill := make([]string, 0, len(GCpSubTypesToFill))
	for _, subType := range GCpSubTypesToFill {
		subTypeFieldsToFill = append(subTypeFieldsToFill, gCpSubTypeFields[subType])
	}

	const queryUpdateCpOnChangeContentFmt string = `
		UPDATE combat_presets SET %s, updated_dt = CURRENT_TIMESTAMP()
		WHERE user_id = ? AND preset = ?
	`

	pairs := strings.Join(subTypeFieldsToFill, " = ?, ") + " = ?"
	gQueryUpdateCpOnChangeContent = fmt.Sprintf(queryUpdateCpOnChangeContentFmt, pairs)

	initMasekiPresetQueries()
}

func initMasekiPresetQueries() {
	presetSlotParts := []string{}
	presetUpdateSlotParts := []string{}
	for i := 0; i < int(cms.MasekiSlotMax); i++ {
		presetSlotParts = append(presetSlotParts, fmt.Sprintf("slot_%d", i))
		presetUpdateSlotParts = append(presetUpdateSlotParts, fmt.Sprintf("slot_%d = ?", i))
	}

	const queryGetMasekiPresetsFmt string = `
		SELECT preset, name, %s FROM maseki_presets WHERE user_id = ? ORDER BY preset
	`

	gQueryGetMasekiPresets = fmt.Sprintf(queryGetMasekiPresetsFmt,
		strings.Join(presetSlotParts, ", "))

	const queryUpdateMasekiPresetSlotFmt string = `
		UPDATE maseki_presets SET slot_%d = ?, updated_dt = CURRENT_TIMESTAMP()
		WHERE user_id = ? AND preset = ?
	`
	const queryInsertMasekiPresetSlotFmt string = `
		INSERT INTO maseki_presets(user_id, preset, slot_%d)
		VALUES (?, ?, ?)
	`

	for i := 0; i < len(gQueryUpdateMasekiPresetSlot); i++ {
		gQueryUpdateMasekiPresetSlot[i] = fmt.Sprintf(queryUpdateMasekiPresetSlotFmt, i)
		gQueryInsertMasekiPresetSlot[i] = fmt.Sprintf(queryInsertMasekiPresetSlotFmt, i)
	}
}
*/
