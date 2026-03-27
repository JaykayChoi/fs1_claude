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
)

type FHuntToCreate struct {
	UserId           cms.FUserId
	Area1No          int32
	Area2No          int32
	Area3No          int32
	CurrentStageNo   cms.FAdvStageNo
	CurrentStageSeed []byte
	HuntCondNo       cms.FHuntCondNo
	ResetCounter     int32
	RemainTimeInSec  int32
	TrackDiff        *genv.FTrackDiff
}

type FHuntToWin struct {
	UserId cms.FUserId
	// next stage info
	CurrentStageNo   cms.FAdvStageNo
	CurrentStageSeed []byte
	RemainTimeInSec  int32
	HuntState        cms.EHuntState
	// win results
	TotalStageCount int32
	MonKillInfo     *genv.FMonKillInfo
}

type FHuntToMove struct {
	UserId cms.FUserId
	// next stage info
	CurrentStageNo   cms.FAdvStageNo
	CurrentStageSeed []byte
	RemainTimeInSec  int32
	HuntState        cms.EHuntState
	TrackDiff        *genv.FTrackDiff
}

type FHuntChange struct {
	UserId           cms.FUserId
	Area1No          int32
	Area2No          int32
	Area3No          int32
	CurrentStageNo   cms.FAdvStageNo
	CurrentStageSeed []byte
	RemainTimeInSec  int32
}

type FDbHuntTraining struct {
	UserId       cms.FUserId
	Grade        int32
	Lv           int32
	NextTraining *genv.FHuntTrainingEx
	UpType       cms.EHuntTrainingUpType
}

const HuntTrainingMaxSlotInDBSchema = 4

var getHuntTrainingQuery string
var gradeUpHuntTrainingQuery string
var lvUpHuntTrainingQuery string

func GetHunt(userId cms.FUserId) (*genv.FHunt, error) {
	const query string = `
	SELECT area1_no, area2_no, area3_no,
		current_stage_no, current_stage_seed,
		hunt_cond_no, reset_counter, total_stage_count, remain_time_sec, state
	  FROM hunts WHERE user_id = ?
	`

	hunt := genv.NewHunt()

	var csn, hcn, resetCnt int32
	var seed []byte

	err := gDbe.QueryRow(query, userId).Scan(
		&hunt.Area1No, &hunt.Area2No, &hunt.Area3No,
		&csn, &seed, &hcn, &resetCnt, &hunt.TotalStageCount, &hunt.RemainTimeInSec, &hunt.HuntState)
	if err != nil {
		return nil, err
	}

	// Fectched a record successfully.

	if hunt.CurrentStageRow, err = getAdvStageRow(csn); err != nil {
		return nil, err
	}
	if hunt.HuntConditionRow, err = cms.GetHuntConditionRow(cms.FHuntCondNo(hcn)); err != nil {
		return nil, err
	}

	if hunt.RemainTimeInSec > hunt.HuntConditionRow.LimitTime {
		return nil, fmt.Errorf("Hunt remaining time cannot excced the value of HuntConditionRow.LimitTime.")
	}

	if hunt.TotalStageCount > int(hunt.HuntConditionRow.LimitStageCount) {
		return nil, fmt.Errorf("Hunt total stage count cannnot exceed the value of HuntConditionRow.LimitStageCount.")
	}

	hunt.CurrentStageRng = dbe.NewRng(seed)
	hunt.ResetCounter = int(resetCnt)

	return hunt, nil
}

func CreateHunt(start *FHuntToCreate) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	saveTrackDiffBatch(start.UserId, start.TrackDiff, batch)
	deleteHuntRewardsBatch(start.UserId, batch)
	createHuntBatch(start, batch)

	return batch.End()
}

func WinHunt(win *FHuntToWin) error {
	const query string = `
	UPDATE hunts SET
	current_stage_no = ?, current_stage_seed = ?, total_stage_count = ?, remain_time_sec = ?, state = ?
	WHERE user_id = ? AND remain_time_sec >= ?
	`
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	if win.MonKillInfo != nil {
		KillMonsterBatch(win.UserId, win.MonKillInfo, batch)
	}

	batch.ModifySingle(query,
		win.CurrentStageNo, win.CurrentStageSeed, win.TotalStageCount, win.RemainTimeInSec, win.HuntState,
		win.UserId, win.RemainTimeInSec)

	return batch.End()
}

func MoveToHuntStage(move *FHuntToMove) error {
	const query string = `
	UPDATE hunts SET
	current_stage_no = ?, current_stage_seed = ?, remain_time_sec = ?, state = ?
	WHERE user_id = ? AND remain_time_sec >= ?
	`

	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	saveTrackDiffBatch(move.UserId, move.TrackDiff, batch)

	batch.ModifySingle(query,
		move.CurrentStageNo, move.CurrentStageSeed, move.RemainTimeInSec, move.HuntState, move.UserId, move.RemainTimeInSec)

	return batch.End()
}

func FinishHunts(userId cms.FUserId, huntState cms.EHuntState) error {
	const query string = `
	UPDATE hunts SET
	updated_dt = CURRENT_TIMESTAMP(), remain_time_sec = 0, state = ?
	WHERE user_id = ?
	`
	return gDbe.ModifySingle(query, huntState, userId)
}

func DeleteHunts(userId cms.FUserId) error {
	const query string = `
	DELETE FROM hunts WHERE user_id = ?
	`
	return gDbe.ModifySingle(query, userId)
}

func ChangeHunt(chg *FHuntChange) error {
	const query string = `
	UPDATE hunts SET
	area1_no = ?, area2_no = ?, area3_no = ?,
	current_stage_no = ?, current_stage_seed = ?, remain_time_sec = ?
	WHERE user_id = ? AND remain_time_sec >= ?
	`
	return gDbe.ModifySingle(query,
		chg.Area1No, chg.Area2No, chg.Area3No,
		chg.CurrentStageNo, chg.CurrentStageSeed, chg.RemainTimeInSec,
		chg.UserId, chg.RemainTimeInSec)
}

func PauseHunt(userId cms.FUserId, RemainTimeInSec int32, huntState cms.EHuntState) error {
	const query string = `
	UPDATE hunts SET remain_time_sec = ?, state = ?
	WHERE user_id = ? AND remain_time_sec >= ?
	`
	return gDbe.ModifySingle(query, RemainTimeInSec, huntState, userId, RemainTimeInSec)
}

func ResumeHunt(userId cms.FUserId) error {
	const query string = `
	UPDATE hunts SET state = ?
	WHERE user_id = ?
	`
	return gDbe.ModifySingle(query, cms.HuntStatePlaying, userId)
}

func LoadHuntTrainings(userId cms.FUserId) (*genv.FHuntTrainingInfo, error) {
	ret := genv.NewHuntTrainingInfo()

	var grade, lv int32
	var cands [HuntTrainingMaxSlotInDBSchema]co.FHuntTraining

	// Prepare a slice of empty interfaces for Scan
	args := make([]interface{}, HuntTrainingMaxSlotInDBSchema*2+2)
	args[0] = &grade
	args[1] = &lv
	argIdx := 2
	for i := 0; i < HuntTrainingMaxSlotInDBSchema; i++ {
		args[argIdx] = &cands[i].PackNo
		argIdx++
		args[argIdx] = &cands[i].Step
		argIdx++
	}

	// Execute the query
	err := gDbe.QueryRow(getHuntTrainingQuery, userId).Scan(args...)
	if err != nil && !errors.Is(err, sql.ErrNoRows) {
		return nil, err
	}

	if err == nil {
		ret.Grade = grade
		ret.Lv = lv
		for i := 0; i < HuntTrainingMaxSlotInDBSchema; i++ {
			if cand := genv.ToHuntTrainingEx(&cands[i]); cand != nil {
				ret.SetTraining(cand)
			}
		}
	}

	return ret, nil
}

func UpsertHuntTraining(dbTraining *FDbHuntTraining, itemDiff *genv.FItemDiff) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	switch dbTraining.UpType {
	case cms.HuntTrainingUpTypeGrade:
		gradeUpHuntTraining(dbTraining, batch)
	case cms.HuntTrainingUpTypeLv:
		lvUpHuntTraining(dbTraining, batch)
	default:
		stepUpHuntTraining(dbTraining, batch)
	}
	saveInventoryBatch(dbTraining.UserId, itemDiff, batch)

	return batch.End()
}

func createHuntBatch(start *FHuntToCreate, batch dbe.IBatch) int {
	builder := dbe.NewInsUpdBuilder("hunts", []string{
		"user_id", "area1_no", "area2_no", "area3_no",
		"current_stage_no", "current_stage_seed",
		"hunt_cond_no", "reset_counter", "remain_time_sec", "state"})

	builder.AddValues(start.UserId, start.Area1No, start.Area2No, start.Area3No,
		start.CurrentStageNo, start.CurrentStageSeed,
		start.HuntCondNo, start.ResetCounter, start.RemainTimeInSec, cms.HuntStatePlaying)

	builder.AddUpdate("area1_no = VALUES(area1_no)")
	builder.AddUpdate("area2_no = VALUES(area2_no)")
	builder.AddUpdate("area3_no = VALUES(area3_no)")
	builder.AddUpdate("current_stage_no = VALUES(current_stage_no)")
	builder.AddUpdate("current_stage_seed = VALUES(current_stage_seed)")
	builder.AddUpdate("hunt_cond_no = VALUES(hunt_cond_no)")
	builder.AddUpdate("reset_counter = VALUES(reset_counter)")
	builder.AddUpdate("remain_time_sec = VALUES(remain_time_sec)")

	query, vals := builder.Build()
	batch.ModifyN(builder.RowCount(), query, vals...)

	return builder.RowCount()
}

func gradeUpHuntTraining(dbTraining *FDbHuntTraining, batch dbe.IBatch) {
	batch.ModifySingle(gradeUpHuntTrainingQuery, dbTraining.Grade, dbTraining.UserId)
}

func lvUpHuntTraining(dbTraining *FDbHuntTraining, batch dbe.IBatch) {
	batch.ModifySingle(lvUpHuntTrainingQuery, dbTraining.Lv, dbTraining.UserId)
}

func stepUpHuntTraining(dbTraining *FDbHuntTraining, batch dbe.IBatch) {
	baseQuery := `
	INSERT INTO
		hunt_trainings (user_id, grade, lv, pack_no_%d, step_%d)
	VALUES
		(?, ?, ?, ?, ?)
	ON DUPLICATE KEY UPDATE
		grade = VALUES(grade),
		lv = VALUES(lv),
		pack_no_%d = VALUES(pack_no_%d),
		step_%d = VALUES(step_%d),
		updated_dt = CURRENT_TIMESTAMP()
	`
	slot := dbTraining.NextTraining.Row.Slot
	query := fmt.Sprintf(baseQuery, slot, slot, slot, slot, slot, slot)

	batch.ModifyN(1, query, dbTraining.UserId, dbTraining.Grade, dbTraining.Lv, dbTraining.NextTraining.Row.No, dbTraining.NextTraining.Step)
}

func initHuntTrainingQueries() {
	const baseGetQuery = "SELECT %s FROM hunt_trainings WHERE user_id = ?"
	const baseUpdateQuery = "UPDATE hunt_trainings SET %s WHERE user_id = ?"

	getColumns := func() string {
		var colParts []string
		colParts = append(colParts, "grade")
		colParts = append(colParts, "lv")
		for i := 1; i <= HuntTrainingMaxSlotInDBSchema; i++ {
			colParts = append(colParts, fmt.Sprintf("pack_no_%d", i))
			colParts = append(colParts, fmt.Sprintf("step_%d", i))
		}
		return strings.Join(colParts, ", ")
	}()

	getGradeUpColumns := func() string {
		var colParts []string
		colParts = append(colParts, "grade = ?")
		colParts = append(colParts, "lv = 1")
		for i := 1; i <= HuntTrainingMaxSlotInDBSchema; i++ {
			colParts = append(colParts, fmt.Sprintf("step_%d = 0", i))
		}
		return strings.Join(colParts, ", ")
	}

	getLvUpColumns := func() string {
		var colParts []string
		colParts = append(colParts, "lv = ?")
		for i := 1; i <= HuntTrainingMaxSlotInDBSchema; i++ {
			colParts = append(colParts, fmt.Sprintf("step_%d = 0", i))
		}
		return strings.Join(colParts, ", ")
	}

	getHuntTrainingQuery = fmt.Sprintf(baseGetQuery, getColumns)
	gradeUpHuntTrainingQuery = fmt.Sprintf(baseUpdateQuery, getGradeUpColumns())
	lvUpHuntTrainingQuery = fmt.Sprintf(baseUpdateQuery, getLvUpColumns())
}
*/
