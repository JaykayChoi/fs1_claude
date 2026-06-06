package genv

import "fs1/cms"

// FMainQuest is the per-user main quest progress held in the session store.
// Loaded lazily on the first mainquest/status call; nil means not yet loaded.
//
// The DB table main_quests has PRIMARY KEY (user_id), meaning one row per user
// tracking the current (or most recently completed) quest step. This mirrors
// the guide_quest pattern: a single linear progression, not a per-instance table.
//
// Lifecycle:
//   - First load (no DB row): NewMainQuest() starts at No=1, Count=0, Rewarded=false.
//   - After reward: MainQuestNo advances to next, Count resets to 0, Rewarded=true.
//   - Production quests: Count increments via wmainquest.OnFacilityProduced.
//   - HasItem quests:    Count is a snapshot; completion checked at reward time.
type FMainQuest struct {
	// MainQuestNo is the CMS no of the current quest in progress (or most recently rewarded).
	// A value of 0 means all quests have been completed.
	MainQuestNo cms.FMainQuestNo
	// Count is the accumulation counter toward QuestCount.
	// For HasItem quests this field is unused at runtime — completion is a live
	// snapshot check against inventory (not an accumulated counter).
	Count int32
	// Rewarded is true when the reward for MainQuestNo has already been claimed.
	// The client must call mainquest/reward to claim; this flag prevents double-claim.
	Rewarded bool
}

// NewMainQuest returns the default FMainQuest for a brand-new user who has no DB row yet.
// Quest progression starts at No=1 with no accumulated count and no reward claimed.
func NewMainQuest() *FMainQuest {
	return &FMainQuest{
		MainQuestNo: cms.FMainQuestNo(1),
	}
}
