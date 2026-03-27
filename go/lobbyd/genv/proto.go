package genv

// FS1: 이전 프로젝트의 프로토콜 변환 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fs1/cms"
	"fs1/common/container"
	"fs1/proto/co"
	"sort"
	"time"
)

func ToProtoCombatPresets(myCp *FCombatPreset) []co.FCombatPreset {
	dst := make([]co.FCombatPreset, len(myCp.Entries))

	for i := range myCp.Entries {
		dst[i] = myCp.Entries[i].FCombatPreset
	}

	return dst
}

func ToProtoAdv(myAdv *FAdvCommon) co.FAdv {
	curStageNo := cms.AdvStageNoInvalid
	if myAdv.CurrentStageRow != nil {
		curStageNo = myAdv.CurrentStageRow.No
	}

	return co.FAdv{
		Difficulty:        int32(myAdv.Difficulty),
		HighestStageNo:    myAdv.HighestStageNo,
		HighestDifficulty: int32(myAdv.HighestStageDiff),
		HighestStageUs:    cms.FI64Id(myAdv.HighestStageTime.Unix()),
		CurrentStageNo:    curStageNo,
		CurrentStageUs:    cms.FI64Id(myAdv.CurrentStageTime.Unix()),
		AreaFlag:          int8(myAdv.AreaFlag),
		SpawnWaves:        myAdv.CurrentStageSpawns,
	}
}

func ToProtoMadDailyLimits(limit *FMateAdvDropDailyLimit) []co.FMadDailyLimit {
	ret := make([]co.FMadDailyLimit, 0, len(limit.DropCounts))
	for packNo, amount := range limit.DropCounts {
		ret = append(ret, co.FMadDailyLimit{
			PackNo: packNo,
			Amount: int32(amount),
		})
	}
	return ret
}

func ToProtoTalentPresets(src FTalentPresets) []co.FTalentPreset {
	ret := make([]co.FTalentPreset, 0, cms.PresetMax)

	for _, val := range src {
		talentPreset := &co.FTalentPreset{
			Preset:  val.Preset,
			Name:    val.Name,
			Talents: make([]co.FTalent, 0, len(val.Talents)),
		}
		// Array indices do not represent talent slots. Talent slots are defined within a Talent.
		for _, talent := range val.Talents {
			talentPreset.Talents = append(talentPreset.Talents, *talent)
		}
		ret = append(ret, *talentPreset)
	}
	return ret
}

func ToProtoWeaponMastery(myWeaponMastery *FWeaponMastery) []co.FWeaponMasterySlots {
	ret := make([]co.FWeaponMasterySlots, cms.WeaponMasteryTypeMax)

	for i, val := range myWeaponMastery {
		masteryType := cms.EWeaponMasteryType(i)
		ret[masteryType] = co.FWeaponMasterySlots{
			Slots: make([]co.FWeaponMasterySlot, 0, len(myWeaponMastery[masteryType])),
		}
		// Array indices do not represent talent slots. Talent slots are defined within a Talent.
		for _, value := range val {
			ret[masteryType].Slots = append(ret[masteryType].Slots, *value)
		}

		// Sort the slots based on a MasterySlot field.
		sort.Slice(ret[masteryType].Slots, func(i, j int) bool {
			return ret[masteryType].Slots[i].MasterySlot < ret[masteryType].Slots[j].MasterySlot
		})
	}

	return ret
}

func ToProtoMasekiAlchemy(myMa *FMasekiAlchemy) co.FMasekiAlchemy {
	return co.FMasekiAlchemy{
		Grade:          int32(myMa.Grade),
		Lv:             int32(myMa.Lv),
		Step:           int32(myMa.Step),
		CreateFinishUs: cms.FI64Id(myMa.CreateFinishTime.Unix()),
	}
}

func ToProtoEquip(equip *FEquip) []co.FEquipSlot {
	ret := make([]co.FEquipSlot, cms.EquipSlotTypeMax)

	for i, elem := range equip.EquipSlot {
		ret[i] = elem.FEquipSlot
	}
	return ret
}

func ToProtoSkillPresets(mySkills FSkillPresets) []co.FSkillPreset {
	return container.MapToSliceFunc(mySkills, func(elem *co.FSkillPreset) co.FSkillPreset {
		return *elem
	})
}

func ToProtoMasekiPresets(src []FMasekiPresetEntry) []co.FMasekiPreset {
	dst := make([]co.FMasekiPreset, len(src))

	for i := range src {
		dst[i] = src[i].FMasekiPreset
	}

	return dst
}

func ToProtoViewMasekiPresets(src []FMasekiPresetEntry) []co.FViewMasekiPreset {
	dst := make([]co.FViewMasekiPreset, len(src))

	for i := range src {
		slots := make([]co.FOptItem, len(src[i].Slots))
		for j := range src[i].Slots {
			srcItem := src[i].Items[j]
			if srcItem == nil {
				continue
			}
			slots[j] = co.FOptItem{
				No:  srcItem.GetRow().No,
				Opt: srcItem.Opt,
			}
		}
		dst[i] = co.FViewMasekiPreset{
			Preset: src[i].Preset,
			Name:   src[i].Name,
			Slots:  slots,
		}
	}

	return dst
}

func AdToProtoContentTickets(tickets []*FAdTicket) []co.FContentTicket {
	return container.TransformSlice(tickets, func(ticket *FAdTicket) co.FContentTicket {
		return ToProtoContentTicket(ticket)
	})
}

func MapItemProtoToContentTickets(tickets map[cms.FContentTicketNo]*FItemTicket) []co.FContentTicket {
	return container.MapToSliceFunc(tickets, func(ticket *FItemTicket) co.FContentTicket {
		return ToProtoContentTicket(ticket)
	})
}

func ToProtoContentTicket(ticket IContentTicket) co.FContentTicket {
	return co.FContentTicket{
		No:             ticket.GetRow().No,
		Amount:         int32(ticket.GetAmount()),
		MaxAmountBoost: int32(ticket.GetMaxAmountBoost()),
		DurationBoost:  int32(ticket.GetDurationBoost()),
		ConsumedUs:     cms.FI64Id(ticket.GetConsumedTime().Unix()),
		ResetCounter:   int32(ticket.GetResetCounter()),
		ResetUs:        cms.FI64Id(ticket.GetResetTime().Unix()),
	}
}

func ToProtoLvItem(elem *FStackItem) co.FLvItem {
	return co.FLvItem{
		No: elem.Row.No,
		Lv: int32(elem.Lv),
	}
}

func ToProtoAwakEntries(myAwak *FJobAwak) []co.FJobAwakEntry {
	src := myAwak.Entries
	dst := make([]co.FJobAwakEntry, len(src))

	for i, entry := range src {
		dst[i].No = entry.Row.No
		dst[i].IsOpened = entry.IsOpened
	}

	return dst
}

func ToProtoAwakGroups(src []*FJobAwakAttrGroup) []co.FJobAwakAttrGroup {
	dst := make([]co.FJobAwakAttrGroup, len(src))

	for i, group := range src {
		dst[i].No = group.Row.No
		dst[i].Lv = int32(group.Lv)
	}

	return dst
}

func ToProtoMatePresets(src []FMatePresetEntry) []co.FMatePreset {
	dst := make([]co.FMatePreset, len(src))

	for i := range src {
		dst[i] = src[i].FMatePreset
	}

	return dst
}

func ToProtoMates(src FMateItemMap) []co.FMate {
	dst := make([]co.FMate, 0, len(src))

	for k := range src {
		dst = append(dst, src[k].FMate)
	}

	return dst
}

func ToProtoViewMates(src FMateItemMap) []co.FViewMate {
	dst := make([]co.FViewMate, 0, len(src))

	for _, v := range src {
		srcMate := v
		dstMate := co.FViewMate{
			Item: co.FLvItem{
				No: srcMate.Item.Row.No,
				Lv: int32(srcMate.Item.Lv),
			},
			WearingCos:  srcMate.WearingCos,
			SkillSlots:  srcMate.SkillSlots,
			GearLvSlots: srcMate.GearLvSlots,
		}
		dst = append(dst, dstMate)
	}

	return dst
}

func ToProtoTrainings(trainings FDgTrainings) []co.FDgTraining {
	ret := make([]co.FDgTraining, 0)

	for _, cand := range trainings {
		ret = append(ret, *cand)
	}
	return ret
}

func ToProtoFacilities(facilities FDgAntFacilities) []co.FDgFacility {
	ret := make([]co.FDgFacility, 0)

	for _, cand := range facilities {
		ret = append(ret, cand.FDgFacility)
	}
	return ret
}

func ToProtoAccReward(src *FAccReward) co.FAccReward {
	ret := co.FAccReward{
		PackNo:       src.Row.No,
		Point:        int32(src.Point),
		RewardedStep: int32(src.RewardedStep),
		RepeatCount:  src.RepeatCount[:],
	}
	return ret
}

func ToProtoSummonEvents(src *FSummonEvent) []co.FSummonEvent {
	return container.TransformSlice(src.Boards, ToProtoSummonEvent)
}

func ToProtoSummonEvent(src *FSummonEventBoard) co.FSummonEvent {
	return co.FSummonEvent{
		PackNo:     src.Row.No,
		AccReward:  ToProtoAccReward(&src.AccReward),
		Slots:      src.Slots,
		SelectedNo: src.SelectedNo,
	}
}

func ToProtoEvent(src *FEvent) co.FEvent {
	return co.FEvent{
		PackNo:   src.Row.No,
		Summons:  ToProtoSummonEvents(src.Summon),
		Dungeons: ToProtoDgEvent(src.Dungeon),
	}
}

func ToProtoSummonGlobals(src []*FSummonGlobalBoard) []co.FSummonGlobal {
	return container.TransformSlice(src, ToProtoSummonGlobal)
}

func ToProtoSummonGlobal(src *FSummonGlobalBoard) co.FSummonGlobal {
	return co.FSummonGlobal{
		PackNo:     src.Row.No,
		Slots:      src.Slots,
		SelectedNo: src.SelectedNo,
	}
}

func ToProtoQuests(src []*FQuest) []co.FQuest {
	ret := make([]co.FQuest, 0, len(src))
	for _, quest := range src {
		ret = append(ret, co.FQuest{
			No:    quest.QuestNo,
			State: quest.State,
			Count: int32(quest.Count),
		})
	}
	return ret
}

func ToProtoEvents(events map[cms.FEventTemplatePackNo]*FEvent) []co.FEvent {
	ret := make([]co.FEvent, 0, len(events))
	for _, src := range events {
		ret = append(ret, ToProtoEvent(src))
	}
	return ret
}

func ToProtoFestivals(festivals map[cms.FFestivalScheduleNo]*FFestivalSchedule) []co.FFestival {
	ret := make([]co.FFestival, 0, len(festivals))
	for _, cand := range festivals {
		ret = append(ret, co.FFestival{
			FestivalScheduleNo: cand.Row.No,
			Score:              int32(cand.Score),
			RewardedStep:       int32(cand.RewardedStep),
		})
	}
	return ret
}

func ToProtoTrackDiff(trackDiff *FTrackDiff) co.FTrackDiff {
	ret := co.FTrackDiff{}

	if len(trackDiff.Festival.ScheduleMap) > 0 {
		ret.Festival = ToProtoFestivalsFromDiff(trackDiff.Festival)
	}
	if len(trackDiff.Pass.PassMap) > 0 {
		ret.Pass = toProtoPassAccum(trackDiff.Pass)
	}
	if len(trackDiff.QuestGroup.QuestGroupMap) > 0 {
		ret.QuestGroup = ToProtoQuestGroups(trackDiff.QuestGroup.QuestGroupMap)
	}
	if len(trackDiff.PlayTracks) > 0 {
		ret.PlayTrack = ToProtoPlayTracks(trackDiff.PlayTracks)
	}
	if trackDiff.GuideQuest != nil && trackDiff.GuideQuest.Row != nil {
		ret.GuideQuest = ToProtoGuideQuest(trackDiff.GuideQuest)
	}
	if len(trackDiff.HuntWantedQuest.Quests) > 0 {
		ret.HuntWantedQuest = ToProtoHuntWantedQuests(trackDiff.HuntWantedQuest)
	}
	if len(trackDiff.Achievement) > 0 {
		ret.Achievement = ToProtoAchievementsFromDiff(trackDiff.Achievement)
	}

	return ret
}

func ToProtoFestivalsFromDiff(diff *FFestivalDiff) []co.FFestival {
	ret := make([]co.FFestival, 0, len(diff.ScheduleMap))
	for _, cand := range diff.ScheduleMap {
		ret = append(ret, co.FFestival{
			FestivalScheduleNo: cand.Row.No,
			Score:              int32(cand.Score),
			RewardedStep:       int32(cand.RewardedStep),
		})
	}
	return ret
}

func ToProtoPasses(passes map[cms.FPassPackNo]*FPass) []co.FPass {
	ret := make([]co.FPass, 0, len(passes))
	for _, cand := range passes {
		coPass := co.FPass{
			PackNo:         cand.Row.No,
			LastRewardedLv: int32(cand.LastRewardedLv),
			RewardedGroups: cand.RewardedGroups,
			Accum: co.FPassAccum{
				PackNo: cand.Accum.Row.No,
				PassLv: int32(cand.Accum.PassLv),
				Quests: ToProtoQuests(cand.Accum.Quests),
			},
		}
		if cand.Accum.AccReward.Row != nil {
			coPass.Accum.AccReward = ToProtoAccReward(&cand.Accum.AccReward)
		}

		ret = append(ret, coPass)
	}
	return ret
}

func ToProtoQuestGroups(questGroupMap map[cms.FQuestPackNo]*FQuestGroup) []co.FQuestGroup {
	ret := make([]co.FQuestGroup, 0, len(questGroupMap))
	for _, cand := range questGroupMap {
		coQuestGroup := co.FQuestGroup{
			PackNo: cand.Row.No,
			Quests: ToProtoQuests(cand.Quests),
		}
		if cand.AccReward.Row != nil {
			coQuestGroup.AccReward = ToProtoAccReward(&cand.AccReward)
		}
		ret = append(ret, coQuestGroup)
	}
	return ret
}

func toProtoPassAccum(diff *FPassDiff) []co.FPassAccum {
	ret := make([]co.FPassAccum, 0, len(diff.PassMap))
	for _, cand := range diff.PassMap {
		coPass := co.FPassAccum{
			PackNo: cand.Row.No,
			PassLv: int32(cand.PassLv),
			Quests: ToProtoQuests(cand.Quests),
		}

		if cand.AccReward.Row != nil {
			coPass.AccReward = ToProtoAccReward(&cand.AccReward)
		}

		ret = append(ret, coPass)
	}
	return ret
}

func ToProtoPlayTracks(playTracks map[string]int32) []co.FPlayTrack {
	ret := make([]co.FPlayTrack, 0, len(playTracks))
	for k, v := range playTracks {
		ret = append(ret, co.FPlayTrack{
			Key:   k,
			Value: v,
		})
	}
	return ret
}

func ToProtoGuideQuest(guideQuest *FGuideQuest) co.FGuideQuest {
	ret := co.FGuideQuest{}
	if guideQuest != nil && guideQuest.Row != nil {
		ret.No = guideQuest.Row.No
		ret.Count = int32(guideQuest.Count)
		ret.Rewarded = guideQuest.Rewarded
	}
	return ret
}

func ToProtoDayMissions(dayMissions map[cms.FDayMissionPackNo]*FDayMission) []co.FDayMission {
	ret := make([]co.FDayMission, 0, len(dayMissions))
	for _, cand := range dayMissions {
		if cms.IsDayMissionExpiredAt(cand.Row, time.Now(), cand.CreatedDt) {
			continue
		}

		coDayMission := co.FDayMission{
			PackNo:        cand.Row.No,
			Day:           int32(cand.Day),
			ClearRewarded: cand.ClearRewarded,
			CreatedUs:     cms.FI64Id(cand.CreatedDt.Unix()),
		}
		ret = append(ret, coDayMission)
	}

	return ret
}

func ToProtoHuntWantedQuests(huntWantedQuests *FHuntWantedQuests) []co.FHuntWantedQuest {
	ret := make([]co.FHuntWantedQuest, 0, len(huntWantedQuests.Quests))
	for _, cand := range huntWantedQuests.Quests {
		coHuntWantedQuest := co.FHuntWantedQuest{
			No:    cand.Row.No,
			State: cand.State,
			Count: int32(cand.Count),
		}

		ret = append(ret, coHuntWantedQuest)
	}
	return ret
}

func ToProtoAchievements(achievements map[cms.FAchvQuestPackNo]*FAchievement) []co.FAchievement {
	ret := make([]co.FAchievement, 0, len(achievements))
	for _, cand := range achievements {
		coAch := co.FAchievement{
			PackNo: cand.Row.No,
			Quests: make([]co.FAchvQuest, 0, len(cand.Quests)),
		}

		for questNo, achvQuest := range cand.Quests {
			coAch.Quests = append(coAch.Quests, co.FAchvQuest{
				No:    questNo,
				Lv:    int32(achvQuest.Lv),
				Count: int32(achvQuest.Count),
			})
		}

		ret = append(ret, coAch)
	}
	return ret
}

func ToProtoAchievementsFromDiff(achievements map[cms.FAchvQuestPackNo]*FAchievementDiff) []co.FAchievement {
	ret := make([]co.FAchievement, 0, len(achievements))
	for _, cand := range achievements {
		coAch := co.FAchievement{
			PackNo: cand.Row.No,
			Quests: make([]co.FAchvQuest, 0, len(cand.Quests)),
		}

		for questNo, count := range cand.Quests {
			coAch.Quests = append(coAch.Quests, co.FAchvQuest{
				No:    questNo,
				Lv:    1,
				Count: int32(count),
			})
		}

		ret = append(ret, coAch)
	}
	return ret
}

func ToProtoHotDeals(hotDeals map[cms.FHotDealPackNo]*FShopHotDeal) []co.FHotDeal {
	ret := make([]co.FHotDeal, 0, len(hotDeals))
	for _, cand := range hotDeals {
		coHotDeal := co.FHotDeal{
			PackNo:   cand.PackRow.No,
			OpenedNo: cand.OpenedRow.No,
			OpenedUs: cms.FI64Id(cand.OpenedTime.Unix()),
			Bought:   cand.Bought,
		}
		ret = append(ret, coHotDeal)
	}
	return ret
}

func ToProtoDominoDeals(dominoDeals map[cms.FDominoDealPackNo]*FShopDominoDeal) []co.FDominoDeal {
	ret := make([]co.FDominoDeal, 0, len(dominoDeals))
	for _, cand := range dominoDeals {
		coDominoDeal := co.FDominoDeal{
			PackNo:   cand.PackRow.No,
			OpenedUs: cms.FI64Id(cand.OpenedTime.Unix()),
		}
		ret = append(ret, coDominoDeal)
	}
	return ret
}
*/
