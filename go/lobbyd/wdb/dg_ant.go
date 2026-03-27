package wdb

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"database/sql"
	"encoding/json"
	"fmt"
	"fs1/cms"
	"fs1/common/dbe"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
	"fs1/proto/co"
	"time"
)

type FDgAntBasicInfo struct {
	UserId       cms.FUserId
	AntPackNo    cms.FDgAntPackNo
	FinishedTime time.Time
}

type FDgAntScore struct {
	FDgAntBasicInfo
	NeedToUpdate bool
	DgScore      co.FDgScore
	TrackDiff    *genv.FTrackDiff
}

type FDgAntToBeRewardedChallenge struct {
	AntPackNo       cms.FDgAntPackNo
	RewardedNos     []cms.FChallengeRewardNo
	ToBeRewardedNos []cms.FChallengeRewardNo
}

type FDgAntToWin struct {
	FDgAntBasicInfo
	StageNo      cms.FDgStageNo
	QuestEntries [2]co.FDgQuestEntry // array index must be obtained by cms.DgAnt03RewardDbSlotByMonTypePackNo
	MonKillInfo  *genv.FMonKillInfo
}

type FDgAntQuest struct {
	UserId    cms.FUserId
	AntPackNo cms.FDgAntPackNo
	co.FDgQuestEntry
}

type FDgCamperToUpsert struct {
	Slot          int32
	Mate          *genv.FMate
	RewardRngSeed []byte
	RewardItemCnt map[cms.FItemNo]*gconf.FItem
	TrackDiff     *genv.FTrackDiff
}

func ToDbQuestEntries(src map[int32]*co.FDgQuestEntry, qCnt map[int32]int32) [2]co.FDgQuestEntry {
	// 원본 퀘스트를 변경하면 안되므로 임시 변수를 만들어서 내용을 복사
	cand := make(map[int32]*co.FDgQuestEntry)
	for _, qEntry := range src {
		temp := *qEntry
		cand[qEntry.State] = &temp
	}
	// 변경된 수량을 적용
	for k, cnt := range qCnt {
		// 퀘스트가 아직 없을 수도 있으므로 이 경우 생성하여 추가
		if _, ok := cand[k]; !ok {
			cand[k] = &co.FDgQuestEntry{
				State: k,
				Step:  0,
				Count: cnt,
			}
		} else {
			cand[k].Count += cnt
		}
	}

	// 임시 퀘스트 변수의 값을 기반으로 디비에 저장할 구조체에 값 설정
	var ret [2]co.FDgQuestEntry
	for _, qEntry := range cand {
		dbSlot := cms.GetDgAnt03RewardDbSlot(qEntry.State)
		if dbSlot < 0 {
			continue
		}
		ret[dbSlot] = *qEntry
	}
	return ret
}

func LoadDgAnts(userId cms.FUserId) (genv.FDgAntExs, error) {
	ret := make(genv.FDgAntExs)

	const query string = `
		SELECT
			ant_pack_no, stage_no, finished_dt,
			highest_score, highest_lv, reset_counter, rewarded_challenges,
			q0_state, q0_step, q0_count,
			q1_state, q1_step, q1_count,
			c0_mate_no, c0_seed,
			c1_mate_no, c1_seed,
			c2_mate_no, c2_seed,
			c3_mate_no, c3_seed,
			c4_mate_no, c4_seed
		FROM
			dg_ants
		WHERE
			user_id = ?
		ORDER BY ant_pack_no
	`

	rows, err := gDbe.Query(query, userId)
	if err != nil {
		return nil, err
	}
	defer rows.Close()

	for rows.Next() {
		var antPackNo cms.FDgAntPackNo
		var highestScore sql.NullFloat64
		var highestLv, resetCounter sql.NullInt32
		var rChallenge sql.NullString
		var stageNo sql.NullInt32
		var qState, qStep, qCount [2]sql.NullInt32
		// TODO: cms에 기술된 const로 대체하기
		var cm [5]sql.NullInt32
		var cs [5]sql.NullString
		var fdt sql.NullTime

		err = rows.Scan(&antPackNo,
			&stageNo, &fdt,
			&highestScore, &highestLv, &resetCounter, &rChallenge,
			&qState[0], &qStep[0], &qCount[0],
			&qState[1], &qStep[1], &qCount[1],
			&cm[0], &cs[0],
			&cm[1], &cs[1],
			&cm[2], &cs[2],
			&cm[3], &cs[3],
			&cm[4], &cs[4])
		if err != nil {
			return nil, err
		}

		ant := genv.NewAnt(antPackNo)

		if stageNo.Valid {
			ant.StageNo = cms.FDgStageNo(stageNo.Int32)
		}
		if highestScore.Valid {
			ant.DgScore.HighestScore = highestScore.Float64
		}
		if highestLv.Valid {
			ant.DgScore.HighestLv = highestLv.Int32
		}
		if resetCounter.Valid {
			ant.DgScore.ResetCounter = resetCounter.Int32
		}
		if rChallenge.Valid {
			ret, err := parseChallengeRewards(rChallenge.String)
			if err != nil {
				return nil, err
			}
			ant.ChallengeRewards = ret
		}

		for i := int32(0); i < int32(5); i++ {
			if cm[i].Valid {
				cand := genv.NewCamperWithMateNo(i, cms.FMateNo(cm[i].Int32))
				if cs[i].Valid {
					cand.Rng = dbe.NewRng([]byte(cs[i].String))
				}
				ant.Campers[i] = cand
			}
		}

		if fdt.Valid {
			ant.FinishedTime = fdt.Time
		}

		for i := 0; i < 2; i++ {
			if qState[i].Valid && qStep[i].Valid && qCount[i].Valid {
				ant.SetQuestEntry(qState[i].Int32, &co.FDgQuestEntry{
					State: qState[i].Int32,
					Step:  qStep[i].Int32,
					Count: qCount[i].Int32,
				})
			}
		}

		ret[ant.AntPackNo] = ant
	}

	return ret, rows.Err()
}

func WinDgAnt(dbDgAnt *FDgAntToWin, dbConsume *FConsumeItemTicket) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}
	// 아이템 부터 저장
	KillMonsterBatch(dbDgAnt.UserId, dbDgAnt.MonKillInfo, batch)
	// dg_ants 저장
	winDgAntBatch(dbDgAnt, batch)
	consumeItemTicketBatch(dbDgAnt.UserId, dbConsume, batch)

	return batch.End()
}

func EndDgAntScorePlay(dbDgAntScore *FDgAntScore, itemDiff *genv.FItemDiff, dbConsume *FConsumeItemTicket) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}
	// 아이템 부터 저장
	saveInventoryBatch(dbDgAntScore.UserId, itemDiff, batch)
	saveTrackDiffBatch(dbDgAntScore.UserId, dbDgAntScore.TrackDiff, batch)
	// dg_ants 저장
	winDgBasicAntBatch(&dbDgAntScore.FDgAntBasicInfo, batch)
	if dbDgAntScore.NeedToUpdate {
		updateDgAntHighestScoreBatch(dbDgAntScore.UserId, dbDgAntScore.AntPackNo, &dbDgAntScore.DgScore, batch)
	}
	if dbConsume != nil {
		consumeItemTicketBatch(dbDgAntScore.UserId, dbConsume, batch)
	}

	return batch.End()
}

func UpdateDgAntHighestScore(dbDgAntScore *FDgAntScore) error {
	batch := gDbe.NewImmedate()

	updateDgAntHighestScoreBatch(dbDgAntScore.UserId, dbDgAntScore.AntPackNo, &dbDgAntScore.DgScore, batch)

	return batch.End()
}

func SweepDgScorePlay(userId cms.FUserId, itemDiff *genv.FItemDiff, dbConsume *FConsumeItemTicket, trackDiff *genv.FTrackDiff) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	saveInventoryBatch(userId, itemDiff, batch)
	saveTrackDiffBatch(userId, trackDiff, batch)
	consumeItemTicketBatch(userId, dbConsume, batch)

	return batch.End()
}

func UpdateRewardedChallenges(userId cms.FUserId, toBeRewardedChallenges []FDgAntToBeRewardedChallenge, itemDiff *genv.FItemDiff) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	saveInventoryBatch(userId, itemDiff, batch)

	for _, rc := range toBeRewardedChallenges {
		cand := make([]cms.FChallengeRewardNo, 0)
		cand = append(cand, rc.RewardedNos...)
		cand = append(cand, rc.ToBeRewardedNos...)

		rcJson, err := json.Marshal(cand)
		if err != nil {
			return err
		}
		updateRewardedChallengesBatch(userId, rc.AntPackNo, rcJson, batch)
	}

	return batch.End()
}

func UpdateDgAntQuest(slot int32, dgAntQuest *FDgAntQuest, itemDiff *genv.FItemDiff) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	saveInventoryBatch(dgAntQuest.UserId, itemDiff, batch)
	updateDgAntQuestBatch(slot, dgAntQuest, batch)
	return batch.End()
}

func JoinDgAntCamping(userId cms.FUserId, antPackNo cms.FDgAntPackNo, dbCamper FDgCamperToUpsert) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	saveTrackDiffBatch(userId, dbCamper.TrackDiff, batch)
	updateMateDgCampingStartedTimeBatch(userId, dbCamper.Mate, batch)
	upsertDgAntCamperBatch(userId, antPackNo, dbCamper, batch)

	return batch.End()
}

func FinishDgAntCamping(userId cms.FUserId, antPackNo cms.FDgAntPackNo,
	dbCampers []FDgCamperToUpsert, itemDiff *genv.FItemDiff) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	saveInventoryBatch(userId, itemDiff, batch)
	for _, dbCamper := range dbCampers {
		updateMateDgCampingFinishedTimeBatch(userId, dbCamper.Mate, batch)
		clearDgAntCamperBatch(userId, antPackNo, dbCamper.Slot, batch)
	}

	return batch.End()
}

func clearDgAntCamperBatch(userId cms.FUserId, antPackNo cms.FDgAntPackNo, slot int32,
	batch dbe.IBatch) {

	mate_no_str, seed_str := camperDbFieldNames(slot)

	queryBase := "UPDATE dg_ants SET %s=NULL, %s=NULL WHERE user_id = ? AND ant_pack_no = ?"
	query := fmt.Sprintf(queryBase, mate_no_str, seed_str)

	batch.ModifyN(1, query, userId, antPackNo)
}

func winDgAntBatch(dbDgAnt *FDgAntToWin, batch dbe.IBatch) {
	const query string = `
	INSERT INTO
		dg_ants(user_id, ant_pack_no, stage_no, finished_dt, q0_state, q0_step, q0_count, q1_state, q1_step, q1_count)
	VALUES
		(?, ?, ?, ?, ?, ?, ?, ?, ?, ?)
	ON DUPLICATE KEY UPDATE
		stage_no = VALUES(stage_no),
		finished_dt = VALUES(finished_dt),
		q0_state = VALUES(q0_state),
		q0_step = VALUES(q0_step),
		q0_count = VALUES(q0_count),
		q1_state = VALUES(q1_state),
		q1_step = VALUES(q1_step),
		q1_count = VALUES(q1_count)
	`

	batch.ModifyN(1, query,
		dbDgAnt.UserId, dbDgAnt.AntPackNo, dbDgAnt.StageNo, dbDgAnt.FinishedTime,
		dbDgAnt.QuestEntries[0].State, dbDgAnt.QuestEntries[0].Step, dbDgAnt.QuestEntries[0].Count,
		dbDgAnt.QuestEntries[1].State, dbDgAnt.QuestEntries[1].Step, dbDgAnt.QuestEntries[1].Count)
}

func winDgBasicAntBatch(dbDgAntBasicInfo *FDgAntBasicInfo, batch dbe.IBatch) {
	const query string = `
	INSERT INTO
		dg_ants(user_id, ant_pack_no, finished_dt)
	VALUES
		(?, ?, ?)
	ON DUPLICATE KEY UPDATE
		finished_dt = VALUES(finished_dt)
	`

	batch.ModifyN(1, query,
		dbDgAntBasicInfo.UserId, dbDgAntBasicInfo.AntPackNo, dbDgAntBasicInfo.FinishedTime)
}

func updateDgAntHighestScoreBatch(userId cms.FUserId, antPackNo cms.FDgAntPackNo,
	score *co.FDgScore, batch dbe.IBatch) {

	const query string = `
	INSERT INTO
		dg_ants(user_id, ant_pack_no, highest_score, highest_lv, reset_counter)
	VALUES
		(?, ?, ?, ?, ?)
	ON DUPLICATE KEY UPDATE
		highest_score = VALUES(highest_score),
		highest_lv = VALUES(highest_lv),
		reset_counter = VALUES(reset_counter)
	`
	batch.ModifyN(1, query, userId, antPackNo, score.HighestScore, score.HighestLv, score.ResetCounter)
}

func updateRewardedChallengesBatch(userId cms.FUserId, antPackNo cms.FDgAntPackNo,
	rewardedChallengesJson []byte, batch dbe.IBatch) {

	const query string = `
	INSERT INTO
		dg_ants(user_id, ant_pack_no, rewarded_challenges)
	VALUES
		(?, ?, ?)
	ON DUPLICATE KEY UPDATE
		rewarded_challenges = VALUES(rewarded_challenges)
	`
	batch.ModifyN(1, query, userId, antPackNo, rewardedChallengesJson)
}

func updateDgAntQuestBatch(slot int32, dgAntQuest *FDgAntQuest, batch dbe.IBatch) {
	baseQuery := `
	INSERT INTO
		dg_ants(user_id, ant_pack_no, q%d_state, q%d_step, q%d_count)
	VALUES
		(?, ?, ?, ?, ?)
	ON DUPLICATE KEY UPDATE
		q%d_state = VALUES(q%d_state),
		q%d_step = VALUES(q%d_step),
		q%d_count = VALUES(q%d_count)
	`
	query := fmt.Sprintf(baseQuery, slot, slot, slot, slot, slot, slot, slot, slot, slot)

	batch.ModifyN(1, query, dgAntQuest.UserId, dgAntQuest.AntPackNo, dgAntQuest.State, dgAntQuest.Step, dgAntQuest.Count)
}

func upsertDgAntCamperBatch(userId cms.FUserId, antPackNo cms.FDgAntPackNo,
	dbCamper FDgCamperToUpsert, batch dbe.IBatch) {

	mate_no_str, seed_str := camperDbFieldNames(dbCamper.Slot)

	queryBase := `
	INSERT INTO
		dg_ants(user_id, ant_pack_no, %s, %s)
	VALUES
		(?, ?, ?, ?)
	ON DUPLICATE KEY UPDATE
		%s = VALUES(%s),
		%s = VALUES(%s)
	`
	query := fmt.Sprintf(queryBase,
		mate_no_str, seed_str,
		mate_no_str, mate_no_str,
		seed_str, seed_str)

	batch.ModifyN(1, query, userId, antPackNo, dbCamper.Mate.No, dbCamper.RewardRngSeed)
}

func camperDbFieldNames(slot int32) (string, string) {
	mate_no_str := fmt.Sprintf("c%d_mate_no", slot)
	seed_str := fmt.Sprintf("c%d_seed", slot)
	return mate_no_str, seed_str
}

func parseChallengeRewards(jsonStr string) (genv.FDgChallengeRewards, error) {
	ret := make(genv.FDgChallengeRewards)

	if len(jsonStr) == 0 {
		return ret, nil
	}

	rewardedChallenges := make([]cms.FChallengeRewardNo, 0)
	if err := json.Unmarshal([]byte(jsonStr), &rewardedChallenges); err != nil {
		return nil, err
	}

	for _, no := range rewardedChallenges {
		ret[no] = co.FDgChallengeReward{
			No:       no,
			Rewarded: true,
		}
	}

	return ret, nil
}
*/
