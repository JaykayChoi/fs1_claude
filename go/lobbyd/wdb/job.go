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
)

type FJobQuestToSave struct {
	UserId   cms.FUserId
	ColIndex int
	State    uint64
	Count    [cms.MaxQuestsPerJob * 2]byte

	// to apply to store
	QuestIndex int
	StoreState cms.EQuestState
	StoreCount uint16
}

type FJobToPromote struct {
	UserId        cms.FUserId
	GirlJobRow    *cms.FJobRow
	LordJobRow    *cms.FJobRow
	StateAll      uint64
	FromColIndex  int
	ToColIndex    int
	QuestState    uint64
	QuestCount    [cms.MaxQuestsPerJob * 2]byte
	NewlyUnlocked bool

	// to apply to store
	FromJobRow *cms.FJobRow
}

type FJobToReset struct {
	UserId     cms.FUserId
	GirlJobRow *cms.FJobRow
	LordJobRow *cms.FJobRow
	ItemDiff   *genv.FItemDiff
	Awak       *FJobAwakToSave

	// for response packet
	ToJobRow *cms.FJobRow
}

type FJobAwakToSave struct {
	UserId       cms.FUserId
	State        uint32
	Lv           [cms.MaxJobAwakGroup]byte
	EnchantCount int
	EnchantCost  int
	IsLoaded     bool
	ItemDiff     *genv.FItemDiff

	// to apply to store
	EntryIndex int
}

var GErrNoJob = errors.New("no job")

var gQueriesToSaveJobQuest = [cms.MaxQuestsPerJob]string{}

func GetJob(userId cms.FUserId) (*genv.FJob, error) {
	const query string = `
	SELECT girl_job_no, lord_job_no, quest_state_all,
	  quest_state_0, quest_state_1, quest_state_2, quest_state_3,
		quest_count_0, quest_count_1, quest_count_2, quest_count_3
	  FROM jobs WHERE user_id = ?
	`

	job := genv.NewJob()

	var gjn, ljn int32
	var qsa uint64
	qs := &job.DbQuestStates
	qc := &job.DbQuestCounts

	err := gDbe.QueryRow(query, userId).Scan(&gjn, &ljn, &qsa, &qs[0], &qs[1], &qs[2], &qs[3],
		&qc[0], &qc[1], &qc[2], &qc[3])

	if err != nil {
		return nil, err
	}

	job.DbQuestStateAll = qsa

	if job.GirlJobRow, err = getJobRow(gjn); err != nil {
		return nil, err
	}
	if job.LordJobRow, err = getJobRow(ljn); err != nil {
		return nil, err
	}

	return job, nil
}

func CreateJob(userId cms.FUserId, job *genv.FJob) error {
	const query string = `
	INSERT INTO jobs(user_id, girl_job_no, lord_job_no, quest_state_all,
	  quest_state_0, quest_state_1, quest_count_0, quest_count_1)
		VALUES (?, ?, ?, ?, ?, ?, ?, ?)
	`

	// at first, maximum 2 quests(girl, lord inital job) can be unlocked

	return gDbe.ModifySingle(query, userId, job.GirlJobRow.No, job.LordJobRow.No,
		job.DbQuestStateAll, job.DbQuestStates[0], job.DbQuestStates[1],
		job.DbQuestCounts[0], job.DbQuestCounts[1])
}

func RewardJobQuest(quest *FJobQuestToSave, itemDiff *genv.FItemDiff) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	saveInventoryBatch(quest.UserId, itemDiff, batch)
	saveJobQuestBatch(quest, batch)

	return batch.End()
}

func SaveJobQuest(quest *FJobQuestToSave) error {
	batch := gDbe.NewImmedate()

	saveJobQuestBatch(quest, batch)

	return batch.End()
}

func PromoteJob(job *FJobToPromote) error {
	const fmtReplaceQuery string = `
	UPDATE jobs SET girl_job_no = ?, lord_job_no = ?, quest_state_all = ?,
	quest_state_%d = ?, quest_count_%d = ?, updated_dt = CURRENT_TIMESTAMP()
	WHERE user_id = ?
	`
	const fmtFromQuery string = `
	UPDATE jobs SET girl_job_no = ?, lord_job_no = ?, quest_state_all = ?,
	quest_state_%d = ?, quest_count_%d = repeat(char(0x00),%d) updated_dt = CURRENT_TIMESTAMP()
	WHERE user_id = ?
	`
	const fmtToQuery string = `
	UPDATE jobs SET girl_job_no = ?, lord_job_no = ?, quest_state_all = ?,
	quest_state_%d = ?, quest_count_%d = ?, updated_dt = CURRENT_TIMESTAMP()
	WHERE user_id = ?
	`
	const noQuestQuery string = `
	UPDATE jobs SET girl_job_no = ?, lord_job_no = ?, quest_state_all = ?,
	updated_dt = CURRENT_TIMESTAMP()
	WHERE user_id = ?
	`

	girlJobNo := job.GirlJobRow.No
	lordJobNo := job.LordJobRow.No

	if job.FromColIndex != -1 {
		if job.NewlyUnlocked {
			query := fmt.Sprintf(fmtReplaceQuery, job.ToColIndex, job.ToColIndex)
			return gDbe.ModifySingle(query, girlJobNo, lordJobNo, job.StateAll,
				job.QuestState, job.QuestCount[:], job.UserId)
		}
		query := fmt.Sprintf(fmtFromQuery, job.FromColIndex, job.FromColIndex, cms.MaxQuestsPerJob*2)
		return gDbe.ModifySingle(query, girlJobNo, lordJobNo, job.StateAll, 0, job.UserId)
	}
	if job.NewlyUnlocked {
		query := fmt.Sprintf(fmtToQuery, job.ToColIndex, job.ToColIndex)
		return gDbe.ModifySingle(query, girlJobNo, lordJobNo, job.StateAll,
			job.QuestState, job.QuestCount[:], job.UserId)
	}

	return gDbe.ModifySingle(noQuestQuery, girlJobNo, lordJobNo, job.StateAll, job.UserId)
}

func ResetJob(job *FJobToReset) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	saveInventoryBatch(job.UserId, job.ItemDiff, batch)

	const query string = `
	UPDATE jobs SET girl_job_no = ?, lord_job_no = ?, updated_dt = CURRENT_TIMESTAMP()
	WHERE user_id = ?
	`

	batch.ModifySingle(query, job.GirlJobRow.No, job.LordJobRow.No, job.UserId)

	if job.Awak != nil {
		updateJobAwakBatch(job.Awak, batch)
	}

	return batch.End()
}

func GetJobAwak(userId cms.FUserId) (*genv.FJobAwak, error) {
	const query string = `
	SELECT state, lv, enchant_count, enchant_cost FROM job_awaks WHERE user_id = ?
	`

	var state uint32
	var enchantCount, enchantCost int
	var lv []byte
	err := gDbe.QueryRow(query, userId).Scan(&state, &lv, &enchantCount, &enchantCost)

	if err != nil {
		if errors.Is(err, sql.ErrNoRows) {
			return genv.NewDefaultJobAwak(), nil
		}
		return nil, err
	}

	myAwak := genv.NewDefaultJobAwak()
	myAwak.EnchantCount = enchantCount
	myAwak.EnchantCost = enchantCost
	myAwak.DbState = state
	copy(myAwak.DbLv[:], lv)
	myAwak.IsLoaded = true
	return myAwak, nil
}

func SaveJobAwak(awak *FJobAwakToSave) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	saveInventoryBatch(awak.UserId, awak.ItemDiff, batch)

	if awak.IsLoaded {
		updateJobAwakBatch(awak, batch)
	} else {
		insertJobAwakBatch(awak, batch)
	}

	return batch.End()
}

func saveJobQuestBatch(quest *FJobQuestToSave, batch dbe.IBatch) {
	query := gQueriesToSaveJobQuest[quest.ColIndex]
	batch.ModifySingle(query, quest.State, quest.Count[:], quest.UserId)
}

func getJobRow(no int32) (*cms.FJobRow, error) {
	if jobRow, ok := cms.Job[cms.FJobNo(no)]; !ok {
		return nil, fmt.Errorf("%w: %d", GErrNoJob, no)
	} else {
		return jobRow, nil
	}
}

func initJobQueries() {
	const fmtQueryToSaveJobQuest string = `
	UPDATE jobs SET quest_state_%d = ?, quest_count_%d = ?, updated_dt = CURRENT_TIMESTAMP()
	WHERE user_id = ?
	`

	for i := 0; i < len(gQueriesToSaveJobQuest); i++ {
		gQueriesToSaveJobQuest[i] = fmt.Sprintf(fmtQueryToSaveJobQuest, i, i)
	}
}

func insertJobAwakBatch(awak *FJobAwakToSave, batch dbe.IBatch) {
	const query string = `
	INSERT INTO job_awaks(user_id, state, lv) VALUES (?, ?, ?)
	`

	batch.ModifySingle(query, awak.UserId, awak.State, awak.Lv[:])
}

func updateJobAwakBatch(awak *FJobAwakToSave, batch dbe.IBatch) {
	const query string = `
	UPDATE job_awaks SET state = ?, lv = ?, enchant_count = ?, enchant_cost = ?,
	updated_dt = CURRENT_TIMESTAMP()
	WHERE user_id = ?
	`

	batch.ModifySingle(query, awak.State, awak.Lv[:], awak.EnchantCount, awak.EnchantCost,
		awak.UserId)
}

func saveQuestBatch(userId cms.FUserId, questDiff *genv.FQuestDiff, batch dbe.IBatch) {
	if len(questDiff.Jobs) == 0 {
		return
	}

	const query string = `
	UPDATE jobs SET quest_state_0 = ?, quest_count_0 = ?, quest_state_1 = ?, quest_count_1 = ?,
	quest_state_2 = ?, quest_count_2 = ?, quest_state_3 = ?, quest_count_3 = ?,
	updated_dt = CURRENT_TIMESTAMP()
	WHERE user_id = ?
	`

	questDiff.Finalize()

	batch.ModifySingle(query, questDiff.JobQuestStates[0], questDiff.JobQuestCounts[0][:],
		questDiff.JobQuestStates[1], questDiff.JobQuestCounts[1][:],
		questDiff.JobQuestStates[2], questDiff.JobQuestCounts[2][:],
		questDiff.JobQuestStates[3], questDiff.JobQuestCounts[3][:],
		userId)
}
*/
