package wdb

import (
	"encoding/json"
	"fs1/cms"
	"fs1/common/dbe"
	"fs1/lobbyd/genv"
)

// FS1: SaveItemTrackDiff 미구현 (호출처: shop/quest/pass/guild 보상)
//
// trackDiff 단일-tx 적립은 더 이상 독립 SaveTrackDiff 래퍼를 쓰지 않는다 — 각 획득 API 의
// 기존 Save*(SaveFacilityBuy/SaveFacilityGetProducedItems/SaveFacilityGetAllProducedItems/
// ReceiveMailItems/SaveInventory)가 nil-safe trackDiff 파라미터를 받아 도메인 쓰기 뒤
// saveTrackDiffBatch 를 동일 batch 에 append 한다.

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

	// locking order: items(8) < main_quests(14)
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
