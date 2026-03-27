package wdb

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"database/sql"
	"fs1/cms"
	"fs1/common/dbe"
	"fs1/lobbyd/genv"
	"fs1/proto/co"
	"time"
)

type FDbDgMainWin struct {
	UserId       cms.FUserId
	MainCatNo    cms.FDgMainCategoryNo
	StageNo      cms.FDgStageNo
	HighestStep  int32
	FinishedTime time.Time
	MonKillInfo  *genv.FMonKillInfo
}

type FDbDgMainScore struct {
	UserId       cms.FUserId
	MainCatRow   *cms.FDgMainCategoryRow
	StageNo      cms.FDgStageNo
	FinishedTime time.Time
	NeedToUpdate bool
	Score        co.FDgScore
	TrackDiff    *genv.FTrackDiff
}

func LoadDgMains(userId cms.FUserId) (genv.FDgMainExs, error) {
	ret := make(genv.FDgMainExs)

	query := `
		SELECT
			main_cat_no, finished_dt, highest_lv, highest_step, highest_score, reset_counter
		FROM
			dg_mains
		WHERE
			user_id = ?
		ORDER BY main_cat_no
	`

	rows, err := gDbe.Query(query, userId)
	if err != nil {
		return nil, err
	}
	defer rows.Close()

	for rows.Next() {
		var catNo cms.FDgMainCategoryNo
		var fdt sql.NullTime
		var highestScore sql.NullFloat64
		var highestLv, highestStep, resetCounter sql.NullInt32

		err = rows.Scan(&catNo, &fdt, &highestLv, &highestStep, &highestScore, &resetCounter)
		if err != nil {
			return nil, err
		}

		catRow := cms.DgMainCategory[catNo]
		if catRow == nil {
			continue
		}

		dgMain := genv.NewDgMainEx(catRow)

		if fdt.Valid {
			dgMain.FinishedTime = fdt.Time
		}
		if highestStep.Valid {
			dgMain.HighestStep = highestStep.Int32
			dgMain.CurCombatStep = highestStep.Int32
		}
		if highestLv.Valid {
			dgMain.Score.HighestLv = highestLv.Int32
		}
		if highestScore.Valid {
			dgMain.Score.HighestScore = highestScore.Float64
		}
		if resetCounter.Valid {
			dgMain.Score.ResetCounter = resetCounter.Int32
		}

		ret[dgMain.MainCategoryRow.No] = dgMain
	}

	return ret, rows.Err()
}

func WinDgMain(dbMain *FDbDgMainWin, dbConsume *FConsumeItemTicket) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}
	// 아이템 부터 저장
	KillMonsterBatch(dbMain.UserId, dbMain.MonKillInfo, batch)
	saveTrackDiffBatch(dbMain.UserId, dbMain.MonKillInfo.TrackDiff, batch)
	// dg_ants 저장
	winDgMainBatch(dbMain.UserId, dbMain.MainCatNo, dbMain.StageNo, 0, dbMain.HighestStep, dbMain.FinishedTime, batch)
	consumeItemTicketBatch(dbMain.UserId, dbConsume, batch)

	return batch.End()
}

func EndDgMainScorePlay(dbMainScore *FDbDgMainScore, itemDiff *genv.FItemDiff, dbConsume *FConsumeItemTicket) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}
	// 아이템 부터 저장
	saveInventoryBatch(dbMainScore.UserId, itemDiff, batch)
	saveTrackDiffBatch(dbMainScore.UserId, dbMainScore.TrackDiff, batch)
	// dg_ants 저장
	winDgMainBatch(dbMainScore.UserId, dbMainScore.MainCatRow.No, dbMainScore.StageNo, dbMainScore.Score.HighestLv, 1, dbMainScore.FinishedTime, batch)
	if dbMainScore.NeedToUpdate {
		updateDgMainScoreBatch(dbMainScore.UserId, dbMainScore.MainCatRow.No, &dbMainScore.Score, batch)
	}
	if dbConsume != nil {
		consumeItemTicketBatch(dbMainScore.UserId, dbConsume, batch)
	}

	return batch.End()
}

func UpdateDgMainScore(dbMainScore *FDbDgMainScore) error {
	batch := gDbe.NewImmedate()

	updateDgMainScoreBatch(dbMainScore.UserId, dbMainScore.MainCatRow.No, &dbMainScore.Score, batch)

	return batch.End()
}

func ConvertAdTicket(userId cms.FUserId, itemDiff *genv.FItemDiff, dbConsume *FConsumeAdTicket) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}
	// 아이템 부터 저장
	saveInventoryBatch(userId, itemDiff, batch)
	consumeAdTicketBatch(userId, dbConsume, batch)

	return batch.End()
}

func winDgMainBatch(userId cms.FUserId, mainCatNo cms.FDgMainCategoryNo, stageNo cms.FDgStageNo, highestLv int32, highestStep int32, finishedTime time.Time, batch dbe.IBatch) {
	const query string = `
	INSERT INTO
		dg_mains(user_id, main_cat_no, stage_no, finished_dt, highest_lv, highest_step)
	VALUES
		(?, ?, ?, ?, ?, ?)
	ON DUPLICATE KEY UPDATE
		stage_no = VALUES(stage_no),
		finished_dt = VALUES(finished_dt),
		highest_lv = VALUES(highest_lv),
		highest_step = VALUES(highest_step);
	`

	batch.ModifyN(1, query, userId, mainCatNo, stageNo, finishedTime, highestLv, highestStep)
}

func updateDgMainScoreBatch(userId cms.FUserId, mainCatNo cms.FDgMainCategoryNo, score *co.FDgScore, batch dbe.IBatch) {

	const query string = `
	INSERT INTO
		dg_mains(user_id, main_cat_no, highest_lv, highest_score, reset_counter)
	VALUES
		(?, ?, ?, ?, ?)
	ON DUPLICATE KEY UPDATE
		highest_score = VALUES(highest_score),
		highest_lv = VALUES(highest_lv),
		reset_counter = VALUES(reset_counter);
	`
	batch.ModifyN(1, query, userId, mainCatNo, score.HighestLv, score.HighestScore, score.ResetCounter)
}
*/
