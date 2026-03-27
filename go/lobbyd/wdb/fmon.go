package wdb

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"database/sql"
	"fmt"
	"fs1/cms"
	"fs1/common/dbe"
	"fs1/lobbyd/genv"
	"time"
)

type FAreaBossToFind struct {
	UserId   cms.FUserId
	FindTime time.Time
	MonNo    cms.FMonNo
	Way      cms.EWayToStage
}

type FAreaBossToSummon struct {
	UserId      cms.FUserId
	StageNo     cms.FAdvStageNo
	StageTime   time.Time
	StageSeed   []byte
	RepeatCount int
	DropMult    int
}

type FAreaBossToWinToStay struct {
	UserId      cms.FUserId
	StageNo     cms.FAdvStageNo
	StageTime   time.Time
	StageSeed   []byte
	RepeatCount int
	MonKillInfo *genv.FMonKillInfo
}

type FAreaBossToWinToLeave struct {
	UserId      cms.FUserId
	MonKillInfo *genv.FMonKillInfo
}

func GetFoundMonMap(userId cms.FUserId) (map[cms.FMonNo]*genv.FFoundMon, error) {
	const query string = `
	SELECT mon_no, way, find_dt, first_win_dt, last_win_dt, kill_count
	  FROM found_monsters WHERE user_id = ?
	`

	rows, err := gDbe.Query(query, userId)
	if err != nil {
		return nil, err
	}
	defer rows.Close()

	res := make(map[cms.FMonNo]*genv.FFoundMon)

	for rows.Next() {
		var mn, killCount int
		var way uint8
		var ft, fwt, lwt sql.NullTime

		err = rows.Scan(&mn, &way, &ft, &fwt, &lwt, &killCount)
		if err != nil {
			return nil, err
		}

		if !cms.IsValidWayToStage(int32(way)) {
			return nil, fmt.Errorf("undefined way: %d", way)
		}

		monNo := cms.FMonNo(mn)
		row, ok := cms.Mon[monNo]
		if !ok {
			return nil, fmt.Errorf("no monster: %d", monNo)
		}

		elem := &genv.FFoundMon{
			Row:       row,
			Way:       cms.EWayToStage(way),
			KillCount: killCount,
		}

		elem.FindTime = dbe.ToTime(&ft)
		elem.FirstWinTime = dbe.ToTime(&fwt)
		elem.LastWinTime = dbe.ToTime(&lwt)

		res[monNo] = elem
	}

	if rows.Err() != nil {
		return nil, rows.Err()
	}

	return res, nil
}

func KillMonsterBatch(userId cms.FUserId, killed *genv.FMonKillInfo, batch dbe.IBatch) {
	saveInventoryBatch(userId, killed.ItemDiff, batch)
	saveFoundMonstersBatch(userId, killed.KilledMonsters, batch)

	// job, festival, pass table
	saveTrackDiffBatch(userId, killed.TrackDiff, batch)

	// QuestDiff.DgAntCounts는 퀘스트 저장소가 따로 없으므로 여기서 DB에 저장하지 않는다.
	if killed.IsHunt {
		SaveHuntRewardsBatch(userId, killed.ItemDiff, batch)
	}
}

// no error check, executed in the transaction
func saveFoundMonstersBatch(userId cms.FUserId,
	killed map[cms.FMonNo]*genv.FFoundMon, batch dbe.IBatch) {
	if len(killed) == 0 {
		return
	}

	builder := dbe.NewInsUpdBuilder("found_monsters", []string{
		"user_id", "mon_no", "way", "find_dt", "first_win_dt", "last_win_dt", "kill_count",
	})

	for monNo, elem := range killed {
		builder.AddValues(userId, monNo,
			elem.Way, elem.FindTime, elem.FirstWinTime, elem.LastWinTime, elem.KillCount)
	}

	builder.AddUpdate("last_win_dt = VALUES(last_win_dt)")
	builder.AddUpdate("kill_count = kill_count + VALUES(kill_count)")

	query, vals := builder.Build()

	batch.ModifyN(len(killed), query, vals...)
}

func FindAreaBoss(boss *FAreaBossToFind) error {
	query := `
	INSERT INTO found_monsters (user_id, mon_no, way, find_dt) VALUES
	(?, ?, ?, ?)
	`
	return gDbe.ModifySingle(query,
		boss.UserId, boss.MonNo, boss.Way, boss.FindTime)
}

func SummonAreaBoss(boss *FAreaBossToSummon) error {
	const query string = `
	UPDATE adventures SET
	summon_stage_no = ?, summon_stage_dt = ?, summon_stage_seed = ?, summon_repeat_count = ?,
	summon_drop_mult = ?
	WHERE user_id = ?
	`
	return gDbe.ModifySingle(query,
		boss.StageNo, boss.StageTime, boss.StageSeed, boss.RepeatCount, boss.DropMult, boss.UserId)
}

func WinAreaBossToStay(boss *FAreaBossToWinToStay) error {
	const query string = `
	UPDATE adventures SET
	summon_stage_no = ?, summon_stage_dt = ?, summon_stage_seed = ?, summon_repeat_count = ?
	WHERE user_id = ?
	`

	if len(boss.MonKillInfo.KilledMonsters) == 0 {
		return gDbe.ModifySingle(query,
			boss.StageNo, boss.StageTime, boss.StageSeed, boss.RepeatCount, boss.UserId)
	}

	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	KillMonsterBatch(boss.UserId, boss.MonKillInfo, batch)

	batch.ModifySingle(query,
		boss.StageNo, boss.StageTime, boss.StageSeed, boss.RepeatCount, boss.UserId)

	return batch.End()
}

func WinAreaBossToLeave(boss *FAreaBossToWinToLeave) error {
	const query string = `
	UPDATE adventures SET
	summon_stage_no = 0, summon_stage_dt = NULL, summon_stage_seed = 0, summon_repeat_count = 0,
	summon_drop_mult = 1
	WHERE user_id = ?
	`

	if len(boss.MonKillInfo.KilledMonsters) == 0 {
		return gDbe.ModifySingle(query, boss.UserId)
	}

	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	KillMonsterBatch(boss.UserId, boss.MonKillInfo, batch)

	batch.ModifySingle(query, boss.UserId)

	return batch.End()
}

func LoseAreaBoss(userId cms.FUserId) error {
	const query string = `
	UPDATE adventures SET
	summon_stage_no = 0, summon_stage_dt = NULL, summon_stage_seed = 0, summon_repeat_count = 0,
	summon_drop_mult = 1
	WHERE user_id = ?
	`

	return gDbe.ModifySingle(query, userId)
}
*/
