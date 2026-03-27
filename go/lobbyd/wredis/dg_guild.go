package wredis

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fmt"
	"fs1/cms"
	"fs1/lobbyd/wdb"
	"time"

	"github.com/redis/go-redis/v9"
)

func MakeGuildRaidRankingKey(clusterId cms.FClusterId, resetCounter int) string {
	return MakeClusterRankingKeyWithCounter(clusterId,
		MakeClusterRankingName(cms.RankingTypeGuildRaid), resetCounter)
}

func MakeGuildRaidUserRankingKey(clusterId cms.FClusterId, resetCounter int) string {
	return MakeClusterRankingKeyWithCounter(clusterId,
		MakeClusterRankingName(cms.RankingTypeGuildRaidUser), resetCounter)
}

func GetGuildRaidRank(rank *wdb.FGuildRank, clusterId cms.FClusterId, resetCounter int) error {
	rankingKey := MakeGuildRaidRankingKey(clusterId, resetCounter)
	guildKey := MakeGuildKey(rank.GuildId)

	pipe := gClient.Pipeline()
	rankCmd := pipe.ZRevRankWithScore(gCtx, rankingKey, rank.GuildId.String())
	getCmd := pipe.HMGet(gCtx, guildKey, GGuildRaidFields...)
	_, err := pipe.Exec(gCtx)
	if err != nil {
		return err
	}

	return parseClusterRank(rankCmd, getCmd, rank)
}

func GetGuildRaidUserRank(rank *wdb.FClusterRank, clusterId cms.FClusterId, resetCounter int) error {
	rankingKey := MakeGuildRaidUserRankingKey(clusterId, resetCounter)
	heroKey := MakeHeroKey(rank.UserId)

	pipe := gClient.Pipeline()
	rankCmd := pipe.ZRevRankWithScore(gCtx, rankingKey, rank.UserId.String())
	getCmd := pipe.HMGet(gCtx, heroKey, GGuildRaidUserFields...)
	_, err := pipe.Exec(gCtx)
	if err != nil {
		return err
	}

	return parseClusterRank(rankCmd, getCmd, rank)
}

func SaveGuildRaid(guildId cms.FGuildId, clusterId cms.FClusterId, resetCounter int, score float64, winTime time.Time) error {

	rankingKey := MakeGuildRaidRankingKey(clusterId, resetCounter)

	guildKey := MakeGuildKey(guildId)
	umVal := winTime.UnixMilli()

	pipe := gClient.Pipeline()

	pipe.HSet(gCtx, guildKey, GGuildRaidFinishedUmField, umVal)
	pipe.ZAdd(gCtx, rankingKey, redis.Z{Score: score, Member: guildId.String()})

	_, err := pipe.Exec(gCtx)

	return err
}

func SaveGuildRaidUser(userId cms.FUserId, serverId int, guildId int, clusterId cms.FClusterId, resetCounter int, nickname string, damage float64, score float64) error {

	rankingKey := MakeGuildRaidUserRankingKey(clusterId, resetCounter)

	heroKey := MakeHeroKey(userId)
	umVal := time.Now().UnixMilli()
	combatPower := fmt.Sprintf("%.0f", damage)

	pipe := gClient.Pipeline()

	pipe.HSet(gCtx, heroKey,
		GServerIdField, serverId,
		GGuildIdField, guildId,
		GNicknameField, nickname,
		GCombatPowerField, combatPower,
		GGuildRaidFinishedUmField, umVal)
	pipe.ZAdd(gCtx, rankingKey, redis.Z{Score: score, Member: userId.String()})

	_, err := pipe.Exec(gCtx)

	return err
}
*/
