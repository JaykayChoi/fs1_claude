package wtrack

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/witem"
	"fs1/lobbyd/world/wunlock"
	"time"
)

func RefreshAchievements(userId cms.FUserId, store *genv.FStore) error {
	trackStore := store.Track
	now := time.Now()

	for _, ach := range trackStore.AchievementMap {
		if cms.IsAchievementExpiredAt(ach.Row, now) {
			delete(trackStore.AchievementMap, ach.Row.No)
		}
	}

	for _, packRow := range cms.AchvQuestPack {
		if !packRow.IsDefault {
			continue
		}

		// unlock
		if !wunlock.IsAchievementUnlocked(packRow, store) {
			continue
		}

		if _, ok := trackStore.AchievementMap[packRow.No]; !ok {
			ach := genv.NewDefaultAchievement(packRow)
			if err := wdb.InsertAchievement(userId, ach); err != nil {
				return err
			}
			trackStore.AchievementMap[packRow.No] = ach
		}

		if cms.ShouldReset(packRow.ResetCycle, trackStore.AchievementMap[packRow.No].LastUpdatedTime,
			now, gconf.ResetCycleHour, gconf.ResetCycleWeekday, gconf.ResetCycleDay) {

			trackStore.AchievementMap[packRow.No].Quests = make(map[cms.FAchvQuestNo]*genv.FAchievementQuest)
			trackStore.AchievementMap[packRow.No].LastUpdatedTime = now
		}
	}

	return nil
}

func accumulateToAchievementDiff(s genv.ISession, trackingType cms.ETrackingType,
	added, cond1, cond2 int, now time.Time, trackDiff *genv.FTrackDiff) {

	questType, ok := cms.MapTrackingTypeToQuestType(trackingType)
	if !ok {
		return
	}

	trackStore := s.Store().Track
	invenStore := s.Store().Inven
	for _, ach := range trackStore.AchievementMap {
		if cms.ShouldReset(ach.Row.ResetCycle, ach.LastUpdatedTime,
			now, gconf.ResetCycleHour, gconf.ResetCycleWeekday, gconf.ResetCycleDay) {

			ach.Quests = make(map[cms.FAchvQuestNo]*genv.FAchievementQuest)
			ach.LastUpdatedTime = now
		}

		for _, achvQuestRow := range ach.Row.AchvQuestNoRows {
			if achvQuestRow.UsePlayTrack {
				continue
			}

			if achvQuestRow.QuestType != questType {
				continue
			}

			if !genv.IsConditionMet(trackingType, achvQuestRow.ConditionValue1,
				achvQuestRow.ConditionValue2, cond1, cond2) {
				continue
			}

			if achvQuestRow.UseLock {
				if !witem.HasContract(invenStore, ach.Row.ItemNoRow.No) {
					continue
				}
			}

			oldCount := 0
			oldAchQuest, ok := trackStore.AchievementMap[ach.Row.No].Quests[achvQuestRow.No]
			if ok {
				oldCount = oldAchQuest.Count
			}
			oldDiff, oldDiffOk := trackDiff.Achievement[ach.Row.No]
			if oldDiffOk {
				oldDiffQuestCount, ok := oldDiff.Quests[achvQuestRow.No]
				if ok {
					oldCount = oldDiffQuestCount
				}
			}

			if oldCount >= int(achvQuestRow.MaxCount) {
				continue
			}

			newCount := oldCount + added
			if newCount > int(achvQuestRow.MaxCount) {
				newCount = int(achvQuestRow.MaxCount)
			}

			if !oldDiffOk {
				trackDiff.Achievement[ach.Row.No] = &genv.FAchievementDiff{
					Row:             ach.Row,
					Quests:          make(map[cms.FAchvQuestNo]int),
					LastUpdatedTime: now,
				}
			}
			trackDiff.Achievement[ach.Row.No].Quests[achvQuestRow.No] = newCount
		}
	}
}

func applyAchievementDiff(s genv.ISession, diff *genv.FTrackDiff) {
	trackStore := s.Store().Track
	for _, achDiff := range diff.Achievement {
		ach, ok := trackStore.AchievementMap[achDiff.Row.No]
		if !ok {
			ach = genv.NewDefaultAchievement(achDiff.Row)
			trackStore.AchievementMap[ach.Row.No] = ach
		}
		ach.LastUpdatedTime = achDiff.LastUpdatedTime

		for achvQuestNo, achvQuestCount := range achDiff.Quests {
			achvQuest, ok := ach.Quests[achvQuestNo]
			if !ok {
				achvQuest = &genv.FAchievementQuest{
					Row:   cms.AchvQuest[achvQuestNo],
					Lv:    1,
					Count: 0,
				}
				ach.Quests[achvQuestNo] = achvQuest
			}
			achvQuest.Count = achvQuestCount
		}
		trackStore.AchievementDirtyFlag = true
	}
}

func RewardAchievement(s genv.ISession, packNo cms.FAchvQuestPackNo,
	questNo cms.FAchvQuestNo, newLv int, now time.Time) {

	trackStore := s.Store().Track
	ach, ok := trackStore.AchievementMap[packNo]
	if !ok {
		zapper.Error("RewardAchievement: achievement not found",
			"AccountId", s.NumAccountId(),
			"UserId", s.NumUserId(),
			"packNo", packNo.String(),
			"questNo", questNo.String())
		return
	}

	achvQuest, ok := ach.Quests[questNo]
	if !ok {
		achvQuest = &genv.FAchievementQuest{
			Row:   cms.AchvQuest[questNo],
			Lv:    1,
			Count: 0,
		}
		ach.Quests[questNo] = achvQuest
	}
	achvQuest.Lv = newLv
	ach.LastUpdatedTime = now
}
*/
