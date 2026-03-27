package wdb

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"encoding/json"
	"fmt"
	"fs1/cms"
	"fs1/common/dbe"
	"fs1/lobbyd/genv"
	"fs1/proto/co"
)

type FSaveSummonWas struct {
	UserId       cms.FUserId
	WasNo        cms.FSummonWasPackNo
	ResetCounter int
	Buttons      *[cms.SummonBtnSeqMax]co.FSummonBtn
	IsWasLoaded  bool
}

type FSaveSummonWasLv struct {
	*FSaveSummonWas

	ItemDiff   *genv.FItemDiff
	TrackDiff  *genv.FTrackDiff
	LvNo       cms.FSummonLvPackNo
	Lv         int
	Exp        int
	PityCount  int
	PityLv     int
	IsLvLoaded bool
}

type FSaveSummonGlobal struct {
	UserId     cms.FUserId
	ItemDiff   *genv.FItemDiff
	PackNo     cms.FSummonGlobalPackNo
	Slots      []co.FSummonEventSlot
	SelectedNo cms.FSummonEventItemNo
	TrackDiff  *genv.FTrackDiff
}

func GetSummon(userId cms.FUserId) (*genv.FSummon, error) {
	mySummon := genv.NewDefaultSummon()

	if err := getSummonLvs(userId, mySummon); err != nil {
		return nil, err
	}

	if err := getSummonWass(userId, mySummon); err != nil {
		return nil, err
	}

	if err := getSummonGlobals(userId, mySummon); err != nil {
		return nil, err
	}

	return mySummon, nil
}

func SaveSummonWas(save *FSaveSummonWas) error {
	batch := gDbe.NewImmedate()

	if save.IsWasLoaded {
		updateSummonWasBatch(save, batch)
	} else {
		insertSummonWasBatch(save, batch)
	}

	return batch.End()
}

func SaveSummonWasLv(save *FSaveSummonWasLv) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	// ItemDiff is nil for cheat
	if save.ItemDiff != nil {
		saveInventoryBatch(save.UserId, save.ItemDiff, batch)
	}

	// job, festival, pass table
	saveTrackDiffBatch(save.UserId, save.TrackDiff, batch)

	if save.IsWasLoaded {
		updateSummonWasBatch(save.FSaveSummonWas, batch)
	} else {
		insertSummonWasBatch(save.FSaveSummonWas, batch)
	}

	if save.IsLvLoaded {
		updateSummonLvBatch(save, batch)
	} else {
		insertSummonLvBatch(save, batch)
	}

	return batch.End()
}

func InsertSummonGlobal(userId cms.FUserId, board *genv.FSummonGlobalBoard) error {
	const query string = `
	INSERT INTO summon_globals (user_id, pack_no, slots, selected_no)
	  VALUES (?, ?, ?, ?)
	`

	sj, err := json.Marshal(board.Slots)
	if err != nil {
		return err
	}

	return gDbe.ModifySingle(query, userId, board.Row.No, string(sj), board.SelectedNo)
}

func UpdateSummonGlobal(save *FSaveSummonGlobal) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	saveInventoryBatch(save.UserId, save.ItemDiff, batch)
	saveTrackDiffBatch(save.UserId, save.TrackDiff, batch)
	updateSummonGlobalBatch(save, batch)

	return batch.End()
}

func SelectSummonGlobalSummonItem(userId cms.FUserId,
	packNo cms.FSummonGlobalPackNo, selectedNo cms.FSummonEventItemNo) error {

	const query = `
	UPDATE summon_globals SET selected_no = ?, updated_dt = CURRENT_TIMESTAMP()
	WHERE user_id = ? AND pack_no = ?
	`

	return gDbe.ModifySingle(query, selectedNo, userId, packNo)
}

func getSummonLvs(userId cms.FUserId, mySummon *genv.FSummon) error {
	const query string = `
	SELECT pack_no, lv, exp, pity_count, pity_lv
	  FROM summon_lvs WHERE user_id = ? ORDER BY pack_no
	`

	rows, err := gDbe.Query(query, userId)
	if err != nil {
		return err
	}
	defer rows.Close()

	for rows.Next() {
		var pn, lv, exp, pityCount, pityLv int
		err = rows.Scan(&pn, &lv, &exp, &pityCount, &pityLv)
		if err != nil {
			return err
		}

		packRow := cms.SummonLvPack[cms.FSummonLvPackNo(pn)]
		if packRow == nil {
			return fmt.Errorf("summon_lvs table has invalid SummonLvPackNo: %d", pn)
		}

		slv := mySummon.Lvs[packRow.No]
		slv.Lv = lv
		slv.Exp = exp
		slv.PityCount = pityCount
		slv.PityLv = pityLv
		slv.IsLvLoaded = true
	}

	return rows.Err()
}

func getSummonWass(userId cms.FUserId, mySummon *genv.FSummon) error {
	const query string = `
	SELECT pack_no, reset_counter,
		btn1_count, btn2_count, btn3_count, btn4_count,
		btn1_acc_count, btn2_acc_count, btn3_acc_count, btn4_acc_count
	  FROM summon_wass WHERE user_id = ? ORDER BY pack_no
	`

	rows, err := gDbe.Query(query, userId)
	if err != nil {
		return err
	}
	defer rows.Close()

	for rows.Next() {
		var pn, rc int
		var count1, count2, count3, count4 int32
		var accCount1, accCount2, accCount3, accCount4 int32
		err = rows.Scan(&pn, &rc, &count1, &count2, &count3, &count4,
			&accCount1, &accCount2, &accCount3, &accCount4)
		if err != nil {
			return err
		}

		packRow := cms.SummonWasPack[cms.FSummonWasPackNo(pn)]
		if packRow == nil {
			return fmt.Errorf("summon_wass table has invalid SummonWasPackNo: %d", pn)
		}
		was := mySummon.Wass[packRow.PackIndex]
		was.ResetCounter = rc
		was.Buttons[0].Count = count1
		was.Buttons[1].Count = count2
		was.Buttons[2].Count = count3
		was.Buttons[3].Count = count4
		was.Buttons[0].AccCount = accCount1
		was.Buttons[1].AccCount = accCount2
		was.Buttons[2].AccCount = accCount3
		was.Buttons[3].AccCount = accCount4
		was.IsWasLoaded = true
	}

	return rows.Err()
}

func getSummonGlobals(userId cms.FUserId, mySummon *genv.FSummon) error {
	const query string = `
	SELECT pack_no, slots, selected_no FROM summon_globals
	WHERE user_id = ?
	`

	rows, err := gDbe.Query(query, userId)
	if err != nil {
		return err
	}
	defer rows.Close()

	for rows.Next() {
		var pn int
		var sj string
		var sn int
		err := rows.Scan(&pn, &sj, &sn)
		if err != nil {
			return err
		}

		packNo := cms.FSummonGlobalPackNo(pn)
		packRow := cms.SummonGlobalPack[packNo]
		if packRow == nil {
			continue
		}

		selectedNo := cms.FSummonEventItemNo(sn)

		board, err := genv.NewSummonGlobalBoard(packRow, sj, selectedNo)
		if err != nil {
			return err
		}

		mySummon.Globals = append(mySummon.Globals, board)
	}

	return rows.Err()
}

func updateSummonWasBatch(save *FSaveSummonWas, batch dbe.IBatch) {
	const query string = `
	UPDATE summon_wass SET reset_counter = ?,
		btn1_count = ?, btn2_count = ?, btn3_count = ?, btn4_count = ?,
		btn1_acc_count = ?, btn2_acc_count = ?, btn3_acc_count = ?, btn4_acc_count = ?,
		updated_dt = CURRENT_TIMESTAMP()
		WHERE user_id = ? AND pack_no = ?
	`

	batch.ModifySingle(query, save.ResetCounter,
		save.Buttons[0].Count, save.Buttons[1].Count, save.Buttons[2].Count, save.Buttons[3].Count,
		save.Buttons[0].AccCount, save.Buttons[1].AccCount,
		save.Buttons[2].AccCount, save.Buttons[3].AccCount,
		save.UserId, save.WasNo)
}

func insertSummonWasBatch(save *FSaveSummonWas, batch dbe.IBatch) {
	const query string = `
	INSERT INTO summon_wass (user_id, pack_no, reset_counter,
		btn1_count, btn2_count, btn3_count, btn4_count,
		btn1_acc_count, btn2_acc_count, btn3_acc_count, btn4_acc_count)
		VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)
	`

	batch.ModifySingle(query, save.UserId, save.WasNo, save.ResetCounter,
		save.Buttons[0].Count, save.Buttons[1].Count, save.Buttons[2].Count, save.Buttons[3].Count,
		save.Buttons[0].AccCount, save.Buttons[1].AccCount,
		save.Buttons[2].AccCount, save.Buttons[3].AccCount)
}

func updateSummonLvBatch(save *FSaveSummonWasLv, batch dbe.IBatch) {
	const query string = `
	UPDATE summon_lvs SET lv = ?, exp = ?, pity_count = ?, pity_lv = ?,
		updated_dt = CURRENT_TIMESTAMP()
		WHERE user_id = ? AND pack_no = ?
	`

	batch.ModifySingle(query, save.Lv, save.Exp, save.PityCount, save.PityLv,
		save.UserId, save.LvNo)
}

func insertSummonLvBatch(save *FSaveSummonWasLv, batch dbe.IBatch) {
	const query string = `
	INSERT INTO summon_lvs (user_id, pack_no, lv, exp, pity_count, pity_lv)
	  VALUES (?, ?, ?, ?, ?, ?)
	`

	batch.ModifySingle(query, save.UserId, save.LvNo, save.Lv, save.Exp,
		save.PityCount, save.PityLv)
}

func updateSummonGlobalBatch(save *FSaveSummonGlobal, batch dbe.IBatch) {
	const query = `
	UPDATE summon_globals SET
	  slots = ?, selected_no = ?, updated_dt = CURRENT_TIMESTAMP()
	WHERE user_id = ? AND pack_no = ?
	`

	sj, err := json.Marshal(save.Slots)
	if err != nil {
		batch.Raise(err)
		return
	}

	batch.ModifySingle(query, string(sj), save.SelectedNo, save.UserId, save.PackNo)
}
*/
