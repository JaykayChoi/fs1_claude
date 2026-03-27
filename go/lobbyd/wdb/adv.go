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
	"time"
)

type FAdvToStart struct {
	UserId           cms.FUserId
	CurrentStageNo   cms.FAdvStageNo
	CurrentStageTime time.Time
	CurrentStageSeed []byte
}

type FAdvToWin struct {
	UserId                cms.FUserId
	Difficulty            int
	CurrentStageNo        cms.FAdvStageNo
	CurrentStageTime      time.Time
	CurrentStageSeed      []byte
	IsNewArea             bool
	MonKillInfo           *genv.FMonKillInfo
	AdvType               cms.EAdvType
	MateAdvDropDailyLimit *genv.FMateAdvDropDailyLimit
}

type FAdvToMove struct {
	UserId           cms.FUserId
	Difficulty       int
	CurrentStageNo   cms.FAdvStageNo
	CurrentStageTime time.Time
	CurrentStageSeed []byte
	AdvType          cms.EAdvType
}

type FAdvToWinHigh struct {
	*FAdvToWin
	HighestStageNo   cms.FAdvStageNo
	HighestStageTime time.Time
	HighestDiff      int
	HighestScore     uint64
}

type FAdvToEncounterAreaBoss struct {
	UserId        cms.FUserId
	AreaFlag      int
	EncounterTime time.Time
	AdvType       cms.EAdvType
}

var GErrNoAdvStage = errors.New("no adventure stage")

func GetMateAdv(userId cms.FUserId) (*genv.FMateAdv, error) {
	const query string = `
	SELECT difficulty, highest_stage_no, highest_stage_dt, highest_stage_diff,
		current_stage_no, current_stage_dt, current_stage_seed,
		area_flag, area_boss_encounter_dt, drop_daily_limit
	  FROM mate_adventures WHERE user_id = ?
	`

	adv := genv.NewMateAdv()

	var csn int32
	var seed []byte
	var hst, cst, aet sql.NullTime
	var dl sql.NullString

	err := gDbe.QueryRow(query, userId).Scan(&adv.Difficulty, &adv.HighestStageNo, &hst,
		&adv.HighestStageDiff, &csn, &cst, &seed, &adv.AreaFlag, &aet, &dl)
	if err != nil {
		return nil, err
	}

	if adv.CurrentStageRow, err = getAdvStageRow(csn); err != nil {
		return nil, err
	}

	adv.CurrentStageRng = dbe.NewRng(seed)
	adv.HighestStageTime = dbe.ToTime(&hst)
	adv.CurrentStageTime = dbe.ToTime(&cst)
	adv.AreaBossEncounterTime = dbe.ToTime(&aet)

	if dl.Valid && len(dl.String) > 0 {
		var dailyLimit genv.FMateAdvDropDailyLimit
		if err := json.Unmarshal([]byte(dl.String), &dailyLimit); err != nil {
			adv.DropDailyLimit = &dailyLimit
		} else {
			adv.DropDailyLimit = genv.NewMateAdvDropDailyLimit()
		}
	} else {
		adv.DropDailyLimit = genv.NewMateAdvDropDailyLimit()
	}

	return adv, nil
}

func GetAdv(userId cms.FUserId) (*genv.FAdv, error) {
	const query string = `
	SELECT difficulty, highest_stage_no, highest_stage_dt, highest_stage_diff,
		current_stage_no, current_stage_dt, current_stage_seed,
		area_flag, area_boss_encounter_dt,
		summon_stage_no, summon_stage_dt, summon_stage_seed, summon_repeat_count,
		summon_drop_mult
	  FROM adventures WHERE user_id = ?
	`

	adv := genv.NewAdv()

	var csn, ssn int32
	var seed, seed2 []byte
	var hst, cst, aet, sst sql.NullTime

	err := gDbe.QueryRow(query, userId).Scan(&adv.Difficulty, &adv.HighestStageNo, &hst,
		&adv.HighestStageDiff, &csn, &cst, &seed, &adv.AreaFlag, &aet,
		&ssn, &sst, &seed2, &adv.SummonRepeatCount, &adv.SummonDropMult)
	if err != nil {
		return nil, err
	}

	if adv.CurrentStageRow, err = getAdvStageRow(csn); err != nil {
		return nil, err
	}
	if adv.SummonStageRow, err = getAdvStageRow(ssn); err != nil {
		return nil, err
	}

	adv.CurrentStageRng = dbe.NewRng(seed)
	adv.HighestStageTime = dbe.ToTime(&hst)
	adv.CurrentStageTime = dbe.ToTime(&cst)
	adv.AreaBossEncounterTime = dbe.ToTime(&aet)

	// summon information is set only if the player is summoning boss
	if !dbe.IsRngSeedZero(seed2) {
		adv.SummonStageRng = dbe.NewRng(seed2)
	}
	adv.SummonStageTime = dbe.ToTime(&sst)

	if adv.FoundMonMap, err = GetFoundMonMap(userId); err != nil {
		return nil, err
	}

	return adv, nil
}

// all the default value in the table columns equal to the golang zero values of genv.FAdv
func CreateMateAdv(userId cms.FUserId) error {
	const query string = `
	INSERT INTO mate_adventures(user_id) VALUES (?)
	`
	return gDbe.ModifySingle(query, userId)
}

func CreateAdv(userId cms.FUserId) error {
	const query string = `
	INSERT INTO adventures(user_id) VALUES (?)
	`
	return gDbe.ModifySingle(query, userId)
}

func StartAdv(adv *FAdvToStart, advType cms.EAdvType) error {
	const queryHero string = `
	UPDATE adventures SET difficulty = 1,
	current_stage_no = ?, current_stage_dt = ?, current_stage_seed = ?
	WHERE user_id = ?
	`

	const queryMate string = `
	UPDATE mate_adventures SET difficulty = 1,
	current_stage_no = ?, current_stage_dt = ?, current_stage_seed = ?
	WHERE user_id = ?
	`

	var query string

	if advType == cms.AdvTypeMate {
		query = queryMate
	} else {
		query = queryHero
	}

	return gDbe.ModifySingle(query,
		adv.CurrentStageNo, adv.CurrentStageTime, adv.CurrentStageSeed, adv.UserId)
}

func WinAdv(adv *FAdvToWin) error {
	const queryHeroNewArea string = `
	UPDATE adventures SET difficulty = ?, area_flag = 0, area_boss_encounter_dt = NULL,
	current_stage_no = ?, current_stage_dt = ?, current_stage_seed = ?
	WHERE user_id = ?
	`

	const queryHeroSameArea string = `
	UPDATE adventures SET difficulty = ?,
	current_stage_no = ?, current_stage_dt = ?, current_stage_seed = ?
	WHERE user_id = ?
	`

	const queryMateNewArea string = `
	UPDATE mate_adventures SET difficulty = ?, area_flag = 0, area_boss_encounter_dt = NULL,
	current_stage_no = ?, current_stage_dt = ?, current_stage_seed = ?, drop_daily_limit = ?
	WHERE user_id = ?
	`

	const queryMateSameArea string = `
	UPDATE mate_adventures SET difficulty = ?,
	current_stage_no = ?, current_stage_dt = ?, current_stage_seed = ?, drop_daily_limit = ?
	WHERE user_id = ?
	`

	var query, mateDailyLimitJson string
	if adv.AdvType == cms.AdvTypeMate {
		if adv.IsNewArea {
			query = queryMateNewArea
		} else {
			query = queryMateSameArea
		}

		dailyLimitJson, err := json.Marshal(adv.MateAdvDropDailyLimit)
		if err != nil {
			return fmt.Errorf("marshal MateAdvDropDailyLimit: %w", err)
		}
		mateDailyLimitJson = string(dailyLimitJson)

	} else {
		if adv.IsNewArea {
			query = queryHeroNewArea
		} else {
			query = queryHeroSameArea
		}
	}

	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	// test and benchmark workarounds
	if adv.MonKillInfo != nil {
		KillMonsterBatch(adv.UserId, adv.MonKillInfo, batch)
	}

	if adv.AdvType == cms.AdvTypeMate {
		batch.ModifySingle(query,
			adv.Difficulty, adv.CurrentStageNo, adv.CurrentStageTime, adv.CurrentStageSeed,
			mateDailyLimitJson, adv.UserId)

	} else {
		batch.ModifySingle(query,
			adv.Difficulty, adv.CurrentStageNo, adv.CurrentStageTime, adv.CurrentStageSeed, adv.UserId)
	}

	return batch.End()
}

func WinAdvRecordHighest(adv *FAdvToWinHigh) error {
	const queryHeroNewArea string = `
	UPDATE adventures SET difficulty = ?, area_flag = 0, area_boss_encounter_dt = NULL,
	highest_stage_no = ?, highest_stage_dt = ?, highest_stage_diff = ?, highest_score = ?,
	current_stage_no = ?, current_stage_dt = ?, current_stage_seed = ?
	WHERE user_id = ?
	`

	const queryHeroSameArea string = `
	UPDATE adventures SET difficulty = ?,
	highest_stage_no = ?, highest_stage_dt = ?, highest_stage_diff = ?, highest_score = ?,
	current_stage_no = ?, current_stage_dt = ?, current_stage_seed = ?
	WHERE user_id = ?
	`

	const queryMateNewArea string = `
	UPDATE mate_adventures SET difficulty = ?, area_flag = 0, area_boss_encounter_dt = NULL,
	highest_stage_no = ?, highest_stage_dt = ?, highest_stage_diff = ?, highest_score = ?,
	current_stage_no = ?, current_stage_dt = ?, current_stage_seed = ?, drop_daily_limit = ?
	WHERE user_id = ?
	`

	const queryMateSameArea string = `
	UPDATE mate_adventures SET difficulty = ?,
	highest_stage_no = ?, highest_stage_dt = ?, highest_stage_diff = ?, highest_score = ?,
	current_stage_no = ?, current_stage_dt = ?, current_stage_seed = ?, drop_daily_limit = ?
	WHERE user_id = ?
	`

	var query, mateDailyLimitJson string
	if adv.AdvType == cms.AdvTypeMate {
		if adv.IsNewArea {
			query = queryMateNewArea
		} else {
			query = queryMateSameArea
		}

		dailyLimitJson, err := json.Marshal(adv.MateAdvDropDailyLimit)
		if err != nil {
			return fmt.Errorf("marshal MateAdvDropDailyLimit: %w", err)
		}
		mateDailyLimitJson = string(dailyLimitJson)

	} else {
		if adv.IsNewArea {
			query = queryHeroNewArea
		} else {
			query = queryHeroSameArea
		}
	}

	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	// test and benchmark workarounds
	if adv.MonKillInfo != nil {
		KillMonsterBatch(adv.UserId, adv.MonKillInfo, batch)
	}

	if adv.AdvType == cms.AdvTypeMate {
		batch.ModifySingle(query,
			adv.Difficulty, adv.HighestStageNo, adv.HighestStageTime, adv.HighestDiff, adv.HighestScore,
			adv.CurrentStageNo, adv.CurrentStageTime, adv.CurrentStageSeed,
			mateDailyLimitJson, adv.UserId)
	} else {
		batch.ModifySingle(query,
			adv.Difficulty, adv.HighestStageNo, adv.HighestStageTime, adv.HighestDiff, adv.HighestScore,
			adv.CurrentStageNo, adv.CurrentStageTime, adv.CurrentStageSeed, adv.UserId)
	}

	return batch.End()
}

func EncounterAreaBoss(adv *FAdvToEncounterAreaBoss) error {
	const queryHero string = `
	UPDATE adventures SET
	area_flag = ?, area_boss_encounter_dt = ?	WHERE user_id = ?
	`

	const queryMate string = `
	UPDATE mate_adventures SET
	area_flag = ?, area_boss_encounter_dt = ?	WHERE user_id = ?
	`

	var query string
	if adv.AdvType == cms.AdvTypeMate {
		query = queryMate
	} else {
		query = queryHero
	}

	return gDbe.ModifySingle(query, adv.AreaFlag, adv.EncounterTime, adv.UserId)
}

func MoveToAdvStage(adv *FAdvToMove) error {
	const queryHero string = `
	UPDATE adventures SET difficulty = ?,
	current_stage_no = ?, current_stage_dt = ?, current_stage_seed = ?
	WHERE user_id = ?
	`

	const queryMate string = `
	UPDATE mate_adventures SET difficulty = ?,
	current_stage_no = ?, current_stage_dt = ?, current_stage_seed = ?
	WHERE user_id = ?
	`

	var query string
	if adv.AdvType == cms.AdvTypeMate {
		query = queryMate
	} else {
		query = queryHero
	}

	return gDbe.ModifySingle(query, adv.Difficulty,
		adv.CurrentStageNo, adv.CurrentStageTime, adv.CurrentStageSeed, adv.UserId)
}

func getAdvStageRow(no int32) (*cms.FAdvStageRow, error) {
	if cmsNo := cms.FAdvStageNo(no); !cmsNo.IsInvalid() {
		if stageRow, ok := cms.AdvStage[cmsNo]; !ok {
			return nil, fmt.Errorf("%w: %d", GErrNoAdvStage, no)
		} else {
			return stageRow, nil
		}
	}

	return nil, nil
}
*/
