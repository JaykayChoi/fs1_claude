package wdb

import (
	"database/sql"
	"errors"
	"fs1/cms"
	"fs1/lobbyd/genv"
)

// GetMainQuest loads the user's current main quest progress from the DB.
//
// The main_quests table has PRIMARY KEY (user_id) — one row per user.
// On sql.ErrNoRows (brand-new user, never started any quest), the function
// returns genv.NewMainQuest() with No=1 and Count=0 without error.
// The caller must call SaveMainQuestProgress or SaveMainQuestReward to
// create the row on first write.
func GetMainQuest(userId cms.FUserId) (*genv.FMainQuest, error) {
	const query = `
	SELECT main_quest_no, count, rewarded
	FROM main_quests
	WHERE user_id = ?`

	mq := &genv.FMainQuest{}
	var rewarded int8
	err := gDbe.QueryRow(query, userId).Scan(&mq.MainQuestNo, &mq.Count, &rewarded)
	if errors.Is(err, sql.ErrNoRows) {
		// No DB row yet — return a fresh default starting at quest 1.
		return genv.NewMainQuest(), nil
	}
	if err != nil {
		return nil, err
	}
	mq.Rewarded = rewarded != 0
	return mq, nil
}

// SaveMainQuestProgress upserts the accumulation counter for the current quest.
// Called when a Production-type quest accumulates count (e.g. facility produces an item).
// rewarded is always written as 0 (false) — this function is for in-progress updates only.
//
// Uses ON DUPLICATE KEY so it safely creates the row on first call for a new user
// who has never had a DB row.
// ModifyN(1): MySQL CLIENT_FOUND_ROWS means insert=1, update=2, no-change=1.
func SaveMainQuestProgress(userId cms.FUserId, mq *genv.FMainQuest) error {
	const query = `
	INSERT INTO main_quests (user_id, main_quest_no, count, rewarded)
	VALUES (?, ?, ?, 0)
	ON DUPLICATE KEY UPDATE
		main_quest_no = VALUES(main_quest_no),
		count         = VALUES(count)`

	return gDbe.ModifyN(1, query, userId, mq.MainQuestNo, mq.Count)
}

// SaveMainQuestReward records that the current quest was rewarded and advances
// the row to the next quest (nextQuestNo, count=0, rewarded=1).
//
// Called atomically after item rewards have been written to the items table.
// Must follow DB locking order: items before main_quests (see GO_RULE.md §RDB Locking Order).
// Uses ON DUPLICATE KEY so the first reward also creates the row.
// ModifyN(1): same CLIENT_FOUND_ROWS reasoning as SaveMainQuestProgress.
func SaveMainQuestReward(userId cms.FUserId, nextQuestNo cms.FMainQuestNo) error {
	const query = `
	INSERT INTO main_quests (user_id, main_quest_no, count, rewarded)
	VALUES (?, ?, 0, 1)
	ON DUPLICATE KEY UPDATE
		main_quest_no = VALUES(main_quest_no),
		count         = 0,
		rewarded      = 1`

	return gDbe.ModifyN(1, query, userId, nextQuestNo)
}
