package wtrack

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fmt"
	"fs1/cms"
	"fs1/common/num"
	"fs1/common/zapper"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/wdg"
	"fs1/lobbyd/world/witem"
	"fs1/lobbyd/world/wjob"
	"fs1/lobbyd/world/wunlock"
	"fs1/serr"
	"time"

	"github.com/gin-gonic/gin"
)

func Init() {
	buildPlayTrackKeys()

	zapper.Info("Initialized track")
}

func GetTrack(userId cms.FUserId, s *session.FSession) (*genv.FTrack, error) {
	myTrack := genv.NewTrack()
	serverAge := s.Store().User.RegServer.ServerAge
	if err := wdb.GetFestivals(userId, myTrack, serverAge); err != nil {
		return nil, err
	}

	if err := getEvents(userId, myTrack); err != nil {
		return nil, err
	}

	if err := wdb.GetPasses(userId, myTrack); err != nil {
		return nil, err
	}

	if err := wdb.GetQuests(userId, myTrack); err != nil {
		return nil, err
	}

	if err := wdb.GetPlayTracks(userId, myTrack); err != nil {
		return nil, err
	}

	if err := wdb.GetGuideQuest(userId, myTrack); err != nil {
		return nil, err
	}

	if err := wdb.GetDayMissions(userId, myTrack); err != nil {
		return nil, err
	}

	if err := wdb.GetHuntWantedQuests(userId, myTrack); err != nil {
		return nil, err
	}

	if err := wdb.GetAchievements(userId, myTrack); err != nil {
		return nil, err
	}

	return myTrack, nil
}

func AccumulateToDiff(s genv.ISession, trackingType cms.ETrackingType, addCnt int,
	cond1Target, cond2Target int, trackDiff *genv.FTrackDiff) {

	now := time.Now()

	if !cms.IsAccumulatingTrackingType(trackingType) {
		// 구현 실수
		zapper.Error("attempted to accumulate a non-accumulating trackingType (trackingType: %s)", trackingType)
	}

	if questType, ok := cms.MapTrackingTypeToQuestType(trackingType); ok {
		incQuestCountToDiff(s, questType, addCnt, cond1Target, cond2Target, trackDiff)
	}

	if festivalType, ok := cms.MapTrackingTypeToFestivalType(trackingType); ok {
		accumulateToFestivalDiff(s, festivalType, addCnt, trackDiff)
	}

	accumulateToPassDiff(s, trackingType, addCnt, cond1Target, cond2Target, now, trackDiff)

	accumulateToQuestGroupDiff(s, trackingType, addCnt, cond1Target, cond2Target, now, trackDiff)

	accumulateToPlayTrackDiff(s, trackingType, addCnt, cond1Target, cond2Target, trackDiff)

	accumulateToGuideQuestDiff(s, trackingType, addCnt, cond1Target, cond2Target, trackDiff)

	accumulateToHuntWantedQuestDiff(s, trackingType, addCnt, cond1Target, now, trackDiff)

	accumulateToAchievementDiff(s, trackingType, addCnt, cond1Target, cond2Target, now, trackDiff)
}

func IsQuestPackInPeriod(packRow *cms.FQuestPackRow) bool {
	if packRow.ResetCycle != cms.ResetCycleMonthly {
		return true
	}

	return IsMonthlyQuestPackInPeriod(packRow)
}

func IsMonthlyQuestPackInPeriod(packRow *cms.FQuestPackRow) bool {
	if packRow.AvailableDays == 0 {
		return true
	}

	if gconf.CheatBypassMonthlySchedule.Load() {
		return true
	}

	startDay := gconf.ResetCycleDay
	endDay := startDay + int(packRow.AvailableDays) - 1

	var today int
	if gconf.GameRule.UseGmtForMonthDay {
		today = time.Now().UTC().Day()
	} else {
		today = time.Now().Day()
	}
	return today >= startDay && today <= endDay
}

func incQuestCountToDiff(s genv.ISession, qt cms.EQuestType,
	count, cond1, cond2 int, trackDiff *genv.FTrackDiff) {

	// Job quest
	myJob := s.Store().Job
	wjob.IncQuestCountToDiff(myJob.GirlQuestPack, qt, count, cond1, cond2, trackDiff)
	if myJob.LordQuestPack != myJob.GirlQuestPack {
		wjob.IncQuestCountToDiff(myJob.LordQuestPack, qt, count, cond1, cond2, trackDiff)
	}

	// Dungeon quest
	wdg.IncQuestCountToDiff(s.Store().Dungeon, trackDiff.QuestDomain, qt, count, cond1, trackDiff.JobQuest)
}

func accumulateToQuestGroupDiff(s genv.ISession, trackingType cms.ETrackingType,
	added, cond1, cond2 int, now time.Time, trackDiff *genv.FTrackDiff) {

	questType, hasQt := cms.MapTrackingTypeToQuestType(trackingType)

	for _, myQuestGroup := range s.Store().Track.QuestGroupMap {
		var questGroupDiff *genv.FQuestGroup
		oldQuestGroupDiff, hasOldQuestGroupDiff := trackDiff.QuestGroup.QuestGroupMap[myQuestGroup.Row.No]
		if hasOldQuestGroupDiff {
			questGroupDiff = oldQuestGroupDiff
		} else {
			questGroupDiff = genv.NewQuestGroup(myQuestGroup)
		}

		if cms.ShouldReset(myQuestGroup.Row.ResetCycle, questGroupDiff.QuestUpdatedTime, now,
			gconf.ResetCycleHour, gconf.ResetCycleWeekday, gconf.ResetCycleDay) {

			genv.ResetQuestGroup(questGroupDiff)
			questGroupDiff.QuestUpdatedTime = now
		}

		bIsNewDiffAdded := false

		// acc reward
		if myQuestGroup.Row.AccRewardPackNoRow != nil &&
			trackingType == cms.TrackingTypeGetItem &&
			int(myQuestGroup.Row.AccRewardPackNoRow.PointItemNo) == cond1 {
			questGroupDiff.AccReward.Point += added
			if !hasOldQuestGroupDiff {
				bIsNewDiffAdded = true
				trackDiff.QuestGroup.QuestGroupMap[myQuestGroup.Row.No] = questGroupDiff
			}
		}

		// quest
		if hasQt {
			for _, quest := range questGroupDiff.Quests {
				if quest.State != cms.QuestStateInProgress {
					continue
				}

				questRow := cms.Quest[quest.QuestNo]
				if questRow.UsePlayTrack {
					continue
				}

				if questRow.QuestType != questType {
					continue
				}

				if !IsQuestPackInPeriod(questRow.QuestPackNoRow) {
					continue
				}

				if !genv.IsConditionMet(trackingType, questRow.ConditionValue1, questRow.ConditionValue2,
					cond1, cond2) {
					continue
				}

				if quest.Count >= int(questRow.QuestCount) {
					continue
				}

				quest.Count = quest.Count + added
				if quest.Count >= int(questRow.QuestCount) {
					quest.State = cms.QuestStateComplete
					quest.Count = int(questRow.QuestCount)
				}
				questGroupDiff.QuestUpdatedTime = now

				if !hasOldQuestGroupDiff && !bIsNewDiffAdded {
					bIsNewDiffAdded = true
					trackDiff.QuestGroup.QuestGroupMap[myQuestGroup.Row.No] = questGroupDiff
				}
			}
		}
	}
}

func ApplyTrackDiff(s *session.FSession, diff *genv.FTrackDiff) {
	applyFestivalDiff(s, diff.Festival)
	applyQuestDiff(s, diff.QuestDomain, diff.JobQuest)
	applyPassDiff(s, diff.Pass)
	applyQuestGroupDiff(s, diff.QuestGroup)
	applyPlayTrackDiff(s, diff)
	applyGuideQuestDiff(s, diff)
	applyHuntWantedQuestDiff(s, diff)
	applyAchievementDiff(s, diff)
}

func applyQuestDiff(s genv.ISession, qd cms.EQuestDomain, diff *genv.FQuestDiff) {
	// Job quest
	myJob := s.Store().Job
	wjob.ApplyToQuest(myJob, diff)

	// Dungeon quest
	wdg.ApplyToQuest(s.Store().Dungeon, qd, diff)
}

func applyQuestGroupDiff(s genv.ISession, diff *genv.FQuestGroupDiff) {
	track := s.Store().Track
	for _, questGroupDiff := range diff.QuestGroupMap {
		track.QuestGroupMap[questGroupDiff.Row.No] = questGroupDiff
	}
}

func RefreshQuest(userId cms.FUserId, store *genv.FStore) error {
	trackStore := store.Track
	now := time.Now()

	// default quest pack
	for _, packRow := range cms.QuestPack {
		if !packRow.IsDefault {
			continue
		}

		if !wunlock.IsQuestPackUnlocked(packRow, store) {
			continue
		}

		if _, ok := trackStore.QuestGroupMap[packRow.No]; !ok {
			newQuest := genv.NewDefaultQuestGroup(packRow)
			if err := wdb.InsertQuest(userId, newQuest); err != nil {
				return err
			}
			trackStore.QuestGroupMap[packRow.No] = newQuest
		}
	}

	// day mission
	for _, packRow := range cms.DayMissionPack {
		// unlock
		if !wunlock.IsDayMissionUnlocked(packRow, store) {
			continue
		}

		// check if it is expired
		dayMission, ok := trackStore.DayMissionMap[packRow.No]
		createdDt := now
		if ok {
			createdDt = dayMission.CreatedDt
		}
		if cms.IsDayMissionExpiredAt(packRow, now, createdDt) {
			continue
		}

		// build changes
		var dbDayMission *genv.FDayMission
		var questPackRowToAdd *cms.FQuestPackRow
		if !ok {
			dbDayMission = genv.NewDefaultDayMission(packRow)
			questPackRowToAdd = packRow.DayMissionNoRows[0].QuestPackNoRow
		} else {
			if int32(dayMission.Day) < packRow.DayMissionNoRows[len(packRow.DayMissionNoRows)-1].Day {
				if cms.ShouldReset(cms.ResetCycleDaily, dayMission.DayAddedTime, now,
					gconf.ResetCycleHour, gconf.ResetCycleWeekday, gconf.ResetCycleDay) {

					dbDayMission = &genv.FDayMission{
						Row:           packRow,
						Day:           dayMission.Day + 1,
						DayAddedTime:  now,
						ClearRewarded: dayMission.ClearRewarded,
						CreatedDt:     dayMission.CreatedDt,
					}
					questPackRowToAdd = packRow.DayMissionNoRows[dayMission.Day].QuestPackNoRow
				}
			}
		}

		// update
		if questPackRowToAdd != nil {
			newQuest := genv.NewDefaultQuestGroup(questPackRowToAdd)
			if err := wdb.InsertDayMissionQuest(userId, newQuest, dbDayMission); err != nil {
				return err
			}
			trackStore.DayMissionMap[packRow.No] = dbDayMission
			trackStore.QuestGroupMap[questPackRowToAdd.No] = newQuest
		}
	}

	// remove expired day mission quest
	for _, myQuestGroup := range trackStore.QuestGroupMap {
		if myQuestGroup.Row.DayMissionPackNoRow == nil {
			continue
		}

		dayMission, ok := trackStore.DayMissionMap[myQuestGroup.Row.DayMissionPackNoRow.No]
		if !ok || cms.IsDayMissionExpiredAt(myQuestGroup.Row.DayMissionPackNoRow, now, dayMission.CreatedDt) {
			if err := wdb.DeleteQuest(userId, myQuestGroup.Row.No); err != nil {
				return err
			}
			delete(trackStore.QuestGroupMap, myQuestGroup.Row.No)
		}
	}

	// quest reset cycle 적용
	for _, myQuestGroup := range trackStore.QuestGroupMap {
		if cms.ShouldReset(myQuestGroup.Row.ResetCycle, myQuestGroup.QuestUpdatedTime,
			now, gconf.ResetCycleHour, gconf.ResetCycleWeekday, gconf.ResetCycleDay) {

			genv.ResetQuestGroup(myQuestGroup)
			myQuestGroup.QuestUpdatedTime = now
		}
	}

	return nil
}

func PrepareGetAccReward(accReward *genv.FAccReward, c *gin.Context,
	s *session.FSession, itemDiff *genv.FItemDiff) (*genv.FAccReward, *serr.FError) {

	// make copy
	resAccReward := *accReward

	// calculate new one
	clacAccRewardStep(&resAccReward)

	hasReward := false
	for i, row := range accReward.Row.AccRewardNoRows {
		step := i + 1

		if row.UseRepeat {
			repeatIndex := row.RepeatIndex
			repeatCount := resAccReward.RepeatCount[repeatIndex] - accReward.RepeatCount[repeatIndex]
			if repeatCount <= 0 {
				continue
			}

			witem.IncItemGroupToDiff(s, &genv.FItem{
				Row:    row.ItemNoRow,
				Amount: int(row.Amount * repeatCount),
			}, itemDiff)
			hasReward = true
			continue
		}

		if accReward.RewardedStep >= step {
			continue
		}
		if resAccReward.RewardedStep < step {
			break
		}

		witem.IncItemGroupToDiff(s, &genv.FItem{
			Row:    row.ItemNoRow,
			Amount: int(row.Amount),
		}, itemDiff)
		hasReward = true
	}

	if !hasReward {
		return nil, serr.New(serr.CodeNoRewardToGet, nil)
	}

	if err := witem.ValidateDiff(c, s, itemDiff); err != nil {
		return nil, err
	}

	return &resAccReward, nil
}

// returns rewarded step or rewarding step and repeat count if it is repeating reward
// for logging
func RetrieveLatestAccReward(accReward *genv.FAccReward) (int, int) {
	step := accReward.RewardedStep
	maxStep := len(accReward.Row.AccRewardNoRows)
	if step >= maxStep {
		row := accReward.Row.AccRewardNoRows[maxStep-1]
		if row.UseRepeat {
			return step, int(accReward.RepeatCount[row.RepeatIndex])
		} else {
			return step, 0
		}
	}
	if step == 0 {
		row := accReward.Row.AccRewardNoRows[0]
		if row.UseRepeat && accReward.RepeatCount[row.RepeatIndex] > 0 {
			return 1, int(accReward.RepeatCount[row.RepeatIndex])
		} else {
			return 0, 0
		}
	}

	row := accReward.Row.AccRewardNoRows[step-1]
	nextRow := accReward.Row.AccRewardNoRows[step]
	if nextRow.UseRepeat && accReward.RepeatCount[nextRow.RepeatIndex] > 0 {
		return step + 1, int(accReward.RepeatCount[nextRow.RepeatIndex])
	}

	if row.UseRepeat {
		return step, int(accReward.RepeatCount[row.RepeatIndex])
	} else {
		return step, 0
	}
}

func SetQuestAccRewarded(s *session.FSession, questPackNo cms.FQuestPackNo,
	accReward *genv.FAccReward) {

	trackStore := s.Store().Track
	questGroup, ok := trackStore.QuestGroupMap[questPackNo]
	if !ok {
		return
	}

	questGroup.AccReward = *accReward
}

func clacAccRewardStep(accReward *genv.FAccReward) {
	remainingPoint := 0
	rewardedStep := 0

	for i, row := range accReward.Row.AccRewardNoRows {
		if row.UseRepeat {
			repeatCount := num.Min(int(row.RepeatLimit), remainingPoint/int(row.Lv))
			if repeatCount == 0 {
				break
			}

			accReward.RepeatCount[row.RepeatIndex] = int32(repeatCount)
			if repeatCount < int(row.RepeatLimit) {
				break
			}

			rewardedStep = i + 1
			remainingPoint -= repeatCount * int(row.Lv)
			continue
		}

		if int(row.Lv) > accReward.Point {
			break
		}

		remainingPoint = accReward.Point - int(row.Lv)
		rewardedStep = i + 1
	}

	accReward.RewardedStep = rewardedStep
}

func ApplyQuestGroup(s *session.FSession, questGroup *genv.FQuestGroup) {
	trackStore := s.Store().Track
	questGroupRow := questGroup.Row
	trackStore.QuestGroupMap[questGroupRow.No] = questGroup
}

func RewardDayMission(s *session.FSession, dayMissionPackNo cms.FDayMissionPackNo) {
	trackStore := s.Store().Track
	dayMission, ok := trackStore.DayMissionMap[dayMissionPackNo]
	if !ok {
		return
	}
	dayMission.ClearRewarded = true
}

func IsQuestGroupQuestCompleted(s *session.FSession, questPackRow *cms.FQuestPackRow,
	questRow *cms.FQuestRow, now time.Time) *serr.FError {

	err := fmt.Errorf("quest is incomplete (questPackNo: %d, questNo: %d)",
		questPackRow.No, questRow.No)

	if questRow.UsePlayTrack {
		return IsPlayTrackQuestCompleted(s, questRow.QuestType, questRow.QuestCount,
			questRow.ConditionValue1, questRow.ConditionValue2)
	}

	if cms.IsAccumulatingQuestType(questRow.QuestType) {
		trackStore := s.Store().Track
		questGroup, ok := trackStore.QuestGroupMap[questPackRow.No]
		if !ok {
			return serr.New(serr.CodeInvalidParam, err)
		}
		if cms.ShouldReset(questGroup.Row.ResetCycle, questGroup.QuestUpdatedTime, now,
			gconf.ResetCycleHour, gconf.ResetCycleWeekday, gconf.ResetCycleDay) {
			return serr.New(serr.CodeResetByCycle, err)
		}

		var myQuest *genv.FQuest
		for _, quest := range questGroup.Quests {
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

		return nil // ok

	} else {
		if CanRewardQuestInProgress(s, questRow.QuestType, questRow.QuestCount,
			questRow.ConditionValue1, questRow.ConditionValue2, questPackRow.No) {
			return nil // ok
		} else {
			return serr.New(serr.CodeQuestIncomplete, err)
		}
	}
}

func GetNonAccumulatingValue(s *session.FSession, trackingType cms.ETrackingType,
	cond1, cond2 int32, questPackNo cms.FQuestPackNo) (int32, bool) {

	trackStore := s.Store().Track
	heroStore := s.Store().User
	jobStore := s.Store().Job
	myInven := s.Store().Inven
	myLumi := s.Store().User.Lumi
	mateReg := s.Store().MateReg

	switch trackingType {
	case cms.TrackingTypeHeroLv:
		return heroStore.LvRow.Lv, true
	case cms.TrackingTypeDarkLv:
		return int32(heroStore.DarkLv), true
	case cms.TrackingTypeOpenAllJa:
		if wjob.HasAwakAllOpenedSlots(s.Store().JobAwak) {
			return 1, true
		} else {
			return 0, true
		}
	case cms.TrackingTypeAccEnchantJa:
		return int32(s.Store().JobAwak.EnchantCount), true
	case cms.TrackingTypeCompleteQuestPack:
		questPackRow := cms.QuestPack[questPackNo]
		if questPackRow == nil {
			return 0, false
		}
		questGroup, ok := trackStore.QuestGroupMap[questPackNo]
		if !ok || len(questGroup.Quests) == 0 {
			return 0, false
		}
		sum := int32(0)
		for _, quest := range questGroup.Quests {
			questRow := cms.Quest[quest.QuestNo]
			if questRow.QuestType != cms.QuestTypeCompleteQuestPack &&
				quest.State == cms.QuestStateRewarded {
				sum++
			}
		}
		return sum, true
	// TODO: cms.CanGoToStageOfDifficulty 으로 변경. 클라는 CanGoStageOfDifficulty. 이름도 똑같이 변경
	case cms.TrackingTypeStageClear:
		return getNonAccumulatingValueOfAdv(&s.Store().Adv.FAdvCommon, cond1, cond2)
	case cms.TrackingTypeMateStageClear:
		return getNonAccumulatingValueOfAdv(&mateReg.Adv.FAdvCommon, cond1, cond2)
	case cms.TrackingTypeSelectJob:
		return max(jobStore.GirlJobRow.JobStepIndex, jobStore.LordJobRow.JobStepIndex), true
	case cms.TrackingTypeStatGachaLv:
		if cms.IsLumiType(cms.FStatGachaPackNo(cond1)) {
			return cms.GetLumiLvByExp(int(myLumi.Exp)).Lv, true
		}
		return 0, true
	case cms.TrackingTypeStatGachaAttrGrade:
		cnt := int32(0)
		if cms.IsLumiType(cms.FStatGachaPackNo(cond1)) {
			for _, preset := range myLumi.Presets {
				for _, slot := range preset.Slots {
					if int32(slot.Grade) >= cond2 {
						cnt++
					}
				}
			}
		}
		return cnt, true
	case cms.TrackingTypeCombatPower:
		return int32(heroStore.CombatPower()), true
	case cms.TrackingTypeWeaponMasteryStep:
		return heroStore.WeaponMastery.GetMasteryLargestStep(cms.EWeaponMasteryType(cond1)), true
	case cms.TrackingTypeEquipSkillGrade:
		count := int32(0)
		for _, preset := range *heroStore.SkillPresets {
			for _, skillItemNo := range preset.Slots {
				item := myInven.MapBySkillItemNo[skillItemNo]
				stackItem := item.ToStackItem()
				if stackItem == nil {
					continue
				}
				skillItemRow := stackItem.GetRow().SkillItemNoRow
				if skillItemRow == nil {
					continue
				}
				grade := int32(skillItemRow.ItemNoRow.ItemGrade)
				if grade >= cond2 {
					switch cond1 {
					case 1:
						count++
					case 2:
						if skillItemRow.SkillCategoryType == cms.SkillCategoryTypePublic {
							count++
						}
					case 3:
						if skillItemRow.SkillCategoryType == cms.SkillCategoryTypeMagic {
							count++
						}
					case 4:
						if skillItemRow.SkillCategoryType == cms.SkillCategoryTypePhysical {
							count++
						}
					}
				}
			}
		}
		return count, true
	case cms.TrackingTypeSkillAuto:
		return 1, true
	case cms.TrackingTypeStanceChange:
		return 1, true
	case cms.TrackingTypeTalentAutoGrade:
		autoCfgs := heroStore.TalentStatus.PresetInfo.AutoCfgs
		if autoCfgs == nil {
			zapper.Warn("GetNonAccumulatingValue", "UserId", s.NumUserId(),
				"TrackingType", trackingType.String())
			return 0, true
		}
		return int32(autoCfgs.Grade), true
	case cms.TrackingTypeMateSkillAuto:
		return 1, true
	case cms.TrackingTypeHeroMove:
		return 1, true
	case cms.TrackingTypeMatePlacement:
		for _, preset := range mateReg.Presets {
			for _, mateNo := range preset.GirlSlots {
				if mateNo != cms.MateNoInvalid {
					return 1, true
				}
			}
			for _, mateNo := range preset.LordSlots {
				if mateNo != cms.MateNoInvalid {
					return 1, true
				}
			}
		}
		return 0, true
	case cms.TrackingTypeGuildJoin:
		if s.Store().User.UserGuild.GuildId.IsInvalid() {
			return 0, true
		}
		return 1, true
	case cms.TrackingTypeInviteFriend:
		return int32(len(s.Store().CheckIn.Friends)), true
	case cms.TrackingTypeInvitedFriendLv:
		count := int32(0)
		friends := s.Store().CheckIn.Friends
		for i := range s.Store().CheckIn.Friends {
			if friends[i].Lv >= cond1 {
				count++
			}
		}
		return count, true
	case cms.TrackingTypeSummonWeaponLv:
		return int32(genv.GetWasSummonLv(s, cms.SummonCategoryTypeSummonWeapon)), true
	case cms.TrackingTypeSummonArmorLv:
		return int32(genv.GetWasSummonLv(s, cms.SummonCategoryTypeSummonArmor)), true
	case cms.TrackingTypeSummonSkillLv:
		return int32(genv.GetWasSummonLv(s, cms.SummonCategoryTypeSummonSkill)), true
	case cms.TrackingTypeSummonRelicLv:
		return int32(genv.GetWasSummonLv(s, cms.SummonCategoryTypeSummonRelic)), true
	}

	return 0, false
}

func CanRewardQuestInProgress(s *session.FSession, questType cms.EQuestType, count int32,
	cont1, cont2 int32, questPackNo cms.FQuestPackNo) bool {

	trackingType, ok := cms.MapQuestTypeToTrackingType(questType)
	if !ok {
		return false
	}

	value, isNonAccumulating := GetNonAccumulatingValue(s, trackingType, cont1, cont2, questPackNo)
	if !isNonAccumulating {
		return false
	}

	return value >= count
}

// stage clear 은 완료된 스테이지면 1 반환, 아니면 0 반환
func getNonAccumulatingValueOfAdv(advStore *genv.FAdvCommon, cond1, cond2 int32) (int32, bool) {
	cleared := int32(0)
	if advStore.HighestStageDiff < int(cond1) {
		return 0, true
	}
	if advStore.HighestStageDiff > int(cond1) {
		return 1, true
	}
	highestStageRow := cms.AdvStage[advStore.HighestStageNo]
	lastIdx := len(highestStageRow.AdvWaveNoRows) - 1
	if lastIdx < 0 {
		return 0, true
	}
	if highestStageRow.AdvWaveNoRows[lastIdx].No >= cms.FAdvWaveNo(cond2) {
		cleared = 1
	}
	return cleared, true
}
*/
