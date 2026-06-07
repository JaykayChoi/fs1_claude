package wdb

// FS1: japchae track.go 의 main quest(=japchae guide quest) + play track 영속화 부분만 복원.
// 나머지 서브시스템은 파일 하단 /* */ 블록에 미복원 상태로 유지.

import (
	"encoding/json"
	"fs1/cms"
	"fs1/common/dbe"
	"fs1/lobbyd/genv"
)

func SaveTrackDiff(userId cms.FUserId, trackDiff *genv.FTrackDiff) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	saveTrackDiffBatch(userId, trackDiff, batch)

	return batch.EndSilently()
}

// FS1: SaveItemTrackDiff (아이템+track 단일 tx) 는 호출처(shop/quest/pass/guild 보상)가
// 전부 미복원이라 함께 미복원 — 복원 시 주석 해제 (locking order: items 8 < main_quests 13).
// func SaveItemTrackDiff(userId cms.FUserId, itemDiff *genv.FItemDiff,
// 	trackDiff *genv.FTrackDiff) error {
//
// 	batch, err := gDbe.NewBatch()
// 	if err != nil {
// 		return err
// 	}
//
// 	saveInventoryBatch(userId, itemDiff, batch)
// 	saveTrackDiffBatch(userId, trackDiff, batch)
//
// 	return batch.End()
// }

func GetPlayTracks(userId cms.FUserId, myTrack *genv.FTrack) error {
	const query string = `
	SELECT data
	FROM play_tracks
	WHERE user_id = ?
	`

	rows, err := gDbe.Query(query, userId)
	if err != nil {
		return err
	}
	defer rows.Close()

	for rows.Next() {
		var dj string
		err := rows.Scan(&dj)
		if err != nil {
			return err
		}

		if err := json.Unmarshal([]byte(dj), &myTrack.PlayTracks); err != nil {
			return err
		}
	}

	return rows.Err()
}

func UpdatePlayTracks(userId cms.FUserId, playTracks map[string]int32) error {
	if len(playTracks) == 0 {
		return nil
	}

	const query = `
	INSERT INTO play_tracks (user_id, data)
	VALUES (?, ?)
	ON DUPLICATE KEY UPDATE
		data = VALUES(data),
		updated_dt = CURRENT_TIMESTAMP()
	`

	dj, err := json.Marshal(playTracks)
	if err != nil {
		return err
	}

	_, err = gDbe.Modify(query, userId, string(dj))
	return err
}

func GetMainQuest(userId cms.FUserId, myTrack *genv.FTrack) error {
	const query string = `
	SELECT main_quest_no, count, state, rewarded FROM main_quests WHERE user_id = ?
	`
	rows, err := gDbe.Query(query, userId)
	if err != nil {
		return err
	}
	defer rows.Close()

	// 행이 없으면 MainQuest.Row 는 nil 로 남는다 — lazy: status 는 INSERT 하지 않고
	// 메모리 기본값(quest 1)으로 시작하며, 첫 진행/accept/보상 upsert 가 최초 DB 기록이 된다.
	// 그 경우 State 는 RefreshMainQuest 가 DeriveMainQuestState 로 메모리에서 파생한다.
	for rows.Next() {
		var n, c, st int
		var r bool
		err := rows.Scan(&n, &c, &st, &r)
		if err != nil {
			return err
		}

		myTrack.MainQuest.Row = cms.MainQuest[cms.FMainQuestNo(n)]
		myTrack.MainQuest.Count = c
		myTrack.MainQuest.State = cms.EQuestState(st)
		myTrack.MainQuest.Rewarded = r
	}

	return rows.Err()
}

func SaveMainQuestReward(userId cms.FUserId, itemDiff *genv.FItemDiff,
	mainQuestNo cms.FMainQuestNo, count int, state cms.EQuestState, rewarded bool) error {

	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	// locking order: items(8) < main_quests(13)
	if itemDiff != nil {
		saveInventoryBatch(userId, itemDiff, batch)
	}

	iRewarded := 0
	if rewarded {
		iRewarded = 1
	}
	saveMainQuestBatch(userId, mainQuestNo, count, state, iRewarded, batch)

	return batch.End()
}

// accept(ready→in_progress) 전이 저장. 행이 없던(lazy) 유저의 최초 DB 기록이 될 수 있어
// upsert 로 no/count 까지 함께 적는다.
func SaveMainQuestState(userId cms.FUserId, mainQuestNo cms.FMainQuestNo, count int,
	state cms.EQuestState) error {

	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	saveMainQuestBatch(userId, mainQuestNo, count, state, 0, batch)

	return batch.End()
}

func saveTrackDiffBatch(
	userId cms.FUserId, trackDiff *genv.FTrackDiff, batch dbe.IBatch) {

	if trackDiff == nil {
		return
	}

	if trackDiff.MainQuest != nil && trackDiff.MainQuest.Row != nil {
		// 진행도 저장은 보상 전에만 발생하므로 rewarded 는 항상 0 —
		// rewarded=1 은 SaveMainQuestReward(보상 경로)만 기록한다 (japchae 동일).
		// state 는 diff 가 운반한 현재 메모리 state 그대로 — 적립은 state 를 절대 바꾸지 않으며,
		// 행 없는(lazy) 유저의 최초 INSERT 가 이 경로일 때 파생 state 가 함께 기록되도록 한다.
		saveMainQuestBatch(userId, trackDiff.MainQuest.Row.No, trackDiff.MainQuest.Count,
			trackDiff.MainQuest.State, 0, batch)
	}

	// PlayTrack 은 지연 저장(FlushDirty)을 하기 때문에 여기서 저장하지 않는다
}

func saveMainQuestBatch(userId cms.FUserId, mainQuestNo cms.FMainQuestNo, count int,
	state cms.EQuestState, rewarded int, batch dbe.IBatch) {

	const query = `
	INSERT INTO main_quests (user_id, main_quest_no, count, state, rewarded)
	VALUES (?, ?, ?, ?, ?)
	ON DUPLICATE KEY UPDATE
		main_quest_no = ?, count = ?, state = ?, rewarded = ?, updated_dt = CURRENT_TIMESTAMP()
	`

	batch.ModifyN(1, query, userId, mainQuestNo, count, state, rewarded,
		mainQuestNo, count, state, rewarded)
}

// FS1: 이하 미복원 japchae 코드 (summon event/festival/pass/quest/day mission/hunt/achievement/coupon).
// 복원 시 reference/old_japchae/go/lobbyd/wdb/track.go 참조.

/*
import (
	"database/sql"
	"encoding/json"
	"fs1/cms"
	"fs1/common/dbe"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
	"fs1/proto/co"
	"time"
)

type FSaveSummonEvent struct {
	UserId     cms.FUserId
	ItemDiff   *genv.FItemDiff
	PackNo     cms.FSummonEventPackNo
	AccReward  *genv.FAccReward
	Slots      []co.FSummonEventSlot
	SelectedNo cms.FSummonEventItemNo
	TrackDiff  *genv.FTrackDiff
}

type FRewardByFestival struct {
	UserId             cms.FUserId
	ItemDiff           *genv.FItemDiff
	FestivalScheduleNo cms.FFestivalScheduleNo
	Step               int
}

func InsertSummonEvent(userId cms.FUserId, mySummon *genv.FSummonEventBoard) error {
	const query = `
	INSERT INTO summon_events(user_id, pack_no, acc_reward, slots, selected_no)
	VALUES(?, ?, ?, ?, ?)
	`

	arj, err := json.Marshal(&mySummon.AccReward)
	if err != nil {
		return err
	}
	sj, err := json.Marshal(mySummon.Slots[:])
	if err != nil {
		return err
	}

	return gDbe.ModifySingle(query, userId, mySummon.Row.No, string(arj), string(sj),
		mySummon.SelectedNo)
}

func SaveSummonEvent(save *FSaveSummonEvent) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	saveInventoryBatch(save.UserId, save.ItemDiff, batch)
	saveTrackDiffBatch(save.UserId, save.TrackDiff, batch)
	saveSummonEventBatch(save, batch)

	return batch.End()
}

func EventSelectSummonItem(userId cms.FUserId,
	packNo cms.FSummonEventPackNo, selectedNo cms.FSummonEventItemNo) error {

	const query = `
	UPDATE summon_events SET selected_no = ?, updated_dt = CURRENT_TIMESTAMP()
	WHERE user_id = ? AND pack_no = ?
	`

	return gDbe.ModifySingle(query, selectedNo, userId, packNo)
}

func EventGetAccReward(userId cms.FUserId, itemDiff *genv.FItemDiff,
	packNo cms.FSummonEventPackNo, accReward *genv.FAccReward) error {

	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	saveInventoryBatch(userId, itemDiff, batch)

	const query = `
	UPDATE summon_events SET acc_reward = ?, updated_dt = CURRENT_TIMESTAMP()
	WHERE user_id = ? AND pack_no = ?
	`

	arj, err := json.Marshal(accReward)
	if err != nil {
		return err
	}

	batch.ModifySingle(query, string(arj), userId, packNo)
	return batch.End()
}

func RewardFestival(reward *FRewardByFestival) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	saveInventoryBatch(reward.UserId, reward.ItemDiff, batch)
	updateFestivalStepBatch(reward.UserId, reward.FestivalScheduleNo, reward.Step, batch)

	return batch.End()
}

func InsertPass(userId cms.FUserId, myPass *genv.FPass) error {
	const query = `
	INSERT INTO passes(user_id, pack_no, rewarded_groups, acc_reward, quests, quest_updated_dt)
	VALUES(?, ?, ?, ?, ?, ?)
	`

	rgj, err := json.Marshal(myPass.RewardedGroups)
	if err != nil {
		return err
	}

	arj, err := json.Marshal(&myPass.Accum.AccReward)
	if err != nil {
		return err
	}
	qj, err := json.Marshal(myPass.Accum.Quests)
	if err != nil {
		return err
	}

	return gDbe.ModifySingle(query, userId, myPass.Row.No,
		string(rgj), string(arj), string(qj), myPass.Accum.QuestUpdatedTime)
}

func SavePassGetReward(userId cms.FUserId, itemDiff *genv.FItemDiff,
	passPackNo cms.FPassPackNo, lastRewardedLv int, rewardedGroups []cms.FPassGroupNo) error {

	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	saveInventoryBatch(userId, itemDiff, batch)
	updatePassRewardedBatch(userId, passPackNo, lastRewardedLv, rewardedGroups, batch)

	return batch.End()
}

func SavePassGetAccReward(userId cms.FUserId, itemDiff *genv.FItemDiff,
	passPackNo cms.FPassPackNo, accReward *genv.FAccReward) error {

	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	saveInventoryBatch(userId, itemDiff, batch)
	updatePassAccReward(userId, passPackNo, accReward, batch)

	return batch.End()
}

func SaveCompletePassQuest(userId cms.FUserId, passPackNo cms.FPassPackNo,
	quests []*genv.FQuest, questUpdatedTime time.Time) error {

	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	updatePassQuestBatch(userId, passPackNo, quests, questUpdatedTime, batch)

	return batch.End()
}

func SaveCompleteQuest(userId cms.FUserId, questGroup *genv.FQuestGroup) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	updateQuestBatch(userId, questGroup, batch)

	return batch.End()
}

func GetSummonEvents(userId cms.FUserId, myTrack *genv.FTrack) error {
	const query string = `
	SELECT pack_no, acc_reward, slots, selected_no FROM summon_events
	WHERE user_id = ?
	`

	rows, err := gDbe.Query(query, userId)
	if err != nil {
		return err
	}
	defer rows.Close()

	for rows.Next() {
		var pn int
		var arj, sj string
		var sn int
		err := rows.Scan(&pn, &arj, &sj, &sn)
		if err != nil {
			return err
		}

		packNo := cms.FSummonEventPackNo(pn)
		packRow := cms.SummonEventPack[packNo]
		if packRow == nil {
			continue
		}

		templatePackRow := packRow.EventTemplateNoRow.EventTemplatePackNoRow

		if cms.IsEventUiExpired(templatePackRow) {
			continue
		}

		selectedNo := cms.FSummonEventItemNo(sn)

		board, err := genv.NewSummonEventBoard(packRow, arj, sj, selectedNo)
		if err != nil {
			return err
		}

		if myEvent, ok := myTrack.EventMap[templatePackRow.No]; ok {
			myEvent.Summon.Boards = append(myEvent.Summon.Boards, board)
		} else {
			mySummonEvent := genv.NewSummonEvent(board)
			myEvent = genv.NewEvent(templatePackRow, mySummonEvent)
			myTrack.EventMap[templatePackRow.No] = myEvent
		}
	}

	return rows.Err()
}

func GetFestivals(userId cms.FUserId, myTrack *genv.FTrack, serverAge int32) error {
	const query string = `
	SELECT schedule_no, score, rewarded_step, reset_counter FROM festivals
	WHERE user_id = ?
	`

	rows, err := gDbe.Query(query, userId)
	if err != nil {
		return err
	}
	defer rows.Close()

	for rows.Next() {
		var scn, sc, rs, rc int
		err := rows.Scan(&scn, &sc, &rs, &rc)
		if err != nil {
			return err
		}

		scheduleNo := cms.FFestivalScheduleNo(scn)
		scheduleRow := cms.FestivalSchedule[scheduleNo]
		if scheduleRow == nil || !cms.IsValidRegion(scheduleRow.Regions, gconf.Locale) {
			// 기획 데이터에서 삭제된 페스티벌이라면 무시
			continue
		}

		myTrack.FestivalScheduleMap[scheduleRow.No] = &genv.FFestivalSchedule{
			Row:          scheduleRow,
			ResetCounter: rc,
			Score:        sc,
			RewardedStep: rs,
		}
	}

	return rows.Err()
}

func GetPasses(userId cms.FUserId, myTrack *genv.FTrack) error {
	const query string = `
	SELECT pack_no, lv, last_rewarded_lv, rewarded_groups, acc_reward, quests, quest_updated_dt
	FROM passes
	WHERE user_id = ?
	`

	rows, err := gDbe.Query(query, userId)
	if err != nil {
		return err
	}
	defer rows.Close()

	for rows.Next() {
		var pn int
		var lv, lrl int
		var rgj, arj, qj string
		var qt sql.NullTime
		err := rows.Scan(&pn, &lv, &lrl, &rgj, &arj, &qj, &qt)
		if err != nil {
			return err
		}

		packNo := cms.FPassPackNo(pn)
		packRow := cms.PassPack[packNo]
		if packRow == nil {
			// 기획 데이터에서 삭제된 패스라면 무시
			continue
		}

		// 만료된건 제외
		if cms.IsPassExpired(packRow) {
			continue
		}

		myPass := &genv.FPass{
			Row:            packRow,
			LastRewardedLv: lrl,
			Accum: genv.FPassAccum{
				Row:    packRow,
				PassLv: lv,
			},
		}

		if err := json.Unmarshal([]byte(rgj), &myPass.RewardedGroups); err != nil {
			return err
		}

		if err := json.Unmarshal([]byte(arj), &myPass.Accum.AccReward); err != nil {
			return err
		}

		if packRow.AccRewardPackNoRow != nil {
			myPass.Accum.AccReward.Row = packRow.AccRewardPackNoRow
		}

		if err := json.Unmarshal([]byte(qj), &myPass.Accum.Quests); err != nil {
			return err
		}

		myPass.Accum.QuestUpdatedTime = dbe.ToTime(&qt)

		myTrack.PassMap[packRow.No] = myPass
	}

	return rows.Err()
}

func GetQuests(userId cms.FUserId, myTrack *genv.FTrack) error {
	const query string = `
	SELECT pack_no, acc_reward, quests, quest_updated_dt
	FROM quests
	WHERE user_id = ?
	`

	rows, err := gDbe.Query(query, userId)
	if err != nil {
		return err
	}
	defer rows.Close()

	for rows.Next() {
		var pn int
		var arj, qj string
		var qt sql.NullTime
		err := rows.Scan(&pn, &arj, &qj, &qt)
		if err != nil {
			return err
		}

		packNo := cms.FQuestPackNo(pn)
		packRow := cms.QuestPack[packNo]
		if packRow == nil {
			// 기획 데이터에서 삭제된 경우 무시
			continue
		}

		questGroup := &genv.FQuestGroup{
			Row: packRow,
		}

		if err := json.Unmarshal([]byte(arj), &questGroup.AccReward); err != nil {
			return err
		}

		if err := json.Unmarshal([]byte(qj), &questGroup.Quests); err != nil {
			return err
		}

		questGroup.AccReward.Row = packRow.AccRewardPackNoRow
		questGroup.QuestUpdatedTime = dbe.ToTime(&qt)

		myTrack.QuestGroupMap[packRow.No] = questGroup
	}

	return rows.Err()
}

func InsertQuest(userId cms.FUserId, quest *genv.FQuestGroup) error {
	const query = `
	INSERT INTO quests (user_id, pack_no, acc_reward, quests, quest_updated_dt)
	VALUES(?, ?, ?, ?, ?)
	`

	arj, err := json.Marshal(&quest.AccReward)
	if err != nil {
		return err
	}
	qj, err := json.Marshal(quest.Quests)
	if err != nil {
		return err
	}

	return gDbe.ModifySingle(query, userId, quest.Row.No,
		string(arj), string(qj), quest.QuestUpdatedTime)
}

func InsertDayMissionQuest(userId cms.FUserId, quest *genv.FQuestGroup,
	dayMission *genv.FDayMission) error {

	const query1 = `
	INSERT INTO quests (user_id, pack_no, acc_reward, quests, quest_updated_dt)
	VALUES(?, ?, ?, ?, ?)
	`

	const query2 = `
	INSERT INTO day_missions (user_id, pack_no, day, day_added_dt, clear_rewarded, created_dt)
	VALUES(?, ?, ?, ?, ?, ?)
	ON DUPLICATE KEY UPDATE
		day = VALUES(day),
		day_added_dt = VALUES(day_added_dt),
		updated_dt = CURRENT_TIMESTAMP()
	`

	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	arj, err := json.Marshal(&quest.AccReward)
	if err != nil {
		return err
	}
	qj, err := json.Marshal(quest.Quests)
	if err != nil {
		return err
	}

	batch.ModifySingle(query1, userId, quest.Row.No, string(arj), string(qj),
		quest.QuestUpdatedTime)
	batch.ModifyN(1, query2, userId, dayMission.Row.No,
		dayMission.Day, dayMission.DayAddedTime, dayMission.ClearRewarded, dayMission.CreatedDt)

	return batch.End()
}

func SaveQuestGetAccReward(userId cms.FUserId, itemDiff *genv.FItemDiff,
	questPackNo cms.FQuestPackNo, accReward *genv.FAccReward) error {

	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	saveInventoryBatch(userId, itemDiff, batch)
	updateQuestAccRewardBatch(userId, questPackNo, accReward, batch)

	return batch.End()
}

func GetDayMissions(userId cms.FUserId, myTrack *genv.FTrack) error {
	const query string = `
	SELECT pack_no, day, day_added_dt, clear_rewarded, created_dt FROM day_missions WHERE user_id = ?
	`
	rows, err := gDbe.Query(query, userId)
	if err != nil {
		return err
	}
	defer rows.Close()

	for rows.Next() {
		var pn int
		var day int
		var dt, cdt sql.NullTime
		var cr bool
		err := rows.Scan(&pn, &day, &dt, &cr, &cdt)
		if err != nil {
			return err
		}

		packNo := cms.FDayMissionPackNo(pn)
		packRow := cms.DayMissionPack[packNo]
		if packRow == nil {
			continue // 기획 데이터에서 삭제된 경우 무시
		}

		myMission := &genv.FDayMission{
			Row:           packRow,
			Day:           day,
			DayAddedTime:  dbe.ToTime(&dt),
			ClearRewarded: cr,
			CreatedDt:     dbe.ToTime(&cdt),
		}
		myTrack.DayMissionMap[packRow.No] = myMission
	}

	return rows.Err()
}

func DeleteQuest(userId cms.FUserId, questPackNo cms.FQuestPackNo) error {
	const query = `
	DELETE FROM quests WHERE user_id = ? AND pack_no = ?
	`

	return gDbe.ModifySingle(query, userId, questPackNo)
}

func DeleteDayMission(userId cms.FUserId, dayMissionPackNo cms.FDayMissionPackNo) error {
	const query = `
	DELETE FROM day_missions WHERE user_id = ? AND pack_no = ?
	`
	return gDbe.ModifySingle(query, userId, dayMissionPackNo)
}

func SaveDayMissionClearReward(userId cms.FUserId, itemDiff *genv.FItemDiff,
	packNo cms.FDayMissionPackNo) error {

	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	saveInventoryBatch(userId, itemDiff, batch)
	updateDayMissionClearReward(userId, packNo, batch)

	return batch.End()
}

func GetHuntWantedQuests(userId cms.FUserId, myTrack *genv.FTrack) error {
	const query string = `
	SELECT data, quest_updated_dt
	FROM hunt_wanted_quests
	WHERE user_id = ?
	`

	rows, err := gDbe.Query(query, userId)
	if err != nil {
		return err
	}
	defer rows.Close()

	for rows.Next() {
		var qj string
		var qt sql.NullTime
		err := rows.Scan(&qj, &qt)
		if err != nil {
			return err
		}

		if err := json.Unmarshal([]byte(qj), &myTrack.HuntWantedQuests.Quests); err != nil {
			return err
		}

		for no, quest := range myTrack.HuntWantedQuests.Quests {
			quest.Row = cms.HuntWanted[no]
		}

		myTrack.HuntWantedQuests.QuestUpdatedTime = dbe.ToTime(&qt)
	}

	return rows.Err()
}

func UpdateHuntWantedQuest(userId cms.FUserId, huntWantedQuests *genv.FHuntWantedQuests) error {
	const query = `
	INSERT INTO hunt_wanted_quests (user_id, data, quest_updated_dt)
	VALUES (?, ?, ?)
	ON DUPLICATE KEY UPDATE
		data = VALUES(data),
		quest_updated_dt = VALUES(quest_updated_dt),
		updated_dt = CURRENT_TIMESTAMP()
	`

	qj, err := json.Marshal(huntWantedQuests.Quests)
	if err != nil {
		return err
	}

	return gDbe.ModifyN(1, query, userId, string(qj), huntWantedQuests.QuestUpdatedTime)
}

func SaveHuntWantedQuestReward(
	userId cms.FUserId, itemDiff *genv.FItemDiff,
	quests map[cms.FHuntWantedNo]*genv.FHuntWantedQuest, lastUpdatedTime time.Time) error {

	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	saveInventoryBatch(userId, itemDiff, batch)

	updateHuntWantedQuestBatch(userId, quests, lastUpdatedTime, batch)

	return batch.End()
}

func updateHuntWantedQuestBatch(
	userId cms.FUserId, quests map[cms.FHuntWantedNo]*genv.FHuntWantedQuest,
	lastUpdatedTime time.Time, batch dbe.IBatch) {

	const query = `
	UPDATE hunt_wanted_quests
	SET data = ?, quest_updated_dt = ?
	WHERE user_id = ?
	`

	qj, err := json.Marshal(quests)
	if err != nil {
		batch.Raise(err)
		return
	}

	batch.ModifySingle(query, string(qj), lastUpdatedTime, userId)
}

func GetAchievements(userId cms.FUserId, myTrack *genv.FTrack) error {
	const query string = `
	SELECT pack_no, data, last_updated_dt
	FROM achievements
	WHERE user_id = ?
	`

	rows, err := gDbe.Query(query, userId)
	if err != nil {
		return err
	}
	defer rows.Close()

	for rows.Next() {
		var pn int
		var dj string
		var dt sql.NullTime
		err := rows.Scan(&pn, &dj, &dt)
		if err != nil {
			return err
		}

		packNo := cms.FAchvQuestPackNo(pn)
		packRow := cms.AchvQuestPack[packNo]
		if packRow == nil {
			continue // 기획 데이터에서 삭제된 경우 무시
		}
		achievement := &genv.FAchievement{
			Row:             cms.AchvQuestPack[cms.FAchvQuestPackNo(pn)],
			LastUpdatedTime: dbe.ToTime(&dt),
		}

		if err := json.Unmarshal([]byte(dj), &achievement.Quests); err != nil {
			return err
		}

		for no, quest := range achievement.Quests {
			quest.Row = cms.AchvQuest[no]
		}

		myTrack.AchievementMap[packNo] = achievement
	}

	return rows.Err()
}

func InsertAchievement(userId cms.FUserId, achievement *genv.FAchievement) error {
	const query = `
	INSERT INTO achievements (user_id, pack_no, data, last_updated_dt)
	VALUES (?, ?, ?, ?)
	`

	dj, err := json.Marshal(achievement.Quests)
	if err != nil {
		return err
	}

	return gDbe.ModifySingle(query, userId, achievement.Row.No, string(dj),
		achievement.LastUpdatedTime)
}

func UpdateAchievement(userId cms.FUserId, achievementMap map[cms.FAchvQuestPackNo]*genv.FAchievement) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	for _, ach := range achievementMap {
		saveAchievementBatch(userId, ach.Row.No, ach.Quests, ach.LastUpdatedTime, batch)
	}

	return batch.End()
}

func SaveAchievementReward(userId cms.FUserId, itemDiff *genv.FItemDiff,
	achPackNo cms.FAchvQuestPackNo, quests map[cms.FAchvQuestNo]*genv.FAchievementQuest,
	lastUpdatedTime time.Time) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	saveInventoryBatch(userId, itemDiff, batch)
	saveAchievementBatch(userId, achPackNo, quests, lastUpdatedTime, batch)

	return batch.End()
}

func IsPublicCouponRedeemed(userId cms.FUserId,
	packNo cms.FPublicCouponPackNo) (bool, error) {

	const query = `
	SELECT COUNT(*) FROM public_coupons
	WHERE user_id = ? AND pack_no = ?
	`

	var count int
	err := gDbe.QueryRow(query, userId, packNo).Scan(&count)
	if err != nil {
		return false, err
	}

	return count > 0, nil
}

func IsVipCouponRedeemed(code string) (bool, error) {
	const query = `
	SELECT COUNT(*) FROM vip_coupons
	WHERE redeem_code = ?
	`

	var count int
	err := gDbe.QueryRow(query, code).Scan(&count)
	if err != nil {
		return false, err
	}

	return count > 0, nil
}

func IsVipCouponOfSamePackRedeemed(accountId cms.FAccountId,
	packNo cms.FVipCouponPackNo) (bool, error) {

	const query = `
	SELECT COUNT(*) FROM vip_coupons
	WHERE account_id = ? AND pack_no = ?
	`

	var count int
	err := gDbe.QueryRow(query, accountId, packNo).Scan(&count)
	if err != nil {
		return false, err
	}

	return count > 0, nil
}

func RedeemPublicCoupon(userId cms.FUserId,
	packNo cms.FPublicCouponPackNo, itemDiff *genv.FItemDiff) error {

	const query = `
	INSERT INTO public_coupons (user_id, pack_no)
	VALUES (?, ?)
	`

	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	saveInventoryBatch(userId, itemDiff, batch)
	batch.ModifySingle(query, userId, packNo)

	return batch.End()
}

func RedeemVipCoupon(accountId cms.FAccountId, userId cms.FUserId, row *cms.FVipCouponCodeRow,
	itemDiff *genv.FItemDiff) error {

	const query = `
	INSERT INTO vip_coupons (redeem_code, pack_no, account_id)
	VALUES (?, ?, ?)
	`

	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	saveInventoryBatch(userId, itemDiff, batch)
	batch.ModifySingle(query, row.RedeemCode, row.VipCouponPackNoRow.No, accountId)

	return batch.End()
}

func InsertFestival(userId cms.FUserId, scheduleNo cms.FFestivalScheduleNo, resetCount int) error {
	const query = `
	INSERT INTO festivals (user_id, schedule_no, reset_counter, updated_dt)
	VALUES(?, ?, ?, CURRENT_TIMESTAMP())
	`

	return gDbe.ModifySingle(query, userId, scheduleNo, resetCount)
}

func DeleteFestival(userId cms.FUserId, scheduleNo cms.FFestivalScheduleNo) error {
	const query = `
	DELETE FROM festivals WHERE user_id = ? AND schedule_no = ?
	`

	return gDbe.ModifySingle(query, userId, scheduleNo)
}

func saveFestivalBatch(
	userId cms.FUserId, festivalDiff *genv.FFestivalDiff, batch dbe.IBatch) {

	if len(festivalDiff.ScheduleMap) == 0 {
		return
	}

	for _, diff := range festivalDiff.ScheduleMap {
		updateFestivalBatch(userId, diff.Row.No, diff.Score, diff.RewardedStep, batch)
	}
}

func updateFestivalBatch(userId cms.FUserId,
	scheduleNo cms.FFestivalScheduleNo, score int, rewardedStep int, batch dbe.IBatch) {

	const query = `
		UPDATE festivals
		SET score = ?, rewarded_step = ?, updated_dt = CURRENT_TIMESTAMP()
		WHERE user_id = ? AND schedule_no = ?
	`

	batch.ModifySingle(query, score, rewardedStep, userId, scheduleNo)
}

func updateFestivalStepBatch(userId cms.FUserId,
	scheduleNo cms.FFestivalScheduleNo, step int, batch dbe.IBatch) {

	const query = `
		UPDATE festivals
		SET rewarded_step = ?, updated_dt = CURRENT_TIMESTAMP()
		WHERE user_id = ? AND schedule_no = ?
	`

	batch.ModifySingle(query, step, userId, scheduleNo)
}

func saveSummonEventBatch(save *FSaveSummonEvent, batch dbe.IBatch) {
	const query = `
	UPDATE summon_events SET
	  acc_reward = ?, slots = ?, selected_no = ?, updated_dt = CURRENT_TIMESTAMP()
	WHERE user_id = ? AND pack_no = ?
	`

	arj, err := json.Marshal(&save.AccReward)
	if err != nil {
		batch.Raise(err)
		return
	}

	sj, err := json.Marshal(save.Slots)
	if err != nil {
		batch.Raise(err)
		return
	}

	batch.ModifySingle(query, string(arj), string(sj), save.SelectedNo, save.UserId, save.PackNo)
}

func updatePassAccumBatch(userId cms.FUserId, pass *genv.FPassAccum, batch dbe.IBatch) {
	const query = `
		UPDATE passes
		SET
			lv = ?,
			acc_reward = ?,
			quests = ?,
			quest_updated_dt = ?,
			updated_dt = CURRENT_TIMESTAMP()
		WHERE user_id = ? AND pack_no = ?
	`

	arj, err := json.Marshal(&pass.AccReward)
	if err != nil {
		batch.Raise(err)
		return
	}

	qj, err := json.Marshal(pass.Quests)
	if err != nil {
		batch.Raise(err)
		return
	}

	batch.ModifySingle(query, pass.PassLv,
		string(arj), string(qj), pass.QuestUpdatedTime, userId, pass.Row.No)
}

func updateQuestBatch(userId cms.FUserId, quest *genv.FQuestGroup, batch dbe.IBatch) {
	const query = `
		UPDATE quests
		SET
			acc_reward = ?,
			quests = ?,
			quest_updated_dt = ?,
			updated_dt = CURRENT_TIMESTAMP()
		WHERE user_id = ? AND pack_no = ?
	`

	arj, err := json.Marshal(&quest.AccReward)
	if err != nil {
		batch.Raise(err)
		return
	}

	qj, err := json.Marshal(quest.Quests)
	if err != nil {
		batch.Raise(err)
		return
	}

	batch.ModifySingle(query, string(arj), string(qj), quest.QuestUpdatedTime, userId, quest.Row.No)
}

func savePassDiffBatch(
	userId cms.FUserId, passDiff *genv.FPassDiff, batch dbe.IBatch) {

	if len(passDiff.PassMap) == 0 {
		return
	}

	for _, diff := range passDiff.PassMap {
		updatePassAccumBatch(userId, diff, batch)
	}
}

func saveQuestGroupDiffBatch(
	userId cms.FUserId, questGroupDiff *genv.FQuestGroupDiff, batch dbe.IBatch) {

	if len(questGroupDiff.QuestGroupMap) == 0 {
		return
	}

	for _, diff := range questGroupDiff.QuestGroupMap {
		updateQuestBatch(userId, diff, batch)
	}
}

func updatePassRewardedBatch(userId cms.FUserId, passPackNo cms.FPassPackNo,
	rewardedLv int, rewardedGroups []cms.FPassGroupNo, batch dbe.IBatch) {

	const query = `
	UPDATE passes SET
		last_rewarded_lv = ?,
		rewarded_groups = ?,
		updated_dt = CURRENT_TIMESTAMP()
	WHERE user_id = ? AND pack_no = ?
	`

	rgj, err := json.Marshal(rewardedGroups)
	if err != nil {
		batch.Raise(err)
		return
	}

	batch.ModifySingle(query, rewardedLv, string(rgj), userId, passPackNo)
}

func updatePassAccReward(userId cms.FUserId, passPackNo cms.FPassPackNo,
	accReward *genv.FAccReward, batch dbe.IBatch) {

	const query = `
	UPDATE passes SET acc_reward = ?, updated_dt = CURRENT_TIMESTAMP()
	WHERE user_id = ? AND pack_no = ?
	`

	arj, err := json.Marshal(accReward)
	if err != nil {
		batch.Raise(err)
		return
	}

	batch.ModifySingle(query, string(arj), userId, passPackNo)
}

func updatePassQuestBatch(userId cms.FUserId, passPackNo cms.FPassPackNo,
	quests []*genv.FQuest, questUpdatedTime time.Time, batch dbe.IBatch) {

	const query = `
	UPDATE passes SET quests = ?, quest_updated_dt = ?, updated_dt = CURRENT_TIMESTAMP()
	WHERE user_id = ? AND pack_no = ?
	`

	qj, err := json.Marshal(quests)
	if err != nil {
		batch.Raise(err)
		return
	}

	batch.ModifySingle(query, string(qj), questUpdatedTime, userId, passPackNo)
}

func updateQuestAccRewardBatch(userId cms.FUserId, questPackNo cms.FQuestPackNo,
	accReward *genv.FAccReward, batch dbe.IBatch) {

	const query = `
	UPDATE quests SET acc_reward = ?, updated_dt = CURRENT_TIMESTAMP()
	WHERE user_id = ? AND pack_no = ?
	`

	arj, err := json.Marshal(accReward)
	if err != nil {
		batch.Raise(err)
		return
	}

	batch.ModifySingle(query, string(arj), userId, questPackNo)
}

func updateDayMissionClearReward(userId cms.FUserId, packNo cms.FDayMissionPackNo,
	batch dbe.IBatch) {

	const query = `
	UPDATE day_missions SET clear_rewarded = ?, updated_dt = CURRENT_TIMESTAMP()
	WHERE user_id = ? AND pack_no = ?
	`

	batch.ModifySingle(query, 1, userId, packNo)
}

func saveAchievementBatch(
	userId cms.FUserId,
	packNo cms.FAchvQuestPackNo,
	quests map[cms.FAchvQuestNo]*genv.FAchievementQuest,
	updatedTime time.Time, batch dbe.IBatch) {

	const query = `
	UPDATE achievements
	SET data = ?, last_updated_dt = ?
	WHERE user_id = ? AND pack_no = ?
	`
	dj, err := json.Marshal(quests)
	if err != nil {
		batch.Raise(err)
		return
	}

	batch.Modify(query, string(dj), updatedTime, userId, packNo)
}
*/
