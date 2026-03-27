package wtrack

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fmt"
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/session"
	"fs1/lobbyd/social/ranking"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/wunlock"
	"fs1/serr"
	"time"
)

func accumulateToPassDiff(s genv.ISession, trackingType cms.ETrackingType, added, cond1, cond2 int,
	now time.Time, trackDiff *genv.FTrackDiff) {

	passType, hasPt := cms.MapTrackingTypeToPassType(trackingType)
	questType, hasQt := cms.MapTrackingTypeToQuestType(trackingType)

	if !hasPt && !hasQt {
		return
	}

	RefreshPass(s.UserId(), s.Store())

	myPassMap := s.Store().Track.PassMap
	invenStore := s.Store().Inven
	for _, myPass := range myPassMap {
		var passDiff *genv.FPassAccum
		oldPassDiff, hasOldPassDiff := trackDiff.Pass.PassMap[myPass.Row.No]
		if hasOldPassDiff {
			passDiff = oldPassDiff
		} else {
			passDiff = genv.NewPassAccum(&myPass.Accum)
		}

		if myPass.Row.QuestPackNoRow != nil {
			if cms.ShouldReset(myPass.Row.QuestPackNoRow.ResetCycle, passDiff.QuestUpdatedTime, now,
				gconf.ResetCycleHour, gconf.ResetCycleWeekday, gconf.ResetCycleDay) {

				genv.ResetQuestsForPass(passDiff)
				passDiff.QuestUpdatedTime = now
			}
		}

		bIsNewPassDiffAdded := false

		// acc reward
		if hasPt {
			if accumulatePassAccReward(myPass.Row, passType, added, cond1, passDiff) {
				if !hasOldPassDiff {
					bIsNewPassDiffAdded = true
					trackDiff.Pass.PassMap[passDiff.Row.No] = passDiff
				}
			}
		}

		// quest
		if hasQt {
			for _, passQuestDiff := range passDiff.Quests {
				if passQuestDiff.State != cms.QuestStateInProgress {
					continue
				}

				questRow := cms.Quest[passQuestDiff.QuestNo]
				if questRow.UsePlayTrack {
					continue
				}

				if questRow.QuestType != questType {
					continue
				}

				if questRow.UnlockItemNoRow != nil {
					if _, ok := invenStore.MapByItemNo[questRow.UnlockItemNo]; !ok {
						continue
					}
				}

				if !genv.IsConditionMet(trackingType, questRow.ConditionValue1, questRow.ConditionValue2,
					cond1, cond2) {
					continue
				}

				if passQuestDiff.Count >= int(questRow.QuestCount) {
					continue
				}

				passQuestDiff.Count = passQuestDiff.Count + added
				if passQuestDiff.Count >= int(questRow.QuestCount) {
					passQuestDiff.State = cms.QuestStateComplete
					passQuestDiff.Count = int(questRow.QuestCount)
				}
				passDiff.QuestUpdatedTime = now

				if !hasOldPassDiff && !bIsNewPassDiffAdded {
					bIsNewPassDiffAdded = true
					trackDiff.Pass.PassMap[passDiff.Row.No] = passDiff
				}
			}
		}
	}
}

func accumulatePassAccReward(passPackRow *cms.FPassPackRow, passType cms.EPassType,
	added, cond int, passDiff *genv.FPassAccum) bool {

	if passPackRow.PassType != passType {
		return false
	}

	if passType == cms.PassTypeSpendItem || passType == cms.PassTypeGetItem {
		if int(passPackRow.PointItemNo) != cond {
			return false
		}
	} else {
		// 구현되어 있지 않은 조건
		return false
	}

	passDiff.PassLv += added
	passDiff.AccReward.Point += added
	return true
}

func RefreshPass(userId cms.FUserId, store *genv.FStore) error {
	// remove expired passes
	myTrack := store.Track
	for _, myPass := range myTrack.PassMap {
		if cms.IsPassExpired(myPass.Row) {
			delete(myTrack.PassMap, myPass.Row.No)
		} else if myPass.Row.QuestPackNoRow != nil {
			// quest reset cycle 적용
			if cms.ShouldReset(myPass.Row.QuestPackNoRow.ResetCycle, myPass.Accum.QuestUpdatedTime,
				time.Now(), gconf.ResetCycleHour, gconf.ResetCycleWeekday, gconf.ResetCycleDay) {

				// db update 는 굳이 하지 않는다
				genv.ResetQuestsForPass(&myPass.Accum)
			}
		}
	}

	// add playable new passes
	for _, packRow := range cms.PassPack {
		if cms.IsPassExpired(packRow) {
			continue
		}

		if packRow.UiStyle != cms.PassUiStyleEvent && !wunlock.IsPassBannerPortalUnlocked(store) {
			continue
		}

		if packRow.EventTemplatePackNoRow != nil {
			if !wunlock.IsEventUnlocked(packRow.EventTemplatePackNoRow, store) {
				continue
			}
		}

		if _, ok := myTrack.PassMap[packRow.No]; !ok {
			myPass := genv.NewDefaultPass(packRow)
			if err := wdb.InsertPass(userId, myPass); err != nil {
				return err
			}
			myTrack.PassMap[packRow.No] = myPass
		}
	}

	// quest reset cycle 적용
	for _, myPass := range myTrack.PassMap {
		if myPass.Row.QuestPackNoRow != nil {
			if cms.ShouldReset(myPass.Row.QuestPackNoRow.ResetCycle, myPass.Accum.QuestUpdatedTime,
				time.Now(), gconf.ResetCycleHour, gconf.ResetCycleWeekday, gconf.ResetCycleDay) {

				genv.ResetQuestsForPass(&myPass.Accum)
				myPass.Accum.QuestUpdatedTime = time.Now()
			}
		}
	}

	return nil
}

func RegisterPassRanking(
	s *session.FSession, eventTemplatePackRow *cms.FEventTemplatePackRow, score int) error {
	myHero := s.Store().Hero

	// 랭킹 등록이 안 된 상태라면 무시
	if !myHero.IsRegisteredRanking() {
		return nil
	}

	if eventTemplatePackRow.PassRankingPackNoRow == nil {
		return nil
	}

	if score > ranking.GMaxOriScoreForSoftTieBreak {
		zapper.Error("Pass score is too high", "AccountId", s.NumAccountId(),
			"UserId", s.NumUserId(), "ServerId", s.NumServerId(),
			"Score", score)
	}

	userId := s.UserId()
	endDate := eventTemplatePackRow.ExpireDate

	// 정산까지 몇 초나 남았는지 계산하여 시간 점수로 사용 (2초 precision)
	remainSeconds := int(time.Until(endDate).Seconds() / 2)

	// 레디스에 등록
	resetCount := genv.GResetCounter(eventTemplatePackRow.ResetContent)
	ranking.SaveEvent(s, eventTemplatePackRow.PassRankingPackNoRow.RankingType,
		score, remainSeconds, resetCount)

	// RDB ranking_rewards 에 insert
	wdb.InsertIgnoreRankingReward(userId, eventTemplatePackRow.PassRankingPackNo)

	return nil
}

func IsShopInPassPeriod(row *cms.FShopRow, myTrack *genv.FTrack) bool {
	now := time.Now()
	if now.After(row.GoodsExpireDate) {
		return false
	}

	groupRow := row.PassGroupNoRow
	return !cms.IsPassExpired(groupRow.PassPackNoRow)
}

func ApplyPassAccum(s genv.ISession, passPackNo cms.FPassPackNo, passAccum *genv.FPassAccum) {
	track := s.Store().Track
	myPass, ok := track.PassMap[passPackNo]
	if !ok {
		return
	}
	myPass.Accum = *passAccum
}

func SetPassRewarded(s genv.ISession, passPackNo cms.FPassPackNo,
	lastRewardedLv int, groups []cms.FPassGroupNo) {

	track := s.Store().Track
	myPass, ok := track.PassMap[passPackNo]
	if !ok {
		return
	}
	myPass.LastRewardedLv = lastRewardedLv
	myPass.RewardedGroups = groups
}

func SetPassAccRewarded(s genv.ISession, passPackNo cms.FPassPackNo,
	accReward *genv.FAccReward) {

	track := s.Store().Track
	myPass, ok := track.PassMap[passPackNo]
	if !ok {
		return
	}
	myPass.Accum.AccReward = *accReward
}

func IsRewardedGroup(s genv.ISession, passPackNo cms.FPassPackNo,
	groupNo cms.FPassGroupNo) bool {

	track := s.Store().Track
	myPass, ok := track.PassMap[passPackNo]
	if !ok {
		return false
	}
	for _, group := range myPass.RewardedGroups {
		if group == groupNo {
			return true
		}
	}
	return false
}

func applyPassDiff(s genv.ISession, diff *genv.FPassDiff) {
	track := s.Store().Track
	for _, passDiff := range diff.PassMap {
		myPass, ok := track.PassMap[passDiff.Row.No]
		if !ok {
			myPass = genv.NewDefaultPass(passDiff.Row)
			track.PassMap[passDiff.Row.No] = myPass
		}
		myPass.Accum = *passDiff
	}
}

func IsPassQuestCompleted(s *session.FSession, passPackNo cms.FPassPackNo,
	questRow *cms.FQuestRow, now time.Time) *serr.FError {

	err := fmt.Errorf("quest is incomplete (passPackNo: %d, questNo: %d)",
		passPackNo, questRow.No)

	if questRow.UsePlayTrack {
		return IsPlayTrackQuestCompleted(s, questRow.QuestType, questRow.QuestCount,
			questRow.ConditionValue1, questRow.ConditionValue2)
	}

	if cms.IsAccumulatingQuestType(questRow.QuestType) {
		trackStore := s.Store().Track
		myPass, ok := trackStore.PassMap[passPackNo]
		if !ok {
			return serr.New(serr.CodePassExpired, err)
		}
		var myQuest *genv.FQuest
		for _, quest := range myPass.Accum.Quests {
			if quest.QuestNo == questRow.No {
				myQuest = quest
				break
			}
		}
		if myQuest == nil {
			return serr.New(serr.CodeInvalidParam, err)
		}
		if myQuest.State != cms.QuestStateComplete {
			return serr.New(serr.CodeQuestIncomplete, err)
		}

		if cms.ShouldReset(myPass.Row.QuestPackNoRow.ResetCycle, myPass.Accum.QuestUpdatedTime, now,
			gconf.ResetCycleHour, gconf.ResetCycleWeekday, gconf.ResetCycleDay) {
			return serr.New(serr.CodeResetByCycle, err)
		}

		return nil // ok
	} else {
		if !CanRewardQuestInProgress(s, questRow.QuestType, questRow.QuestCount,
			questRow.ConditionValue1, questRow.ConditionValue2, cms.QuestPackNoInvalid) {
			return serr.New(serr.CodeQuestIncomplete, err)
		}

		return nil // ok
	}
}
*/
