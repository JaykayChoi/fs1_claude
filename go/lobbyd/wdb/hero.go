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
	"time"

	"github.com/iancoleman/strcase"
)

const numHeroDynFields = int(cms.CpContentMax)

type FLumiSaveGazua struct {
	UserId    cms.FUserId
	Lumi      *genv.FLumi
	ItemDiff  *genv.FItemDiff
	TrackDiff *genv.FTrackDiff
	DbPreset  *co.FLumiPreset
	Exp       int
}

var gHeroCpFields = [cms.CpContentMax]string{}
var gQueryGetHero string
var gQueryGetHeroCpContents string
var gQueryGetLumi string

func GetHero(userId cms.FUserId) (*genv.FHero, error) {
	var lv, darkLv, paidInstallment int
	var girlCombatPower, lordCombatPower float64
	var seed []byte

	dests := make([]interface{}, 0, numHeroDynFields+6)
	dests = append(dests, &lv, &darkLv, &paidInstallment, &seed, &girlCombatPower, &lordCombatPower)

	var cp [cms.CpContentMax]int32
	for i := range cp {
		dests = append(dests, &cp[i])
	}

	err := gDbe.QueryRow(gQueryGetHero, userId).Scan(dests...)
	if err != nil {
		return nil, err
	}

	myHero := genv.NewHero()
	myHero.LvRow, err = cms.GetHeroLv(lv)
	if err != nil {
		return nil, err
	}
	myHero.DarkLv = darkLv
	myHero.PaidInstallment = paidInstallment
	if seed != nil {
		myHero.TalentStatus.Rng.SetState(seed)
	}
	myHero.GirlCombatPower = girlCombatPower
	myHero.LordCombatPower = lordCombatPower

	copy(myHero.CpContents, cp[:])

	return myHero, nil
}

// all the default value in the table columns equal to the golang zero values of genv.FAdv
func CreateHero(userId cms.FUserId) error {
	const query string = `
	INSERT INTO heroes(user_id) VALUES (?)
	`

	return gDbe.ModifySingle(query, userId)
}

func GetMasekiAlchemy(userId cms.FUserId) (*genv.FMasekiAlchemy, error) {
	const query string = `
	SELECT grade, lv, step, create_finish_dt
	FROM maseki_alchemies
	WHERE user_id = ?
	`

	var grade, lv, step int
	var createFinishTime sql.NullTime

	err := gDbe.QueryRow(query, userId).Scan(&grade, &lv, &step, &createFinishTime)
	if err != nil {
		if err == sql.ErrNoRows {
			return genv.NewMasekiAlchemy(), nil
		}
		return nil, err
	}

	myMa := genv.NewMasekiAlchemy()
	myMa.Grade = grade
	myMa.Lv = lv
	myMa.Step = step
	if createFinishTime.Valid {
		myMa.CreateFinishTime = createFinishTime.Time
	}

	myMa.IsLoaded = true

	return myMa, nil
}

func GetLumi(userId cms.FUserId) (*genv.FLumi, error) {
	myLumi := genv.NewLumi()
	presets := [cms.PresetMax]sql.NullString{}

	dests := make([]interface{}, 0, cms.PresetMax+2)
	dests = append(dests, &myLumi.Exp, &myLumi.RewardedLv)
	for i := range presets {
		dests = append(dests, &presets[i])
	}

	err := gDbe.QueryRow(gQueryGetLumi, userId).Scan(dests...)
	if err != nil {
		if err == sql.ErrNoRows {
			return myLumi, nil
		}
		return nil, err
	}

	for i := range presets {
		if !presets[i].Valid {
			continue
		}
		if err := json.Unmarshal([]byte(presets[i].String), &myLumi.Presets[i]); err != nil {
			return nil, err
		}
	}

	myLumi.IsLoaded = true
	return myLumi, nil
}

func LumiSaveGazua(save *FLumiSaveGazua) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	saveInventoryBatch(save.UserId, save.ItemDiff, batch)

	const query string = `
	UPDATE lumis SET exp = ?, preset_%d = ?, updated_dt = CURRENT_TIMESTAMP()
	WHERE user_id = ?
	`

	const query2 string = `
	INSERT INTO lumis(user_id, exp, preset_%d)
	VALUES (?, ?, ?)
	`

	pj, err := json.Marshal(save.DbPreset)
	if err != nil {
		return err
	}

	if save.Lumi.IsLoaded {
		batch.ModifySingle(fmt.Sprintf(query, save.DbPreset.Preset),
			save.Exp, string(pj), save.UserId)
	} else {
		batch.ModifySingle(fmt.Sprintf(query2, save.DbPreset.Preset),
			save.UserId, save.Exp, string(pj))
	}

	saveTrackDiffBatch(save.UserId, save.TrackDiff, batch)

	return batch.End()
}

func LumiSavePreset(userId cms.FUserId, myLumi *genv.FLumi, dbPreset *co.FLumiPreset) error {
	const query string = `
	UPDATE lumis SET preset_%d = ?, updated_dt = CURRENT_TIMESTAMP()
	WHERE user_id = ?
	`

	const query2 string = `
	INSERT INTO lumis(user_id, preset_%d)
	VALUES (?, ?)
	`

	pj, err := json.Marshal(dbPreset)
	if err != nil {
		return err
	}

	if myLumi.IsLoaded {
		return gDbe.ModifySingle(fmt.Sprintf(query, dbPreset.Preset), string(pj), userId)
	} else {
		return gDbe.ModifySingle(fmt.Sprintf(query2, dbPreset.Preset), userId, string(pj))
	}
}

func LumiSaveLvReward(userId cms.FUserId, myLumi *genv.FLumi,
	itemDiff *genv.FItemDiff) error {

	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	saveInventoryBatch(userId, itemDiff, batch)

	const query string = `
	UPDATE lumis SET rewarded_lv = ?, updated_dt = CURRENT_TIMESTAMP()
	WHERE user_id = ?
	`

	const query2 string = `
	INSERT INTO lumis(user_id, rewarded_lv)
	VALUES (?, ?)
	`

	rewardedLv := myLumi.RewardedLv + 1

	if myLumi.IsLoaded {
		batch.ModifySingle(query, rewardedLv, userId)
	} else {
		batch.ModifySingle(query2, userId, rewardedLv)
	}

	return batch.End()
}

func CheatLumiSetExp(userId cms.FUserId, myLumi *genv.FLumi, exp int32) error {
	const query string = `
	UPDATE lumis SET exp = ?, updated_dt = CURRENT_TIMESTAMP()
	WHERE user_id = ?
	`

	const query2 string = `
	INSERT INTO lumis(user_id, exp)
	VALUES (?, ?)
	`

	if myLumi.IsLoaded {
		return gDbe.ModifySingle(query, exp, userId)
	} else {
		return gDbe.ModifySingle(query2, userId, exp)
	}
}

func GetCollection(userId cms.FUserId) (*genv.FCollection, error) {
	myCollection := genv.NewCollection()

	const query string = `
	SELECT collection_no, star, lv
	FROM collections
	WHERE user_id = ?
	`

	rows, err := gDbe.Query(query, userId)
	if err != nil {
		if errors.Is(err, sql.ErrNoRows) {
			return myCollection, nil
		}
		return nil, err
	}
	defer rows.Close()

	for rows.Next() {
		var entry co.FCollectionEntry

		err = rows.Scan(&entry.No, &entry.Star, &entry.Lv)
		if err != nil {
			return nil, err
		}

		myCollection.Entries[entry.No] = entry
	}

	return myCollection, rows.Err()
}

func UnlockCollection(userId cms.FUserId, no cms.FCollectionNo, itemDiff *genv.FItemDiff) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	saveInventoryBatch(userId, itemDiff, batch)

	const query string = `
	INSERT INTO collections(user_id, collection_no) VALUES (?, ?)
	`

	batch.ModifySingle(query, userId, no)

	return batch.End()
}

func EnchantCollection(userId cms.FUserId, entry *co.FCollectionEntry,
	itemDiff *genv.FItemDiff) error {

	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	saveInventoryBatch(userId, itemDiff, batch)

	const query string = `
	UPDATE collections SET star = ?, lv = ?, updated_dt = CURRENT_TIMESTAMP()
	WHERE user_id = ? AND collection_no = ?
	`

	batch.ModifySingle(query, entry.Star, entry.Lv, userId, entry.No)

	return batch.End()
}

func MaStartCreate(userId cms.FUserId,
	myMa *genv.FMasekiAlchemy, startedTime, finishTime time.Time) error {

	const query string = `
	UPDATE maseki_alchemies SET create_started_dt = ?, create_finish_dt = ?,
		updated_dt = CURRENT_TIMESTAMP()
	WHERE user_id = ?
	`

	const query2 string = `
	INSERT INTO maseki_alchemies(user_id, create_started_dt, create_finish_dt)
	VALUES (?, ?, ?)
	`

	if myMa.IsLoaded {
		return gDbe.ModifySingle(query, startedTime, finishTime, userId)
	} else {
		return gDbe.ModifySingle(query2, userId, startedTime, finishTime)
	}
}

func CheatMaCompleteCreate(userId cms.FUserId, myMa *genv.FMasekiAlchemy) (time.Time, error) {

	const query string = `
	UPDATE maseki_alchemies SET create_finish_dt = ?,
		updated_dt = CURRENT_TIMESTAMP()
	WHERE user_id = ?
	`

	const query2 string = `
	INSERT INTO maseki_alchemies(user_id, create_finish_dt)
	VALUES (?, ?)
	`

	finishTime := timeop.UnixSecNow()

	if myMa.IsLoaded {
		return finishTime, gDbe.ModifySingle(query, finishTime, userId)
	} else {
		return finishTime, gDbe.ModifySingle(query2, userId, finishTime)
	}
}

func MaFinishCreate(userId cms.FUserId,
	myMa *genv.FMasekiAlchemy, itemDiff *genv.FItemDiff) error {

	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	saveInventoryBatch(userId, itemDiff, batch)

	const query string = `
	UPDATE maseki_alchemies SET create_started_dt = NULL, create_finish_dt = NULL,
		updated_dt = CURRENT_TIMESTAMP()
	WHERE user_id = ?
	`

	const query2 string = `
	INSERT INTO maseki_alchemies(user_id) VALUES (?)
	`

	if myMa.IsLoaded {
		batch.ModifySingle(query, userId)
	} else {
		batch.ModifySingle(query2, userId)
	}

	return batch.End()
}

func MaEnchant(userId cms.FUserId, myMa *genv.FMasekiAlchemy, itemDiff *genv.FItemDiff) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	saveInventoryBatch(userId, itemDiff, batch)

	grade, lv, step := myMa.PredictEnchant()
	saveMaEnchantBatch(userId, myMa, grade, lv, step, batch)

	return batch.End()
}

func CheatMaEnchant(userId cms.FUserId, myMa *genv.FMasekiAlchemy, grade, lv, step int) error {
	batch := gDbe.NewImmedate()

	saveMaEnchantBatch(userId, myMa, grade, lv, step, batch)

	return batch.End()
}

func UpdateHeroLookupStat(userId cms.FUserId, myHero *genv.FHero) error {
	const query string = `UPDATE heroes SET lv = ? WHERE user_id = ?`
	return gDbe.ModifySingle(query, myHero.LvRow.Lv, userId)
}

func getHeroCpContents(userId cms.FUserId) ([]int32, error) {
	dests := make([]interface{}, 0, numHeroDynFields)

	var cp [cms.CpContentMax]int32
	for i := range cp {
		dests = append(dests, &cp[i])
	}

	err := gDbe.QueryRow(gQueryGetHeroCpContents, userId).Scan(dests...)
	if err != nil {
		return nil, err
	}

	return cp[:], nil
}

func updateHeroCpContentBatch(userId cms.FUserId, content cms.ECpContent, preset int32,
	batch dbe.IBatch) {

	const query string = `
	UPDATE heroes SET %s = ? WHERE user_id = ?
	`

	field := gHeroCpFields[content]
	batch.ModifySingle(fmt.Sprintf(query, field), preset, userId)
}

func saveMaEnchantBatch(userId cms.FUserId, myMa *genv.FMasekiAlchemy, grade, lv, step int,
	batch dbe.IBatch) {

	const query string = `
	UPDATE maseki_alchemies SET grade = ?, lv = ?, step = ?, updated_dt = CURRENT_TIMESTAMP()
	WHERE user_id = ?
	`

	const query2 string = `
	INSERT INTO maseki_alchemies(user_id, grade, lv, step)
	VALUES (?, ?, ?, ?)
	`

	if myMa.IsLoaded {
		batch.ModifySingle(query, grade, lv, step, userId)
	} else {
		batch.ModifySingle(query2, userId, grade, lv, step)
	}
}

func initHeroQueries() {
	for i := 0; i < int(cms.CpContentMax); i++ {
		gHeroCpFields[i] = "cp_" + strcase.ToSnake(cms.ECpContent(i).String())
	}

	const queryGetHeroFmt string = `
	SELECT lv, dark_lv, paid_installment, talent_rng_seed,
		girl_combat_power, lord_combat_power, %s
	FROM heroes
	WHERE user_id = ?
	`

	gDynFields := make([]string, 0)
	gDynFields = append(gDynFields, gHeroCpFields[:]...)

	fields := strings.Join(gDynFields, ", ")
	gQueryGetHero = fmt.Sprintf(queryGetHeroFmt, fields)

	const queryGetHeroCpContentFmt string = `
	SELECT %s
	FROM heroes
	WHERE user_id = ?
	`

	gQueryGetHeroCpContents = fmt.Sprintf(queryGetHeroCpContentFmt, fields)

	initLumiQueries()
}

func initLumiQueries() {
	presetParts := []string{}
	for i := 0; i < int(cms.PresetMax); i++ {
		presetParts = append(presetParts, fmt.Sprintf("preset_%d", i))
	}

	const queryGetLumiFmt string = `
		SELECT exp, rewarded_lv, %s FROM lumis WHERE user_id = ?
	`

	fields := strings.Join(presetParts, ", ")
	gQueryGetLumi = fmt.Sprintf(queryGetLumiFmt, fields)
}
*/
