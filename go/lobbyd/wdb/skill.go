package wdb

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"database/sql"
	"fmt"
	"fs1/cms"
	"fs1/common/dbe"
	"fs1/lobbyd/genv"
	"fs1/proto/co"
	"strings"
)

const SkillSlotMaxInDBSchema = 6

var getSkillPresetQuery string
var upsertSkillPresetQuery string

func GetSkills(userId cms.FUserId) (*genv.FSkillPresets, error) {
	rows, err := gDbe.Query(getSkillPresetQuery, userId)
	if err != nil {
		return nil, err
	}
	defer rows.Close()

	ret := genv.NewSkillPresets()

	for rows.Next() {
		skillPreset := &co.FSkillPreset{
			Slots: make([]cms.FSkillItemNo, cms.SkillSlotMax),
		}

		// Prepare a slice of empty interfaces for Scan
		args := make([]interface{}, SkillSlotMaxInDBSchema+2)
		args[0] = &skillPreset.Preset
		args[1] = &skillPreset.Name
		for i := 0; i < SkillSlotMaxInDBSchema; i++ {
			args[i+2] = &skillPreset.Slots[i]
		}

		// Execute the query
		err := rows.Scan(args...)
		if err != nil {
			return nil, err
		}

		if !cms.IsValidSkillPreset(skillPreset.Preset) {
			return nil, fmt.Errorf("Skill preset (%d) is out of bound: userId(%d), maxPresetCnt(%d)",
				skillPreset.Preset, userId, cms.PresetMax)
		}

		// Initialize nested maps if necessary
		(*ret)[skillPreset.Preset] = skillPreset
	}

	if len(*ret) == 0 {
		return nil, sql.ErrNoRows
	}

	// Check for any error during iteration
	if err := rows.Err(); err != nil {
		return nil, err
	}

	return ret, nil
}

func UpdateSkillPresetName(userId cms.FUserId, preset int32, name string) error {
	query := `UPDATE skills SET name = ?, updated_dt = CURRENT_TIMESTAMP() WHERE user_id = ? AND preset = ?`
	return gDbe.ModifySingle(query, name, userId, preset)
}

func ClearSkillPresetName(userId cms.FUserId, preset int32) error {
	query := `UPDATE skills SET name = "", updated_dt = CURRENT_TIMESTAMP() WHERE user_id = ? AND preset = ?`
	return gDbe.ModifySingle(query, userId, preset)
}

func UpsertSkillPreset(userId cms.FUserId, skillPreset *co.FSkillPreset) error {
	if skillPreset == nil {
		return fmt.Errorf("SkillPreset is nil for user ID: %d", userId)
	}

	if !cms.IsValidSkillPreset(skillPreset.Preset) {
		return fmt.Errorf("Preset value of the given skill preset is out of bound: %d", skillPreset.Preset)
	}

	if len(skillPreset.Slots) != int(cms.SkillSlotMax) {
		return fmt.Errorf("SkillPreset slot length must be %d.", cms.SkillSlotMax)
	}

	batch := gDbe.NewImmedate()

	UpsertSkillPresetBatch(userId, skillPreset, batch)

	return batch.End()
}

func UpsertSkillPresetBatch(userId cms.FUserId, skillPreset *co.FSkillPreset,
	batch dbe.IBatch) {

	args := make([]interface{}, SkillSlotMaxInDBSchema+3)
	args[0] = userId
	args[1] = skillPreset.Preset
	args[2] = skillPreset.Name
	for i := 0; i < SkillSlotMaxInDBSchema; i++ {
		args[i+3] = int32(skillPreset.Slots[i])
	}

	batch.ModifyN(1, upsertSkillPresetQuery, args...)
}

func initSkillQueries() {
	const baseGetQuery = "SELECT %s FROM skills WHERE user_id = ? ORDER BY preset"
	const baseUpsertQuery = "INSERT INTO skills %s ON DUPLICATE KEY UPDATE %s"

	getColumns, getColumnLen := func() (string, int) {
		colParts := []string{"preset", "name"}
		for i := 0; i < SkillSlotMaxInDBSchema; i++ {
			colParts = append(colParts, fmt.Sprintf("slot_%d", i))
		}
		return strings.Join(colParts, ", "), len(colParts)
	}()

	insertColumns := func() string {
		// 컬럼 이름 생성
		targetStr := fmt.Sprintf("user_id, %s", getColumns)

		// 플레이스홀더 생성 (user_id 추가)
		placeHolderLen := getColumnLen + 1
		placeHolders := make([]string, 0, placeHolderLen)
		for i := 0; i < placeHolderLen; i++ {
			placeHolders = append(placeHolders, "?")
		}
		valueStr := strings.Join(placeHolders, ", ")

		// 최종 문자열 생성
		return fmt.Sprintf("(%s) VALUES (%s)", targetStr, valueStr)
	}()

	updateColumns := func() string {
		colParts := []string{"preset = VALUES(preset), name = VALUES(name)"}
		for i := 0; i < SkillSlotMaxInDBSchema; i++ {
			colParts = append(colParts, fmt.Sprintf("slot_%d = VALUES(slot_%d)", i, i))
		}
		colParts = append(colParts, "updated_dt = CURRENT_TIMESTAMP()")
		return strings.Join(colParts, ", ")
	}()

	getSkillPresetQuery = fmt.Sprintf(baseGetQuery, getColumns)
	upsertSkillPresetQuery = fmt.Sprintf(baseUpsertQuery, insertColumns, updateColumns)
}
*/
