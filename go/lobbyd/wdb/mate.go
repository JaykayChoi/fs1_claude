package wdb

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"database/sql"
	"errors"
	"fmt"
	"fs1/cms"
	"fs1/common/dbe"
	"fs1/lobbyd/genv"
	"fs1/proto/co"
	"strings"
	"time"
)

const MateSlotMaxInDBSchema = 2
const MateSkillSlotMaxInDBSchema = 5

var gQueryGetMatePresets string
var gQueryUpdateMatePresetSlots string
var gQueryInsertMatePresetSlots string
var gQueryGetMates string
var gQueryUpdateMateSkillSlot [cms.MateSkillSlotMax]string
var gQueryInsertMateSkillSlot [cms.MateSkillSlotMax]string
var gQueryMoveMateSkillSlot [cms.MateSkillSlotMax][cms.MateSkillSlotMax]string
var gQueryUpdateMateGearLvSlot [cms.MateGearSlotTypeMax]string
var gQueryInsertMateGearLvSlot [cms.MateGearSlotTypeMax]string
var gQueryResetMateGearAll string

func GetMateReg(userId cms.FUserId) (*genv.FMateReg, error) {
	const query string = `
		SELECT lv, duel_lv FROM mate_commons WHERE user_id = ?
	`

	var lv, duelLv int
	err := gDbe.QueryRow(query, userId).Scan(&lv, &duelLv)
	if err != nil {
		if !errors.Is(err, sql.ErrNoRows) {
			return nil, err
		}
		err = gDbe.ModifySingle(`INSERT INTO mate_commons(user_id) VALUES (?)`, userId)
		if err != nil {
			return nil, err
		}
		lv = 1
		duelLv = 1
	}

	adv, err := GetMateAdv(userId)
	if err != nil {
		if !errors.Is(err, sql.ErrNoRows) {
			return nil, err
		}
		err = CreateMateAdv(userId)
		if err != nil {
			return nil, err
		}
		adv = genv.NewMateAdv()
		adv.DropDailyLimit = genv.NewMateAdvDropDailyLimit()
	}

	rows, err := gDbe.Query(gQueryGetMatePresets, userId)
	if err != nil {
		return nil, err
	}
	defer rows.Close()

	myMateReg := genv.NewMateReg()

	myMateReg.LvRow, err = cms.GetMateLv(lv)
	if err != nil {
		return nil, err
	}

	if duelLv < 1 || duelLv > len(cms.DuelAcademyArr) {
		return nil, fmt.Errorf("invalid duel level %d", duelLv)
	}

	myMateReg.DuelLv = duelLv

	myMateReg.Adv = adv

	var preset int32
	var name string
	var flag int8
	var slots [cms.MateSlotMax * 2]cms.FMateNo
	dests := make([]interface{}, 0, len(slots)+3)
	dests = append(dests, &preset, &name, &flag)
	for i := 0; i < len(slots); i++ {
		dests = append(dests, &slots[i])
	}

	for rows.Next() {
		err := rows.Scan(dests...)
		if err != nil {
			return nil, err
		}

		entry := &myMateReg.Presets[preset]
		entry.Name = name
		entry.Flag = flag
		copy(entry.GirlSlots, slots[:cms.MateSlotMax])
		copy(entry.LordSlots, slots[cms.MateSlotMax:])
		entry.IsLoaded = true
	}

	return myMateReg, rows.Err()
}

func LoadMates(userId cms.FUserId, mates genv.FMateItemMap) error {
	rows, err := gDbe.Query(gQueryGetMates, userId)
	if err != nil {
		return err
	}
	defer rows.Close()

	var mateNo cms.FMateNo
	var wearingCos cms.FMateCosNo
	var unlockedCoss uint32
	var placement int32
	var spCoolSec int32
	var skillSlots [cms.MateSkillSlotMax]cms.FMateSkillNo
	var gearLvSlots [cms.MateGearSlotTypeMax]int32

	dests := make([]interface{}, 0, len(skillSlots)+len(gearLvSlots)+5)
	dests = append(dests, &mateNo, &wearingCos, &unlockedCoss, &placement, &spCoolSec)
	for i := 0; i < len(skillSlots); i++ {
		dests = append(dests, &skillSlots[i])
	}
	for i := 0; i < len(gearLvSlots); i++ {
		dests = append(dests, &gearLvSlots[i])
	}

	for rows.Next() {
		err := rows.Scan(dests...)
		if err != nil {
			return err
		}

		myMate := mates[mateNo]
		if myMate == nil {
			return fmt.Errorf("mate not found: %d", mateNo)
		}

		cosRows := myMate.Item.Row.MateNoRow.MateCosPackNoRow.MateCosNoRows
		for _, cosRow := range cosRows {
			// read 1 bit each from state
			isUnlocked := (unlockedCoss & 0x1) > 0
			if isUnlocked {
				myMate.UnlockedCoss = append(myMate.UnlockedCoss, cosRow.No)
			}
			unlockedCoss >>= 1
		}

		myMate.WearingCos = wearingCos
		myMate.Placement = placement
		myMate.SpCoolSec = spCoolSec
		copy(myMate.SkillSlots, skillSlots[:])
		copy(myMate.GearLvSlots[:], gearLvSlots[:])

		myMate.IsLoaded = true
	}

	return rows.Err()
}

func SaveMatePresetName(userId cms.FUserId, entry *genv.FMatePresetEntry, name string) error {
	const query string = `
		UPDATE mate_presets SET name = ?, updated_dt = CURRENT_TIMESTAMP()
		WHERE user_id = ? AND preset = ?
	`

	if entry.IsLoaded {
		return gDbe.ModifySingle(query, name, userId, entry.Preset)
	}

	const query2 string = `
		INSERT INTO mate_presets(user_id, preset, name, flag)
		VALUES (?, ?, ?, ?)
	`

	return gDbe.ModifySingle(query2, userId, entry.Preset, name, entry.Flag)
}

func SaveMatePresetFlag(userId cms.FUserId, entry *genv.FMatePresetEntry, flag int8) error {
	const query string = `
		UPDATE mate_presets SET flag = ?, updated_dt = CURRENT_TIMESTAMP()
		WHERE user_id = ? AND preset = ?
	`

	if entry.IsLoaded {
		return gDbe.ModifySingle(query, flag, userId, entry.Preset)
	}

	const query2 string = `
		INSERT INTO mate_presets(user_id, preset, flag)
		VALUES (?, ?, ?)
	`

	return gDbe.ModifySingle(query2, userId, entry.Preset, flag)
}

func SaveMatePresetSlots(userId cms.FUserId, entry *genv.FMatePresetEntry,
	girlSlots, lordSlots []cms.FMateNo) error {

	if entry.IsLoaded {
		return gDbe.ModifySingle(gQueryUpdateMatePresetSlots,
			girlSlots[0], girlSlots[1],
			lordSlots[0], lordSlots[1],
			userId, entry.Preset)
	}

	return gDbe.ModifySingle(gQueryInsertMatePresetSlots, userId, entry.Preset, entry.Flag,
		girlSlots[0], girlSlots[1],
		lordSlots[0], lordSlots[1])
}

func WearCos(userId cms.FUserId, mate *genv.FMate, cosNo cms.FMateCosNo) error {
	const query string = `
		UPDATE mates SET wearing_cos = ?, updated_dt = CURRENT_TIMESTAMP()
		WHERE user_id = ? AND mate_no = ?
	`

	if mate.IsLoaded {
		return gDbe.ModifySingle(query, cosNo, userId, mate.No)
	}

	const query2 string = `
		INSERT INTO mates(user_id, mate_no, wearing_cos)
		VALUES (?, ?, ?)
	`

	return gDbe.ModifySingle(query2, userId, mate.No, cosNo)
}

func BuyCos(userId cms.FUserId, itemDiff *genv.FItemDiff,
	mate *genv.FMate, cosRow *cms.FMateCosRow) error {

	const query string = `
		UPDATE mates SET unlocked_coss = unlocked_coss | ?, wearing_cos = ?,
			updated_dt = CURRENT_TIMESTAMP()
		WHERE user_id = ? AND mate_no = ?
	`

	const query2 string = `
		INSERT INTO mates(user_id, mate_no, unlocked_coss, wearing_cos)
		VALUES (?, ?, ?, ?)
	`

	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	saveInventoryBatch(userId, itemDiff, batch)

	if mate.IsLoaded {
		batch.ModifySingle(query, 1<<cosRow.IndexInPack, cosRow.No, userId, mate.No)
	} else {
		gDbe.ModifySingle(query2, userId, mate.No, 1<<cosRow.IndexInPack, cosRow.No)
	}

	return batch.End()
}

func SetMateSpCoolSec(userId cms.FUserId, mate *genv.FMate, spCoolSec int32) error {
	const query string = `
		UPDATE mates SET sp_cool_sec = ?, updated_dt = CURRENT_TIMESTAMP()
		WHERE user_id = ? AND mate_no = ?
	`

	if mate.IsLoaded {
		return gDbe.ModifySingle(query, spCoolSec, userId, mate.No)
	}

	const query2 string = `
		INSERT INTO mates(user_id, mate_no, sp_cool_sec, wearing_cos)
		VALUES (?, ?, ?, ?)
	`

	return gDbe.ModifySingle(query2, userId, mate.No, spCoolSec, mate.WearingCos)
}

func SetMatePlacement(userId cms.FUserId, mate *genv.FMate, placement int32) error {
	const query string = `
		UPDATE mates SET placement = ?, updated_dt = CURRENT_TIMESTAMP()
		WHERE user_id = ? AND mate_no = ?
	`

	if mate.IsLoaded {
		return gDbe.ModifySingle(query, placement, userId, mate.No)
	}

	const query2 string = `
		INSERT INTO mates(user_id, mate_no, placement, wearing_cos)
		VALUES (?, ?, ?, ?)
	`

	return gDbe.ModifySingle(query2, userId, mate.No, placement, mate.WearingCos)
}

func SetMateSkillSlot(userId cms.FUserId, mate *genv.FMate,
	slot int32, skillNo cms.FMateSkillNo) error {

	if mate.IsLoaded {
		return gDbe.ModifySingle(gQueryUpdateMateSkillSlot[slot], skillNo, userId, mate.No)
	}

	return gDbe.ModifySingle(gQueryInsertMateSkillSlot[slot], userId,
		mate.No, skillNo, mate.WearingCos)
}

func UnsetMateSkillSlot(userId cms.FUserId, mate *genv.FMate, slot int32) error {
	if mate.IsLoaded {
		return gDbe.ModifySingle(gQueryUpdateMateSkillSlot[slot], cms.MateSkillNoInvalid,
			userId, mate.No)
	}

	return gDbe.ModifySingle(gQueryInsertMateSkillSlot[slot], userId, mate.No,
		cms.MateSkillNoInvalid, mate.WearingCos)
}

func MoveMateSkillSlot(userId cms.FUserId, mate *genv.FMate,
	fromSlot, toSlot int32) error {

	skillNo := mate.SkillSlots[fromSlot]
	if !mate.IsLoaded {
		return fmt.Errorf("mate is not loaded from db while moving skill slot: mate %d", mate.No)
	}

	return gDbe.ModifySingle(gQueryMoveMateSkillSlot[toSlot][fromSlot], skillNo, userId, mate.No)
}

func EnchantMateGear(userId cms.FUserId, mate *genv.FMate, slotType cms.EMateGearSlotType, lv int32,
	itemDiff *genv.FItemDiff) error {

	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	saveInventoryBatch(userId, itemDiff, batch)

	if mate.IsLoaded {
		batch.ModifySingle(gQueryUpdateMateGearLvSlot[slotType], lv, userId, mate.No)
	} else {
		batch.ModifySingle(gQueryInsertMateGearLvSlot[slotType], userId, mate.No, lv, mate.WearingCos)
	}

	return batch.End()
}

func ResetMateGearAll(userId cms.FUserId, itemDiff *genv.FItemDiff) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	saveInventoryBatch(userId, itemDiff, batch)

	batch.Modify(gQueryResetMateGearAll, userId)

	return batch.End()
}

func LoadMateDgCampingRecoveryInfo(userId cms.FUserId) (genv.FDgCampingRecoveryInfos, error) {
	ret := make(genv.FDgCampingRecoveryInfos)

	const query string = `
		SELECT mate_no, dg_camp_started_dt, dg_camp_finished_dt FROM mates WHERE user_id = ?
	`

	rows, err := gDbe.Query(query, userId)
	if err != nil {
		return nil, err
	}
	defer rows.Close()

	for rows.Next() {
		var mateNo cms.FMateNo
		var st, ft sql.NullTime
		recoveryInfo := &genv.FCampingRecoveryInfo{}

		err := rows.Scan(&mateNo, &st, &ft)
		if err != nil {
			return nil, err
		}

		if !st.Valid {
			if ft.Valid {
				return nil, fmt.Errorf("FinishedTime is not null while StartedTime is null.")
			}
			continue
		}

		recoveryInfo.StartedTime = st.Time

		if ft.Valid {
			recoveryInfo.FinishedTime = ft.Time
		} else {
			recoveryInfo.FinishedTime = time.Time{}
		}

		ret[mateNo] = recoveryInfo
	}

	return ret, nil
}

func SaveMateCommon(userId cms.FUserId, lv, duelLv int,
	itemDiff *genv.FItemDiff, trackDiff *genv.FTrackDiff) error {

	const query string = `
		UPDATE mate_commons SET lv = ?, duel_lv = ?, updated_dt = CURRENT_TIMESTAMP()
		WHERE user_id = ?
	`

	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	saveInventoryBatch(userId, itemDiff, batch)

	batch.ModifySingle(query, lv, duelLv, userId)

	saveTrackDiffBatch(userId, trackDiff, batch)

	return batch.End()
}

func updateMateDgCampingStartedTimeBatch(userId cms.FUserId, mate *genv.FMate,
	batch dbe.IBatch) {

	const query string = `
		UPDATE mates SET dg_camp_started_dt = CURRENT_TIMESTAMP(), updated_dt = CURRENT_TIMESTAMP()
		WHERE user_id = ? AND mate_no = ?
	`

	if mate.IsLoaded {
		batch.ModifySingle(query, userId, mate.No)
		return
	}

	const query2 string = `
		INSERT INTO mates(user_id, mate_no, wearing_cos, dg_camp_started_dt)
		VALUES (?, ?, ?, CURRENT_TIMESTAMP())
	`

	batch.ModifySingle(query2, userId, mate.No, mate.WearingCos)
}

func updateMateDgCampingFinishedTimeBatch(userId cms.FUserId, mate *genv.FMate,
	batch dbe.IBatch) {

	const query string = `
		UPDATE mates SET dg_camp_finished_dt = CURRENT_TIMESTAMP(), updated_dt = CURRENT_TIMESTAMP()
		WHERE user_id = ? AND mate_no = ?
	`

	if mate.IsLoaded {
		batch.ModifySingle(query, userId, mate.No)
		return
	}

	const query2 string = `
		INSERT INTO mates(user_id, mate_no, wearing_cos, dg_camp_finished_dt)
		VALUES (?, ?, ?, CURRENT_TIMESTAMP())
	`

	batch.ModifySingle(query2, userId, mate.No, mate.WearingCos)
}

func initMateQueries() {
	presetSlotParts := []string{}
	presetUpdateSlotParts := []string{}
	for i := 0; i < int(cms.MateSlotMax); i++ {
		presetSlotParts = append(presetSlotParts, fmt.Sprintf("girl_slot_%d", i))
		presetUpdateSlotParts = append(presetUpdateSlotParts, fmt.Sprintf("girl_slot_%d = ?", i))
	}
	for i := 0; i < int(cms.MateSlotMax); i++ {
		presetSlotParts = append(presetSlotParts, fmt.Sprintf("lord_slot_%d", i))
		presetUpdateSlotParts = append(presetUpdateSlotParts, fmt.Sprintf("lord_slot_%d = ?", i))
	}

	const queryGetMatePresetsFmt string = `
		SELECT preset, name, flag, %s FROM mate_presets WHERE user_id = ? ORDER BY preset
	`
	gQueryGetMatePresets = fmt.Sprintf(queryGetMatePresetsFmt, strings.Join(presetSlotParts, ", "))

	const queryUpdateMateSlotsFmt string = `
		UPDATE mate_presets SET %s, updated_dt = CURRENT_TIMESTAMP()
		WHERE user_id = ? AND preset = ?
	`
	gQueryUpdateMatePresetSlots = fmt.Sprintf(queryUpdateMateSlotsFmt,
		strings.Join(presetUpdateSlotParts, ", "))

	const queryInsertMateSlotsFmt string = `
		INSERT INTO mate_presets(user_id, preset, flag, %s) VALUES (?, ?, ? %s)
	`
	gQueryInsertMatePresetSlots = fmt.Sprintf(queryInsertMateSlotsFmt,
		strings.Join(presetSlotParts, ", "),
		strings.Repeat(", ?", len(presetSlotParts)))

	matesSkillSlotParts := []string{}
	for i := 0; i < MateSkillSlotMaxInDBSchema; i++ {
		matesSkillSlotParts = append(matesSkillSlotParts, fmt.Sprintf("skill_slot_%d", i))
	}

	matesGearSlotParts := []string{}
	for i := range cms.MateGearSlotTypeMax {
		matesGearSlotParts = append(matesGearSlotParts, fmt.Sprintf("gear_lv_slot_%d", i))
	}

	const queryGetMatesFmt string = `
		SELECT mate_no, wearing_cos, unlocked_coss, placement, sp_cool_sec, %s, %s
		FROM mates WHERE user_id = ?
	`
	gQueryGetMates = fmt.Sprintf(queryGetMatesFmt, strings.Join(matesSkillSlotParts, ", "),
		strings.Join(matesGearSlotParts, ", "))

	const queryUpdateMateSkillSlotFmt string = `
		UPDATE mates SET skill_slot_%d = ?, updated_dt = CURRENT_TIMESTAMP()
		WHERE user_id = ? AND mate_no = ?
	`
	const queryInsertMateSkillSlotFmt string = `
		INSERT INTO mates(user_id, mate_no, skill_slot_%d, wearing_cos)
		VALUES (?, ?, ?, ?)
	`
	const queryMoveMateSkillSlotFmt string = `
		UPDATE mates SET skill_slot_%d = ?, skill_slot_%d = 0, updated_dt = CURRENT_TIMESTAMP()
		WHERE user_id = ? AND mate_no = ?
	`

	for i := 0; i < len(gQueryUpdateMateSkillSlot); i++ {
		gQueryUpdateMateSkillSlot[i] = fmt.Sprintf(queryUpdateMateSkillSlotFmt, i)
		gQueryInsertMateSkillSlot[i] = fmt.Sprintf(queryInsertMateSkillSlotFmt, i)
		for j := 0; j < len(gQueryMoveMateSkillSlot[i]); j++ {
			// i: to slot, j: from slot
			gQueryMoveMateSkillSlot[i][j] = fmt.Sprintf(queryMoveMateSkillSlotFmt, i, j)
		}
	}

	const queryUpdateMateGearLvSlotFmt string = `
		UPDATE mates SET gear_lv_slot_%d = ?, updated_dt = CURRENT_TIMESTAMP()
		WHERE user_id = ? AND mate_no = ?
	`
	const queryInsertMateGearLvSlotFmt string = `
		INSERT INTO mates(user_id, mate_no, gear_lv_slot_%d, wearing_cos)
		VALUES (?, ?, ?, ?)
	`

	for i := 0; i < len(gQueryUpdateMateGearLvSlot); i++ {
		gQueryUpdateMateGearLvSlot[i] = fmt.Sprintf(queryUpdateMateGearLvSlotFmt, i)
		gQueryInsertMateGearLvSlot[i] = fmt.Sprintf(queryInsertMateGearLvSlotFmt, i)
	}

	const queryResetMateGearAll string = `
		UPDATE mates SET %s, updated_dt = CURRENT_TIMESTAMP() WHERE user_id = ?
	`

	resetGearSlots := []string{}
	for i := 0; i < int(cms.MateGearSlotTypeMax); i++ {
		resetGearSlots = append(resetGearSlots, fmt.Sprintf("gear_lv_slot_%d = 1", i))
	}

	gQueryResetMateGearAll = fmt.Sprintf(queryResetMateGearAll, strings.Join(resetGearSlots, ", "))
}

func loadMatesToLookup(userId cms.FUserId, mates []co.FViewMate) error {
	rows, err := gDbe.Query(gQueryGetMates, userId)
	if err != nil {
		return err
	}
	defer rows.Close()

	var mateNo cms.FMateNo
	var wearingCos cms.FMateCosNo
	var unlockedCoss uint32
	var placement int32
	var spCoolSec int32
	var skillSlots [cms.MateSkillSlotMax]cms.FMateSkillNo
	var gearLvSlots [cms.MateGearSlotTypeMax]int32

	dests := make([]interface{}, 0, len(skillSlots)+len(gearLvSlots)+5)
	dests = append(dests, &mateNo, &wearingCos, &unlockedCoss, &placement, &spCoolSec)
	for i := 0; i < len(skillSlots); i++ {
		dests = append(dests, &skillSlots[i])
	}
	for i := 0; i < len(gearLvSlots); i++ {
		dests = append(dests, &gearLvSlots[i])
	}

	for rows.Next() {
		err := rows.Scan(dests...)
		if err != nil {
			return err
		}

		mateRow := cms.Mate[mateNo]
		if mateRow == nil {
			continue
		}

		var myMate *co.FViewMate
		for i := range mates {
			if mates[i].Item.No == mateRow.MateItemNo {
				myMate = &mates[i]
				break
			}
		}

		if myMate == nil {
			continue
		}

		myMate.WearingCos = wearingCos
		copy(myMate.SkillSlots, skillSlots[:])
		copy(myMate.GearLvSlots[:], gearLvSlots[:])
	}

	return rows.Err()
}
*/
