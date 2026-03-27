package ranking

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fmt"
	"fs1/cms"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/wredis"
	"fs1/proto/gm"
)

func GmPunishAll(userId cms.FUserId, serverId cms.FServerId) []gm.FPunishRankingResult {
	results := make([]gm.FPunishRankingResult, cms.RankingTypeMax)
	for rtype := range cms.RankingTypeMax {
		results[rtype].RankingType = rtype
	}

	// process for all ranking types

	// RankingTypeStage: if fails, don't coninue with other rankings
	res := &results[cms.RankingTypeStage]

	player, err := wredis.GetAdvRank(userId, serverId)
	if err != nil {
		setPunishResultError(res, err)
		return results
	}
	if err := wredis.SaveAdv(userId, serverId, GAdvMinScore, player.WinTime); err != nil {
		setPunishResultError(res, err)
		return results
	}
	setPunishResultSuccess(res, player.PlayerRank(), float64(GAdvMinScore))

	// RankingTypeAntMagic
	res = &results[cms.RankingTypeAntMagic]
	gmPunishAnt(userId, serverId, res)

	// RankingTypeAntPhysical
	res = &results[cms.RankingTypeAntPhysical]
	gmPunishAnt(userId, serverId, res)

	// RankingTypeFestivalSummonSkill
	res = &results[cms.RankingTypeFestivalSummonSkill]
	gmPunishFestival(userId, serverId, res)

	// RankingTypeFestivalStage
	res = &results[cms.RankingTypeFestivalStage]
	gmPunishFestivalStage(userId, serverId, res)

	// RankingTypeFestivalSummonWeapon
	res = &results[cms.RankingTypeFestivalSummonWeapon]
	gmPunishFestival(userId, serverId, res)

	// RankingTypeFestivalSummonArmor
	res = &results[cms.RankingTypeFestivalSummonArmor]
	gmPunishFestival(userId, serverId, res)

	// RankingTypeFestivalSummonRelic
	res = &results[cms.RankingTypeFestivalSummonRelic]
	gmPunishFestival(userId, serverId, res)

	// RankingTypeFestivalLumi
	res = &results[cms.RankingTypeFestivalLumi]
	gmPunishFestival(userId, serverId, res)

	// RankingTypeFestivalDgTraining
	res = &results[cms.RankingTypeFestivalDgTraining]
	gmPunishFestival(userId, serverId, res)

	// RankingTypeFestivalWeaponMasteryMagic
	res = &results[cms.RankingTypeFestivalWeaponMasteryMagic]
	gmPunishFestival(userId, serverId, res)

	// RankingTypeFestivalWeaponMasteryPhysical
	res = &results[cms.RankingTypeFestivalWeaponMasteryPhysical]
	gmPunishFestival(userId, serverId, res)

	// RankingTypeEventPass1, RankingTypeEventDg1
	event1PackRow := cms.ValidEventTemplatePackByResetContent[cms.ResetContentEvent1]
	if event1PackRow != nil {
		resetCounter := genv.GResetCounter(cms.ResetContentEvent1)

		res = &results[cms.RankingTypeEventPass1]
		gmPunishEvent(userId, serverId, resetCounter, res)

		res = &results[cms.RankingTypeEventDg1]
		gmPunishDgEvent(userId, serverId, resetCounter, res)
	} else {
		res = &results[cms.RankingTypeEventPass1]
		setPunishResultError(res, fmt.Errorf("Event1 is not available"))

		res = &results[cms.RankingTypeEventDg1]
		setPunishResultError(res, fmt.Errorf("Event1 is not available"))
	}

	// RankingTypeEventPass2, RankingTypeEventDg2
	event2PackRow := cms.ValidEventTemplatePackByResetContent[cms.ResetContentEvent2]
	if event2PackRow != nil {
		resetCounter := genv.GResetCounter(cms.ResetContentEvent2)

		res = &results[cms.RankingTypeEventPass2]
		gmPunishEvent(userId, serverId, resetCounter, res)

		res = &results[cms.RankingTypeEventDg2]
		gmPunishDgEvent(userId, serverId, resetCounter, res)
	} else {
		res = &results[cms.RankingTypeEventPass2]
		setPunishResultError(res, fmt.Errorf("Event2 is not available"))

		res = &results[cms.RankingTypeEventDg2]
		setPunishResultError(res, fmt.Errorf("Event2 is not available"))
	}

	// RankingTypeDgMain1
	res = &results[cms.RankingTypeDgMain1]
	gmPunishDgMain(userId, serverId, res)

	// RankingTypeDgMain2
	res = &results[cms.RankingTypeDgMain2]
	gmPunishDgMain(userId, serverId, res)

	return results
}

func setPunishResultError(res *gm.FPunishRankingResult, err error) {
	res.Success = false
	if err == wredis.GErrNil {
		res.Comment = "Ranking Not Found"
	} else {
		res.Comment = fmt.Sprintf("Error: %v", err)
	}
}

func setPunishResultSuccess(res *gm.FPunishRankingResult,
	player *wdb.FBasePlayerRank, newScore float64) {

	res.Success = true
	res.Comment = fmt.Sprintf("Success: Old Rank %d, Old Score %.0f, New Score %.0f",
		player.Rank, player.Score, newScore)
}

func gmPunishAnt(userId cms.FUserId, serverId cms.FServerId, res *gm.FPunishRankingResult) {
	var packNo cms.FDgAntPackNo
	switch res.RankingType {
	case cms.RankingTypeAntMagic:
		packNo = cms.FreyjaMAntPackNo
	case cms.RankingTypeAntPhysical:
		packNo = cms.FreyjaPAntPackNo
	default:
		panic("Invalid ranking type for gmPunishAnt")
	}

	resetCounter := genv.GResetCounter(cms.ResetContentDgWeekly)

	player, err := wredis.GetAntRank(userId, serverId, packNo, resetCounter)
	if err != nil {
		setPunishResultError(res, err)
		return
	}

	err = wredis.SaveAnt(userId, serverId, packNo, resetCounter, GDamageMinScore, player.WinTime)
	if err != nil {
		setPunishResultError(res, err)
		return
	}

	setPunishResultSuccess(res, player.PlayerRank(), GDamageMinScore)
}

func gmPunishFestival(userId cms.FUserId, serverId cms.FServerId, res *gm.FPunishRankingResult) {
	festivalType, ok := cms.MapRankingTypeToFestivalType(res.RankingType)
	if !ok {
		setPunishResultError(res, fmt.Errorf("Ranking is not supported"))
		return
	}

	resetContent, ok := cms.MapFestivalTypeToResetContent(festivalType)
	if !ok {
		setPunishResultError(res, fmt.Errorf("No reset content for festival type %v", festivalType))
		return
	}

	resetCounter := genv.GServerResetCounter(serverId, resetContent)
	player, err := wredis.GetFestivalRank(userId, serverId, resetContent, resetCounter)
	if err != nil {
		setPunishResultError(res, err)
		return
	}

	score := uint64(GGeneralMinScore) * GScoreShiftForSoftTieBreak
	if err := wredis.SaveFestival(userId, serverId, resetContent, resetCounter, score); err != nil {
		setPunishResultError(res, err)
		return
	}

	setPunishResultSuccess(res, player.PlayerRank(), float64(score))
}

func gmPunishFestivalStage(userId cms.FUserId, serverId cms.FServerId,
	res *gm.FPunishRankingResult) {

	resetCounter := genv.GServerResetCounter(serverId, cms.ResetContentFestivalStage)
	player, err := wredis.GetFestivalStageRank(userId, serverId,
		cms.ResetContentFestivalStage, resetCounter)
	if err != nil {
		setPunishResultError(res, err)
		return
	}

	if err := wredis.SaveFestival(userId, serverId, cms.ResetContentFestivalStage,
		resetCounter, GAdvMinScore); err != nil {
		setPunishResultError(res, err)
		return
	}

	setPunishResultSuccess(res, player.PlayerRank(), float64(GAdvMinScore))
}

func gmPunishEvent(userId cms.FUserId, serverId cms.FServerId, resetCounter int,
	res *gm.FPunishRankingResult) {

	player, err := wredis.GetEventRank(userId, serverId, res.RankingType, resetCounter)
	if err != nil {
		setPunishResultError(res, err)
		return
	}

	score := float64(uint64(GGeneralMinScore) * GScoreShiftForSoftTieBreak)

	if err := wredis.SaveEvent(userId, serverId, res.RankingType, score, resetCounter); err != nil {
		setPunishResultError(res, err)
		return
	}

	setPunishResultSuccess(res, player.PlayerRank(), score)
}

func gmPunishDgEvent(userId cms.FUserId, serverId cms.FServerId, resetCounter int,
	res *gm.FPunishRankingResult) {

	player, err := wredis.GetEventRank(userId, serverId, res.RankingType, resetCounter)
	if err != nil {
		setPunishResultError(res, err)
		return
	}

	if err := wredis.SaveEvent(userId, serverId, res.RankingType, GDamageMinScore, resetCounter); err != nil {
		setPunishResultError(res, err)
		return
	}

	setPunishResultSuccess(res, player.PlayerRank(), GDamageMinScore)
}

func gmPunishDgMain(userId cms.FUserId, serverId cms.FServerId, res *gm.FPunishRankingResult) {
	resetCounter := genv.GResetCounter(cms.ResetContentDgWeekly)
	player, err := wredis.GetDgMainRank(userId, serverId, res.RankingType, resetCounter)
	if err != nil {
		setPunishResultError(res, err)
		return
	}

	if err := wredis.SaveDgMain(userId, serverId, res.RankingType, resetCounter, GDamageMinScore,
		player.WinTime); err != nil {
		setPunishResultError(res, err)
		return
	}

	setPunishResultSuccess(res, player.PlayerRank(), GDamageMinScore)
}
*/
