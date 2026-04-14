package wunlock

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fs1/cms"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/world/witem"
)

var GUnlockTypeCheckerFnArr = []func(*cms.FUnlockRow, *genv.FStore) bool{
	isUnlockedHeroLv,
	isUnlockedDarkLv,
	isUnlockedStageClear,
	isUnlockedAnyItem,
	isUnlockedMasekiAlchemyGrade,
	isUnlockedGuideQuestClear,
	isUnlockedGuildLv,
}

/////////////////////////////////////////////////////////////////////////////////////////
// 외부 헬퍼 함수

// 랭킹 언락
func IsRankingUnlocked(store *genv.FStore) bool {
	return isUnlocked(cms.RankingUnlockRow, store)
}

func IsArenaUnlocked(store *genv.FStore) bool {
	return isUnlocked(cms.ArenaUnlockRow, store)
}

// 능력 자동 창조 언락
func IsTalentAutoUnlocked(store *genv.FStore) bool {
	return isUnlocked(cms.TalentAutoUnlockRow, store)
}

// 무기 전문화 콘텐츠 버튼 언락
func IsWeaponMasteryUnlocked(store *genv.FStore) bool {
	return isUnlocked(cms.WeaponMasteryUnlockRow, store)
}

// 무기 전문화 언락
func IsWeaponMasterySlotUnlocked(unlockRow *cms.FUnlockRow, store *genv.FStore) bool {
	return isUnlocked(unlockRow, store)
}

// 동료 언락
func IsMateUnlocked(store *genv.FStore) bool {
	return isUnlocked(cms.MateUnlockRow, store)
}

func IsMateAdvUnlocked(store *genv.FStore) bool {
	return isUnlocked(cms.MateAdvUnlockRow, store)
}

// 동료 배치 슬롯 언락
func IsMateSlotUnlocked(slot int, store *genv.FStore) bool {
	return isUnlocked(cms.MateSlotUnlockRows[slot], store)
}

// 동료 추가 스킬 슬롯 언락
func IsMateSkillUnlocked(unlockRow *cms.FUnlockRow, store *genv.FStore) bool {
	return isUnlocked(unlockRow, store)
}

func IsMatePlacementUnlocked(mateRow *cms.FMateRow, store *genv.FStore) bool {
	if mateRow.UnlockNoRow == nil {
		return true
	}
	return isUnlocked(mateRow.UnlockNoRow, store)
}

// 직업 각성 언락
func IsJobUnlocked(store *genv.FStore) bool {
	return isUnlocked(cms.JobAwakUnlockRow, store)
}

// 스킬 콘텐츠 언락
func IsSkillUnlocked(store *genv.FStore) bool {
	return isUnlocked(cms.SkillUnlockRow, store)
}

// 스킬 슬롯 언락
func IsSkillSlotUnlocked(slot int, store *genv.FStore) bool {
	return isUnlocked(cms.SkillSlotUnlockRows[slot], store)
}

// 스킬 슬롯 스탠스 변경 언락은 클라이언트에서만 수행

// 소환 콘텐츠 언락
func IsSummonUnlocked(store *genv.FStore) bool {
	return isUnlocked(cms.SummonUnlockRow, store)
}

// 소환 무기/방어구/스킬 언락
func IsSummonWasUnlocked(unlockRow *cms.FUnlockRow, store *genv.FStore) bool {
	return isUnlocked(unlockRow, store)
}

func IsSummonGlobalUnlocked(store *genv.FStore) bool {
	return isUnlocked(cms.SummonGlobalUnlockRow, store)
}

func IsRouletteUnlocked(unlockRow *cms.FUnlockRow, store *genv.FStore) bool {
	if unlockRow == nil {
		return true
	}

	return isUnlocked(unlockRow, store)
}

func IsMasekiAlchemyUnlocked(store *genv.FStore) bool {
	return isUnlocked(cms.TaliaMasekiAlchemyPackRow.UnlockNoRow, store)
}

func IsMasekiBindUnlocked(store *genv.FStore) bool {
	return isUnlocked(cms.MasekiBindUnlockRow, store)
}

func IsLumiUnlocked(store *genv.FStore) bool {
	return isUnlocked(cms.LumiStatGachaPackRow.UnlockNoRow, store)
}

func IsAreaBossUnlocked(store *genv.FStore) bool {
	return isUnlocked(cms.AreaBossUnlockRow, store)
}

func IsShopUnlocked(row *cms.FShopRow, store *genv.FStore) bool {
	if row.UnlockNoRow == nil {
		return true
	}
	return isUnlocked(row.UnlockNoRow, store)
}

func IsHotDealUnlocked(row *cms.FHotDealRow, store *genv.FStore) bool {
	return isUnlocked(row.UnlockNoRow, store)
}

func IsDominoDealUnlocked(packRow *cms.FDominoDealPackRow, store *genv.FStore) bool {
	return isUnlocked(packRow.UnlockNoRow, store)
}

func IsEventUnlocked(packRow *cms.FEventTemplatePackRow, store *genv.FStore) bool {
	return isUnlocked(packRow.UnlockNoRow, store)
}

func IsDayMissionUnlocked(packRow *cms.FDayMissionPackRow, store *genv.FStore) bool {
	return isUnlocked(packRow.UnlockNoRow, store)
}

func IsAchievementUnlocked(packRow *cms.FAchvQuestPackRow, store *genv.FStore) bool {
	return isUnlocked(packRow.UnlockNoRow, store)
}

func IsQuestPackUnlocked(packRow *cms.FQuestPackRow, store *genv.FStore) bool {
	return isUnlocked(packRow.UnlockNoRow, store)
}

func IsPassBannerPortalUnlocked(store *genv.FStore) bool {
	return isUnlocked(cms.PassBannerPortalUnlockRow, store)
}

func IsGuildUnlocked(store *genv.FStore) bool {
	return isUnlocked(cms.GuildUnlockRow, store)
}

// 탐험 언락
func IsHuntButtonUnlocked(store *genv.FStore) bool {
	return isUnlocked(cms.HuntButtonUnlockRow, store)
}
func IsHuntTrainingUnlocked(store *genv.FStore) bool {
	return isUnlocked(cms.HuntTrainingUnlockRow, store)
}
func IsHuntSeekUnlocked(store *genv.FStore) bool {
	return isUnlocked(cms.HuntSeekUnlockRow, store)
}
func IsHuntQuestUnlocked(store *genv.FStore) bool {
	return isUnlocked(cms.HuntQuestUnlockRow, store)
}

// 개미굴 unlock
func IsDgAntUnlocked(antPackNo cms.FDgAntPackNo, store *genv.FStore) bool {
	if gconf.CheatBypassDgAntLock.Load() {
		return true
	}

	unlockRow := cms.GetDgAntUnlockRow(antPackNo)
	return isUnlocked(unlockRow, store)
}

func IsDgMainUnlocked(row *cms.FDgMainCategoryRow, store *genv.FStore) bool {
	return isUnlocked(row.UnlockNoRow, store)
}

/////////////////////////////////////////////////////////////////////////////////////////
// 내부 헬퍼 함수

func isUnlocked(unlockRow *cms.FUnlockRow, store *genv.FStore) bool {
	if unlockRow == nil {
		return true // 언락이 필요 없는 경우
	}
	serverAge := store.User.RegServer.ServerAge
	if unlockRow.OpenDays > serverAge {
		return false
	}
	return GUnlockTypeCheckerFnArr[unlockRow.UnlockType](unlockRow, store)
}

func isUnlockedHeroLv(unlockRow *cms.FUnlockRow, store *genv.FStore) bool {
	if store.User == nil {
		return false
	}
	return store.User.LvRow.Lv >= unlockRow.ConditionValue1
}

func isUnlockedDarkLv(unlockRow *cms.FUnlockRow, store *genv.FStore) bool {
	if store.User == nil {
		return false
	}
	return store.User.DarkLv >= int(unlockRow.ConditionValue1)
}

func isUnlockedStageClear(unlockRow *cms.FUnlockRow, store *genv.FStore) bool {
	if store.Adv == nil {
		return false
	}

	myHighestDifficulty := store.Adv.HighestStageDiff
	dstDifficulty := int(unlockRow.ConditionValue1)
	myHighestStageNo := store.Adv.HighestStageNo
	dstStageNo := unlockRow.WaveNoRow.AdvStageNo

	return cms.CanGoToStageOfDifficulty(dstDifficulty, dstStageNo,
		myHighestDifficulty, myHighestStageNo)
}

func isUnlockedAnyItem(unlockRow *cms.FUnlockRow, store *genv.FStore) bool {
	if store.Inven == nil {
		return false
	}

	startItemNo := cms.FItemNo(unlockRow.ConditionValue1)
	endItemNo := cms.FItemNo(unlockRow.ConditionValue2)

	for itemNo := startItemNo; itemNo <= endItemNo; itemNo++ {
		if witem.CountByNo(store.Inven, itemNo) > 0 {
			return true
		}
	}

	return false
}

func isUnlockedMasekiAlchemyGrade(unlockRow *cms.FUnlockRow, store *genv.FStore) bool {
	if store.User == nil || store.User.MasekiAlchemy == nil {
		return false
	}

	if store.User.MasekiAlchemy.Grade < int(unlockRow.ConditionValue1) {
		return false
	}

	if int(unlockRow.ConditionValue2) > 0 {
		return store.User.MasekiAlchemy.Grade <= int(unlockRow.ConditionValue2)
	}

	return true
}

func isUnlockedGuideQuestClear(unlockRow *cms.FUnlockRow, store *genv.FStore) bool {
	if store.Track == nil || store.Track.GuideQuest == nil || store.Track.GuideQuest.Row == nil {
		return false
	}

	return int32(store.Track.GuideQuest.Row.No)-1 >= unlockRow.ConditionValue1
}

func isUnlockedGuildLv(unlockRow *cms.FUnlockRow, store *genv.FStore) bool {
	if store.User == nil || store.User.UserGuild == nil || store.User.UserGuild.GuildId.IsInvalid() {
		return false
	}

	lv := genv.GGetGuildLv(store.User.UserGuild.GuildId)
	return lv >= int(unlockRow.ConditionValue1)
}
*/
