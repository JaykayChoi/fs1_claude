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
	"fs1/lobbyd/genv"
	"fs1/proto/co"
)

type FDbDgTrainings map[int32]FDbDgTraining

type FDbDgTraining struct {
	No        cms.FDgTrainingNo `json:"ignore"`
	StartedUs int64             `json:"started_us"`
	Lv        int32             `json:"lv"`
}

func LoadDgTrainings(userId cms.FUserId) (genv.FDgTrainings, error) {
	const query string = `
	SELECT trainings FROM dg_trainings WHERE user_id = ?;
	`

	var trainings sql.NullString

	err := gDbe.QueryRow(query, userId).Scan(&trainings)
	if err != nil && !errors.Is(err, sql.ErrNoRows) {
		return nil, err
	}

	if trainings.Valid {
		return parseTrainings(trainings.String)
	}

	return make(genv.FDgTrainings), nil
}

func InsertDgTraining(userId cms.FUserId, trainingNo cms.FDgTrainingNo, training FDbDgTraining,
	itemDiff *genv.FItemDiff, trackDiff *genv.FTrackDiff) error {

	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	dbDgTrainings := make(FDbDgTrainings)
	dbDgTrainings[int32(trainingNo)] = training

	trainingsJson, err := json.Marshal(dbDgTrainings)
	if err != nil {
		return err
	}

	if itemDiff != nil {
		saveInventoryBatch(userId, itemDiff, batch)
	}
	saveTrackDiffBatch(userId, trackDiff, batch)
	insertDgTrainingBatch(userId, trainingsJson, batch)

	return batch.End()
}

func UpdateBoostedDgTrainings(userId cms.FUserId, trainings FDbDgTrainings,
	consume *FConsumeAdTicket, itemDiff *genv.FItemDiff, resetTickets *FResetTickets,
	trackDiff *genv.FTrackDiff) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	trainingsJson, err := json.Marshal(trainings)
	if err != nil {
		return err
	}

	saveInventoryBatch(userId, itemDiff, batch)
	saveTrackDiffBatch(userId, trackDiff, batch)
	updateDgTrainingsBatch(userId, trainingsJson, batch)
	consumeAdTicketBatch(userId, consume, batch)
	if resetTickets != nil {
		resetAdTicketsBatch(userId, resetTickets.ResetAdTickets, batch)
		resetItemTicketsBatch(userId, resetTickets.ResetItemTickets, batch)
	}

	return batch.End()
}

func InstantFinishDgTrainings(userId cms.FUserId, trainings FDbDgTrainings, itemDiff *genv.FItemDiff,
	resetTickets *FResetTickets, trackDiff *genv.FTrackDiff) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	trainingsJson, err := json.Marshal(trainings)
	if err != nil {
		return err
	}

	saveInventoryBatch(userId, itemDiff, batch)
	saveTrackDiffBatch(userId, trackDiff, batch)
	updateDgTrainingsBatch(userId, trainingsJson, batch)
	if resetTickets != nil {
		resetAdTicketsBatch(userId, resetTickets.ResetAdTickets, batch)
		resetItemTicketsBatch(userId, resetTickets.ResetItemTickets, batch)
	}

	return batch.End()
}

func UpdateDgTrainings(userId cms.FUserId, trainings FDbDgTrainings, itemDiff *genv.FItemDiff,
	resetTickets *FResetTickets, trackDiff *genv.FTrackDiff) error {
	trainingsJson, err := json.Marshal(trainings)
	if err != nil {
		return err
	}

	if itemDiff == nil && resetTickets == nil {
		batch := gDbe.NewImmedate()
		updateDgTrainingsBatch(userId, trainingsJson, batch)
		return batch.End()
	}

	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	if itemDiff != nil {
		saveInventoryBatch(userId, itemDiff, batch)
	}
	saveTrackDiffBatch(userId, trackDiff, batch)
	updateDgTrainingsBatch(userId, trainingsJson, batch)
	if resetTickets != nil {
		resetAdTicketsBatch(userId, resetTickets.ResetAdTickets, batch)
		resetItemTicketsBatch(userId, resetTickets.ResetItemTickets, batch)
	}

	return batch.End()
}

func insertDgTrainingBatch(userId cms.FUserId, trainingsJson []byte, batch dbe.IBatch) {
	insertQuery := `
	INSERT INTO dg_trainings (user_id, trainings) VALUES (?, ?);
	`

	batch.ModifySingle(insertQuery, userId, trainingsJson)
}

func updateDgTrainingsBatch(userId cms.FUserId, trainingsJson []byte, batch dbe.IBatch) {
	updateQuery := `
	UPDATE dg_trainings SET trainings = ?, updated_dt = CURRENT_TIMESTAMP() WHERE user_id = ?;
	`

	batch.ModifySingle(updateQuery, trainingsJson, userId)
}

// TODO: 버그 수정 필요. trainingStateJson가 json이 아닌 문자열로 저장되고 있다.
func UpdateDgTraining(userId cms.FUserId, trainingNo cms.FDgTrainingNo, training FDbDgTraining) error {
	updateQueryBase := `
	UPDATE dg_trainings
	SET trainings = JSON_SET(trainings, '$."%s"', ?), updated_dt = CURRENT_TIMESTAMP()
	WHERE user_id = ?;
	`

	// trainingNo 값을 문자열로 변환
	trainingNoStr := trainingNo.String()

	trainingJson, err := json.Marshal(training)
	if err != nil {
		return err
	}

	// 쿼리 문자열을 `trainingNoStr`에 맞게 업데이트
	updateQuery := fmt.Sprintf(updateQueryBase, trainingNoStr)

	// 쿼리 실행
	return gDbe.ModifySingle(updateQuery, json.RawMessage(trainingJson), userId)
}

func parseTrainings(jsonStr string) (genv.FDgTrainings, error) {
	ret := make(genv.FDgTrainings)

	if len(jsonStr) == 0 {
		return ret, nil
	}

	var trainings FDbDgTrainings
	if err := json.Unmarshal([]byte(jsonStr), &trainings); err != nil {
		return nil, err
	}

	for k, t := range trainings {
		trainingNo := cms.FDgTrainingNo(k)
		ret[trainingNo] = &co.FDgTraining{
			TrainingNo: trainingNo,
			StartedUs:  cms.FI64Id(t.StartedUs),
			Lv:         t.Lv,
		}
	}

	return ret, nil
}
*/
