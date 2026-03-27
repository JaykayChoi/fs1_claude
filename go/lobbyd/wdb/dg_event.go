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

type FDbDgEventWin struct {
	UserId         cms.FUserId
	EvtTemplPackNo cms.FEventTemplatePackNo
	EvtCatNo       cms.FDgEventCategoryNo
	StageNo        cms.FDgStageNo
	HighestStep    int32
	FinishedTime   time.Time
	MonKillInfo    *genv.FMonKillInfo
}

type FDbDgEventScore struct {
	UserId         cms.FUserId
	EvtTemplPackNo cms.FEventTemplatePackNo
	EvtCatNo       cms.FDgEventCategoryNo
	StageNo        cms.FDgStageNo
	FinishedTime   time.Time
	NeedToUpdate   bool
	Score          co.FDgScore
	TrackDiff      *genv.FTrackDiff
}

func LoadDgEvents(userId cms.FUserId, evtTemplPackRow *cms.FEventTemplatePackRow) (genv.FDgEventExs, error) {
	ret := make(genv.FDgEventExs)

	query := `
		SELECT
			evt_cat_no, finished_dt, highest_step, highest_lv, highest_score, reset_counter
		FROM
			dg_events
		WHERE
			user_id = ? AND evt_templ_pack_no = ?
		ORDER BY evt_cat_no
	`

	rows, err := gDbe.Query(query, userId, evtTemplPackRow.No)
	if err != nil {
		return nil, err
	}
	defer rows.Close()

	for rows.Next() {
		var evtCatNo cms.FDgEventCategoryNo
		var fdt sql.NullTime
		var highestScore sql.NullFloat64
		var highestLv, highestStep, resetCounter sql.NullInt32

		err = rows.Scan(&evtCatNo, &fdt, &highestStep, &highestLv, &highestScore, &resetCounter)
		if err != nil {
			return nil, err
		}

		evtCatRow := cms.DgEventCategory[evtCatNo]
		if evtCatRow == nil {
			continue
		}

		evt := genv.NewDgEventEx(evtTemplPackRow, evtCatRow)

		if fdt.Valid {
			evt.FinishedTime = fdt.Time
		}
		if highestStep.Valid {
			evt.HighestStep = highestStep.Int32
			evt.CurCombatStep = highestStep.Int32
		}
		if highestLv.Valid {
			evt.Score.HighestLv = highestLv.Int32
		}
		if highestScore.Valid {
			evt.Score.HighestScore = highestScore.Float64
		}
		if resetCounter.Valid {
			evt.Score.ResetCounter = resetCounter.Int32
		}

		ret[evt.EvtCategoryRow.No] = evt
	}

	return ret, rows.Err()
}

func WinDgEvent(dbEvt *FDbDgEventWin, dbConsume *FConsumeItemTicket) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}
	// 아이템 부터 저장
	KillMonsterBatch(dbEvt.UserId, dbEvt.MonKillInfo, batch)
	saveTrackDiffBatch(dbEvt.UserId, dbEvt.MonKillInfo.TrackDiff, batch)
	// dg_ants 저장
	winDgEventBatch(dbEvt.UserId, dbEvt.EvtTemplPackNo, dbEvt.EvtCatNo, dbEvt.StageNo, 0, dbEvt.HighestStep, dbEvt.FinishedTime, batch)
	consumeItemTicketBatch(dbEvt.UserId, dbConsume, batch)

	return batch.End()
}

func EndDgEventScorePlay(dbEvtScore *FDbDgEventScore, itemDiff *genv.FItemDiff, dbConsume *FConsumeItemTicket) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}
	// 아이템 부터 저장
	saveInventoryBatch(dbEvtScore.UserId, itemDiff, batch)
	saveTrackDiffBatch(dbEvtScore.UserId, dbEvtScore.TrackDiff, batch)
	// dg_ants 저장
	winDgEventBatch(dbEvtScore.UserId, dbEvtScore.EvtTemplPackNo, dbEvtScore.EvtCatNo, dbEvtScore.StageNo, dbEvtScore.Score.HighestLv, 1, dbEvtScore.FinishedTime, batch)
	if dbEvtScore.NeedToUpdate {
		updateDgEventScoreBatch(dbEvtScore.UserId, dbEvtScore.EvtTemplPackNo, dbEvtScore.EvtCatNo, &dbEvtScore.Score, batch)
	}
	consumeItemTicketBatch(dbEvtScore.UserId, dbConsume, batch)

	return batch.End()
}

func winDgEventBatch(userId cms.FUserId, evtTemplPackNo cms.FEventTemplatePackNo, evtCatNo cms.FDgEventCategoryNo,
	stageNo cms.FDgStageNo, highestLv int32, highestStep int32, finishedTime time.Time, batch dbe.IBatch) {
	const query string = `
	INSERT INTO
		dg_events(user_id, evt_templ_pack_no, evt_cat_no, stage_no, finished_dt, highest_lv, highest_step)
	VALUES
		(?, ?, ?, ?, ?, ?, ?)
	ON DUPLICATE KEY UPDATE
		stage_no = VALUES(stage_no),
		finished_dt = VALUES(finished_dt),
		highest_lv = VALUES(highest_lv),
		highest_step = VALUES(highest_step);
	`

	batch.ModifyN(1, query, userId, evtTemplPackNo, evtCatNo, stageNo, finishedTime, highestLv, highestStep)
}

func UpdateDgEventScore(evt *FDbDgEventScore) error {
	batch := gDbe.NewImmedate()

	updateDgEventScoreBatch(evt.UserId, evt.EvtTemplPackNo, evt.EvtCatNo, &evt.Score, batch)

	return batch.End()
}

func updateDgEventScoreBatch(userId cms.FUserId, evtTemplPackNo cms.FEventTemplatePackNo, evtCatNo cms.FDgEventCategoryNo, score *co.FDgScore, batch dbe.IBatch) {

	const query string = `
	INSERT INTO
		dg_events(user_id, evt_templ_pack_no, evt_cat_no, highest_lv, highest_score, reset_counter)
	VALUES
		(?, ?, ?, ?, ?, ?)
	ON DUPLICATE KEY UPDATE
		highest_lv = VALUES(highest_lv),
		highest_score = VALUES(highest_score),
		reset_counter = VALUES(reset_counter);
	`
	batch.ModifyN(1, query, userId, evtTemplPackNo, evtCatNo, score.HighestLv, score.HighestScore, score.ResetCounter)
}
*/
