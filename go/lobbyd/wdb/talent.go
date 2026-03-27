package wdb

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"database/sql"
	"encoding/json"
	"errors"
	"fmt"
	"fs1/cms"
	"fs1/common/dbe"
	"fs1/common/timeop"
	"fs1/lobbyd/genv"
	"fs1/proto/co"
	"strings"
)

const TalentPresetMaxInDBSchema = 10

var gQueryGetTalentPreset string
var gQueryGetTalentPresetToLookup string

type FTalentToConfirm struct {
	UserId    cms.FUserId
	Talent    *co.FTalent
	Seed      []byte
	ItemDiff  *genv.FItemDiff
	TrackDiff *genv.FTrackDiff
}

func DarkLevelUp(userId cms.FUserId, darkLv int32, paidInstallment int32, diff *genv.FItemDiff) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	saveInventoryBatch(userId, diff, batch)
	updateHeroDarkLvBatch(userId, darkLv, paidInstallment, batch)

	return batch.End()
}

func UpdateHeroDarkLv(userId cms.FUserId, darkLv int32, paidInstallment int32) error {
	batch := gDbe.NewImmedate()

	updateHeroDarkLvBatch(userId, darkLv, paidInstallment, batch)

	return batch.End()
}

func UpdateTalentRngSeedBatch(userId cms.FUserId, seed []byte, batch dbe.IBatch) {
	const query string = `
	UPDATE heroes SET talent_rng_seed = ?
	WHERE user_id = ?
	`
	batch.ModifySingle(query, seed, userId)
}

func ConfirmTalentCreation(talent *FTalentToConfirm) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	saveInventoryBatch(talent.UserId, talent.ItemDiff, batch)

	// heroes table
	UpdateTalentRngSeedBatch(talent.UserId, talent.Seed, batch)

	// job, festival, pass table
	saveTrackDiffBatch(talent.UserId, talent.TrackDiff, batch)

	if talent.Talent != nil {
		UpsertTalentBatch(talent.UserId, talent.Talent, batch)
	}

	return batch.End()
}

func UpsertTalent(userId cms.FUserId, talent *co.FTalent) error {
	if talent.Slot < 0 || talent.Slot >= cms.TalentSlotMax {
		return nil
	}

	batch := gDbe.NewImmedate()

	UpsertTalentBatch(userId, talent, batch)

	return batch.End()
}

func UpsertTalentBatch(userId cms.FUserId, talent *co.FTalent, batch dbe.IBatch) {
	dbTalent := newFTalentToUpsert(talent)
	curTime := timeop.UnixSecNow()

	field_names := []string{"user_id", "preset", "slot", "talent_no", "grade", "level"}
	// Stat field names
	for i := 0; i < len(dbTalent.Base); i++ {
		field_names = append(field_names, "base_type_"+fmt.Sprint(i), "base_val_"+fmt.Sprint(i))
	}
	for i := 0; i < len(dbTalent.Rand); i++ {
		field_names = append(field_names, "rand_type_"+fmt.Sprint(i), "rand_val_"+fmt.Sprint(i))
	}
	// Set field names
	field_names = append(field_names, "updated_dt")
	builder := dbe.NewInsUpdBuilder("talents", field_names)

	values := make([]interface{}, 0)
	values = append(values, userId, dbTalent.Preset, dbTalent.Slot, dbTalent.No, dbTalent.Grade, dbTalent.Level)
	for i := 0; i < len(dbTalent.Base); i++ {
		values = append(values, dbTalent.Base[i].StatType, dbTalent.Base[i].StatVal)
	}
	for i := 0; i < len(dbTalent.Rand); i++ {
		values = append(values, dbTalent.Rand[i].StatType, dbTalent.Rand[i].StatVal)
	}
	values = append(values, curTime)

	// Set field values
	builder.AddValues(values...)

	builder.AddUpdate("preset = VALUES(preset)")
	builder.AddUpdate("slot = VALUES(slot)")
	builder.AddUpdate("talent_no = VALUES(talent_no)")
	builder.AddUpdate("grade = VALUES(grade)")
	builder.AddUpdate("level = VALUES(level)")
	for i := 0; i < len(dbTalent.Base); i++ {
		builder.AddUpdate("base_type_" + fmt.Sprint(i) + " = VALUES(base_type_" + fmt.Sprint(i) + ")")
		builder.AddUpdate("base_val_" + fmt.Sprint(i) + " = VALUES(base_val_" + fmt.Sprint(i) + ")")
	}
	for i := 0; i < len(dbTalent.Rand); i++ {
		builder.AddUpdate("rand_type_" + fmt.Sprint(i) + " = VALUES(rand_type_" + fmt.Sprint(i) + ")")
		builder.AddUpdate("rand_val_" + fmt.Sprint(i) + " = VALUES(rand_val_" + fmt.Sprint(i) + ")")
	}
	builder.AddUpdate("updated_dt = VALUES(updated_dt)")

	query, vals := builder.Build()
	batch.ModifyN(builder.RowCount(), query, vals...)
}

func GetTalentPresetInfo(userId cms.FUserId) (*genv.FTalentPresetInfo, error) {
	talentPresetInfo := genv.NewTalentPresetInfo()

	err := getTalentPresets(userId, talentPresetInfo)
	if err != nil && !errors.Is(err, sql.ErrNoRows) {
		return nil, err
	}

	if talentPresetInfo.AutoCfgs == nil {
		talentPresetInfo.AutoCfgs = genv.NewFTalentAutoCfgEx()
	}

	err = getTalents(userId, talentPresetInfo.TalentPresets)
	if err != nil && !errors.Is(err, sql.ErrNoRows) {
		return nil, err
	}

	return talentPresetInfo, nil
}

func UpsertTalentPresetName(userId cms.FUserId, preset int32, name string) error {
	baseQuery := `
		INSERT INTO talent_presets (user_id, name_%d)
		values (?, ?)
		ON DUPLICATE KEY UPDATE
		name_%d = VALUES(name_%d), updated_dt = CURRENT_TIMESTAMP()
	`
	query := fmt.Sprintf(baseQuery, preset, preset, preset)
	return gDbe.ModifyN(1, query, userId, name)
}

func UpsertTalentAutoCfg(userId cms.FUserId, grade cms.ETalentGradeType, batchCnt int32, cfg co.FTalentAutoCfgProperty) error {
	baseQuery := `
		INSERT INTO talent_presets (user_id, cfg_grade, cfg_batch, cfg_%d)
		values (?, ?, ?, ?)
		ON DUPLICATE KEY UPDATE
		cfg_grade = VALUES(cfg_grade), cfg_batch = VALUES(cfg_batch), cfg_%d = VALUES(cfg_%d), updated_dt = CURRENT_TIMESTAMP()
	`
	propertyJson, err := json.Marshal(cfg)
	if err != nil {
		return err
	}
	query := fmt.Sprintf(baseQuery, cfg.Preset, cfg.Preset, cfg.Preset)
	return gDbe.ModifyN(1, query, userId, grade, batchCnt, propertyJson)
}

func ClearTalentPresetName(userId cms.FUserId, preset int32) error {
	baseQuery := `
		Update talent_presets SET name_%d = "", updated_dt = CURRENT_TIMESTAMP() WHERE user_id = ?
	`
	query := fmt.Sprintf(baseQuery, preset)
	return gDbe.ModifySingle(query, userId)
}

func ClearTalentAutoCfg(userId cms.FUserId, preset int32) error {
	baseQuery := `
		Update talent_presets SET cfg_%d = '{}', updated_dt = CURRENT_TIMESTAMP() WHERE user_id = ?
	`
	query := fmt.Sprintf(baseQuery, preset)
	return gDbe.ModifySingle(query, userId)
}

func newFTalentToUpsert(talent *co.FTalent) *co.FTalent {
	ret := &co.FTalent{
		No:     talent.No,
		Preset: talent.Preset,
		Slot:   talent.Slot,
		Grade:  talent.Grade,
		Level:  talent.Level,
		Base:   make([]co.FHeroStat, 0, cms.TalentBaseStatCnt),
		Rand:   make([]co.FHeroStat, 0, cms.TalentRandStatCnt),
	}
	for _, elem := range talent.Base {
		ret.Base = append(ret.Base, elem)
	}
	for _, elem := range talent.Rand {
		ret.Rand = append(ret.Rand, elem)
	}
	return ret
}

func getTalents(userId cms.FUserId, talentPresets genv.FTalentPresets) error {
	if cms.TalentBaseStatCnt != 5 || cms.TalentRandStatCnt != 5 {
		return fmt.Errorf("Modify the talents select query.")
	}

	query := `
	SELECT preset, slot, talent_no, grade, level,
	base_type_0, base_type_1, base_type_2, base_type_3, base_type_4,
	base_val_0, base_val_1, base_val_2, base_val_3, base_val_4,
	rand_type_0, rand_type_1, rand_type_2, rand_type_3, rand_type_4,
	rand_val_0, rand_val_1, rand_val_2, rand_val_3, rand_val_4
	FROM talents WHERE user_id = ? ORDER BY preset, slot
	`

	rows, err := gDbe.Query(query, userId)
	if err != nil {
		return err
	}
	defer rows.Close()

	for rows.Next() {
		talent := &co.FTalent{}
		baseType := make([]sql.NullInt32, cms.TalentBaseStatCnt)
		baseVal := make([]sql.NullFloat64, cms.TalentBaseStatCnt)
		randType := make([]sql.NullInt32, cms.TalentRandStatCnt)
		randVal := make([]sql.NullFloat64, cms.TalentRandStatCnt)

		err = rows.Scan(&talent.Preset, &talent.Slot, &talent.No, &talent.Grade, &talent.Level,
			&baseType[0], &baseType[1], &baseType[2], &baseType[3], &baseType[4],
			&baseVal[0], &baseVal[1], &baseVal[2], &baseVal[3], &baseVal[4],
			&randType[0], &randType[1], &randType[2], &randType[3], &randType[4],
			&randVal[0], &randVal[1], &randVal[2], &randVal[3], &randVal[4])
		if err != nil {
			return err
		}

		if !cms.IsPresetInBounds(talent.Preset) {
			return fmt.Errorf("Talent.Preset(%d) is out of bound: userId(%d), maxPresetCnt(%d)",
				talent.Preset, userId, cms.PresetMax)
		}

		if !cms.IsValidTalentSlot(talent.Slot) {
			return fmt.Errorf("Talent.Slot(%d) is out of bound: userId(%d), talentMaxSlot(%d)",
				talent.Slot, userId, cms.TalentSlotMax)
		}

		for i := 0; i < int(cms.TalentBaseStatCnt); i++ {
			if !baseType[i].Valid || !baseVal[i].Valid {
				continue
			}
			temp := co.FHeroStat{
				StatType: cms.EHeroStatType(baseType[i].Int32),
				StatVal:  baseVal[i].Float64,
			}
			talent.Base = append(talent.Base, temp)
		}
		for i := 0; i < int(cms.TalentRandStatCnt); i++ {
			if !randType[i].Valid || !randVal[i].Valid {
				continue
			}
			temp := co.FHeroStat{
				StatType: cms.EHeroStatType(randType[i].Int32),
				StatVal:  randVal[i].Float64,
			}
			talent.Rand = append(talent.Rand, temp)
		}

		// Initialize nested maps if necessary
		talentPreset := talentPresets[talent.Preset]
		if talentPreset == nil {
			talentPreset = genv.NewTalentPresetEx(talent.Preset)
			talentPresets[talent.Preset] = talentPreset
		}

		// Store data in the nested map
		talentPreset.Talents[talent.Slot] = talent
	}

	if len(talentPresets) == 0 {
		return sql.ErrNoRows
	}

	// Check for any error during iteration
	if err := rows.Err(); err != nil {
		return err
	}

	return nil
}

func getTalentPresets(userId cms.FUserId, talentPresetInfo *genv.FTalentPresetInfo) error {
	talentAutoCfgs := genv.NewFTalentAutoCfgEx()

	offset := 2
	names := make([]string, TalentPresetMaxInDBSchema)
	cfgs := make([]sql.NullString, TalentPresetMaxInDBSchema)
	args := make([]interface{}, TalentPresetMaxInDBSchema*2+offset)

	for i := 0; i < TalentPresetMaxInDBSchema; i++ {
		args[i] = &names[i]
	}
	args[TalentPresetMaxInDBSchema] = &talentAutoCfgs.Grade
	args[TalentPresetMaxInDBSchema+1] = &talentAutoCfgs.Batch
	startOffset := TalentPresetMaxInDBSchema + offset
	for i := 0; i < TalentPresetMaxInDBSchema; i++ {
		args[i+startOffset] = &cfgs[i]
	}

	// Execute the query
	err := gDbe.QueryRow(gQueryGetTalentPreset, userId).Scan(args...)
	if err != nil {
		return err
	}

	for i, name := range names {
		if len(name) != 0 {
			preset := int32(i)
			talentPreset := genv.NewTalentPresetEx(preset)
			talentPreset.Name = name
			talentPresetInfo.TalentPresets[preset] = talentPreset
		}
	}

	for preset := int32(0); preset < TalentPresetMaxInDBSchema; preset++ {
		if !cfgs[preset].Valid {
			continue
		}
		cfg := cfgs[preset].String
		if len(cfg) == 0 {
			continue
		}
		var property co.FTalentAutoCfgProperty
		if err := json.Unmarshal([]byte(cfg), &property); err != nil {
			return err
		}
		talentAutoCfgs.Cfgs[preset] = property
	}
	talentPresetInfo.AutoCfgs = talentAutoCfgs

	return nil
}

func getTalentPresetsToLookup(userId cms.FUserId) (genv.FTalentPresets, error) {
	talentPresets := genv.NewTalentPresets()

	names := make([]string, TalentPresetMaxInDBSchema)
	args := make([]interface{}, TalentPresetMaxInDBSchema)

	for i := 0; i < TalentPresetMaxInDBSchema; i++ {
		args[i] = &names[i]
	}

	err := gDbe.QueryRow(gQueryGetTalentPresetToLookup, userId).Scan(args...)
	if err != nil && !errors.Is(err, sql.ErrNoRows) {
		return nil, err
	}

	for i, name := range names {
		if len(name) != 0 {
			preset := int32(i)
			talentPreset := genv.NewTalentPresetEx(preset)
			talentPreset.Name = name
			talentPresets[preset] = talentPreset
		}
	}

	err = getTalents(userId, talentPresets)
	if err != nil && !errors.Is(err, sql.ErrNoRows) {
		return nil, err
	}

	return talentPresets, nil
}

func initTalentPresetQueries() {
	const baseGetPresetQuery = "SELECT %s FROM talent_presets WHERE user_id = ?"

	getPresetColumns := func() string {
		var colParts []string
		for i := 0; i < TalentPresetMaxInDBSchema; i++ {
			colParts = append(colParts, fmt.Sprintf("name_%d", i))
		}
		colParts = append(colParts, "cfg_grade, cfg_batch")
		for i := int32(0); i < TalentPresetMaxInDBSchema; i++ {
			colParts = append(colParts, fmt.Sprintf("cfg_%d", i))
		}
		return strings.Join(colParts, ", ")
	}()

	getPresetColumnsToLookup := func() string {
		var colParts []string
		for i := 0; i < TalentPresetMaxInDBSchema; i++ {
			colParts = append(colParts, fmt.Sprintf("name_%d", i))
		}
		return strings.Join(colParts, ", ")
	}()

	gQueryGetTalentPreset = fmt.Sprintf(baseGetPresetQuery, getPresetColumns)
	gQueryGetTalentPresetToLookup = fmt.Sprintf(baseGetPresetQuery, getPresetColumnsToLookup)
}

func updateHeroDarkLvBatch(userId cms.FUserId, darkLv int32, paidInstallment int32, batch dbe.IBatch) {
	const query string = `
	UPDATE heroes SET dark_lv = ?, paid_installment = ?
	WHERE user_id = ?
	`
	batch.ModifySingle(query, darkLv, paidInstallment, userId)
}
*/
