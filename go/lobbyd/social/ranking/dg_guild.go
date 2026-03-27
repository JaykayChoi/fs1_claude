package ranking

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fs1/cms"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/social/ranking/provider"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/wredis"
)

func initGuildRaid() error {
	removeList := []struct {
		rankingType  cms.ERankingType
		resetContent cms.EResetContent
	}{
		{cms.RankingTypeGuildRaid, cms.ResetContentGuildRaid},
		{cms.RankingTypeGuildRaidUser, cms.ResetContentGuildRaid},
	}

	for _, item := range removeList {
		if err := removeOldClusterRedisWithCounter(
			item.rankingType,
			gconf.ClusterRanking.ThresholdToRemoveOld,
			item.resetContent,
		); err != nil {
			return err
		}
	}

	rm := &FClusterManager[*wdb.FGuildRank]{}
	gGuildManagers[cms.RankingTypeGuildRaid] = rm

	if err := rm.init(&fInitClusterManParam[*wdb.FGuildRank]{
		name:           wredis.MakeClusterRankingName(cms.RankingTypeGuildRaid),
		conf:           &gconf.ClusterRanking,
		rankingType:    cms.RankingTypeGuildRaid,
		resetContent:   cms.ResetContentGuildRaid,
		keyScorePolicy: eKeyScorePolicyIgnoreTieResetRank,
		playerFields:   wredis.GGuildRaidFields,
		newPlayerFn:    GNewGuildRank,
		cmpPlayerFn:    cmpGuildRank,
	}); err != nil {
		return err
	}

	rum := &FClusterManager[*wdb.FClusterRank]{}
	gClusterManagers[cms.RankingTypeGuildRaidUser] = rum

	if err := rum.init(&fInitClusterManParam[*wdb.FClusterRank]{
		name:           wredis.MakeClusterRankingName(cms.RankingTypeGuildRaidUser),
		conf:           &gconf.ClusterRanking,
		rankingType:    cms.RankingTypeGuildRaidUser,
		resetContent:   cms.ResetContentGuildRaid,
		keyScorePolicy: eKeyScorePolicyIgnoreTieResetRank,
		playerFields:   wredis.GGuildRaidUserFields,
		newPlayerFn:    provider.NewClusterRank,
		cmpPlayerFn:    provider.CmpClusterRank,
	}); err != nil {
		return err
	}

	return nil
}
*/
