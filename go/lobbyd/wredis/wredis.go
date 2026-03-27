package wredis

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"context"
	"encoding/json"
	"errors"
	"fmt"
	"fs1/cms"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/wdb"
	"fs1/proto/co"
	"strconv"
	"time"

	"github.com/redis/go-redis/v9"
)

const GErrNil = redis.Nil
const GNicknameField = "nickname"
const GServerIdField = "server_id"
const GServerFlagField = "server_flag"
const GLvField = "lv"
const GGirlCombatPowerField = "girl_combat_power"
const GLordCombatPowerField = "lord_combat_power"
const GCombatPowerField = "combat_power"
const GChatProfileImageNoField = "chat_profile_image_no"
const GGuildIdField = "guild_id"
const GLastLogoutUsField = "last_logout_us"
const GHighestStageUmField = "highest_stage_um"
const GMateHighestStageUmField = "mate_highest_stage_um"
const GArenaGirlFinishedUmField = "arena_girl_finished_um"
const GArenaLordFinishedUmField = "arena_lord_finished_um"
const GResetCounterField = "reset_counter"
const GAntRankingKeyPattern = "server:*:ant*_ranking:*"
const GDgMainRankingKeyPattern = "server:*:DgMain*_ranking:*"
const GGuildMemberScoreKeyPattern = "guild:*:Guild*_score:*"
const GGuildMemberScoreKeyPatternToSettle = "guild:*:%s_score:%d"
const GClusterRankingKeyPattern = "cluster:*:%s_ranking:*"
const GArenaRecordsKeyPattern = "arena_records:%s:*"
const GMateAdvRankingName = "mateAdv"
const GBattlefieldDailyResetSettleKey = "battlefield_daily_reset_settle"

var GErrNotString = errors.New("not string")

var GCommonRankerHeroFields = []string{GNicknameField, GLvField}
var GCommonRankerClusterFields = []string{GServerIdField, GGuildIdField, GNicknameField, GChatProfileImageNoField}
var GAdvRankerHeroFields = []string{GNicknameField, GLvField, GHighestStageUmField}
var GMateAdvRankerHeroFields = []string{GNicknameField, GLvField, GMateHighestStageUmField}
var GMateAdvClusterFields []string
var GMAntFinishedUmField string
var GPAntFinishedUmField string
var GRAntFinishedUmField string
var GGuildReyjaFinishedUmField string
var GGuildRaidFinishedUmField string
var GGuildRaidUserFinishedUmField string
var GMAntRankerHeroFields []string
var GPAntRankerHeroFields []string
var GRAntRankerHeroFields []string
var GGuildReyjaPlayerFields []string
var GArenaGirlPlayerFields []string
var GArenaLordPlayerFields []string
var GGuildRaidFields []string
var GGuildRaidUserFields []string

var gClient redis.Cmdable
var gCtx context.Context

func Init() error {
	GMAntFinishedUmField = makeAntFinishedUmField(cms.FreyjaMAntPackNo)
	GPAntFinishedUmField = makeAntFinishedUmField(cms.FreyjaPAntPackNo)
	GRAntFinishedUmField = makeAntFinishedUmField(cms.ReyjaAntPackNo)
	GGuildReyjaFinishedUmField = makeGuildFinishedUmField(cms.RankingTypeGuildReyja)
	GGuildRaidFinishedUmField = makeGuildFinishedUmField(cms.RankingTypeGuildRaid)
	GGuildRaidUserFinishedUmField = makeGuildFinishedUmField(cms.RankingTypeGuildRaid)

	GMAntRankerHeroFields = append(GCommonRankerHeroFields,
		GetAntFinishedUmField(cms.FreyjaMAntPackNo))
	GPAntRankerHeroFields = append(GCommonRankerHeroFields,
		GetAntFinishedUmField(cms.FreyjaPAntPackNo))
	GRAntRankerHeroFields = append(GCommonRankerHeroFields,
		GetAntFinishedUmField(cms.ReyjaAntPackNo))
	GGuildReyjaPlayerFields = []string{GGuildReyjaFinishedUmField}

	GArenaGirlPlayerFields = append(GCommonRankerClusterFields,
		GGirlCombatPowerField, GArenaGirlFinishedUmField)
	GArenaLordPlayerFields = append(GCommonRankerClusterFields,
		GLordCombatPowerField, GArenaLordFinishedUmField)

	GGuildRaidFields = []string{GGuildRaidFinishedUmField}
	GGuildRaidUserFields = append(GCommonRankerClusterFields,
		GCombatPowerField, GGuildRaidUserFinishedUmField)

	GMateAdvClusterFields = append(GCommonRankerClusterFields,
		GGirlCombatPowerField, GMateHighestStageUmField) // combat power field is not used

	if gconf.WredisConfig.Clustered {
		gClient = redis.NewClusterClient(&redis.ClusterOptions{
			Addrs:    []string{gconf.WredisConfig.Addr},
			Password: gconf.WredisConfig.Password,
			PoolSize: gconf.WredisConfig.PoolSize,
		})
	} else {
		gClient = redis.NewClient(&redis.Options{
			Addr:     gconf.WredisConfig.Addr,
			Password: gconf.WredisConfig.Password,
			DB:       gconf.WredisConfig.Db,
			PoolSize: gconf.WredisConfig.PoolSize,
		})
	}

	gCtx = context.Background()

	if err := gClient.Ping(gCtx).Err(); err != nil {
		return err
	}

	return nil
}

func Context() context.Context {
	return gCtx
}

func Del(key string) error {
	return gClient.Del(gCtx, key).Err()
}

func Pipeline() redis.Pipeliner {
	return gClient.Pipeline()
}

func Keys(pattern string) ([]string, error) {
	return gClient.Keys(gCtx, pattern).Result()
}

func ZAdd(key string, userId cms.FUserId, score uint64) error {
	return gClient.ZAdd(gCtx, key, redis.Z{Score: float64(score), Member: int(userId)}).Err()
}

func ZAddFloat64(key string, userId cms.FUserId, score float64) error {
	return gClient.ZAdd(gCtx, key, redis.Z{Score: score, Member: int(userId)}).Err()
}

func ZIncrBy(key string, userId cms.FUserId, inc uint64) error {
	return gClient.ZIncrBy(gCtx, key, float64(inc), userId.String()).Err()
}

func ZIncrByFloat64(key string, userId cms.FUserId, inc float64) error {
	return gClient.ZIncrBy(gCtx, key, inc, userId.String()).Err()
}

func ZRevRank(key string, userId cms.FUserId) (int64, error) {
	return gClient.ZRevRank(gCtx, key, userId.String()).Result()
}

func ZRevRankWithScore(key string, userId cms.FUserId) (redis.RankScore, error) {
	return gClient.ZRevRankWithScore(gCtx, key, userId.String()).Result()
}

func ZRangeBySameScore(key string, score uint64) ([]string, error) {
	scoreStr := strconv.FormatUint(score, 10)
	opt := redis.ZRangeBy{
		Min: scoreStr,
		Max: scoreStr,
	}

	return gClient.ZRangeByScore(gCtx, key, &opt).Result()
}

func ZRevRangeWithScores(key string, count int64) ([]redis.Z, error) {
	return gClient.ZRevRangeWithScores(gCtx, key, 0, count-1).Result()
}

func ZRevRangeWithScoresAll(key string) ([]redis.Z, error) {
	return gClient.ZRevRangeWithScores(gCtx, key, 0, -1).Result()
}

func ZCard(key string) (int64, error) {
	return gClient.ZCard(gCtx, key).Result()
}

func ZRem(key string, userId cms.FUserId) error {
	return gClient.ZRem(gCtx, key, userId.String()).Err()
}

func ZRemByGuildId(key string, guildId cms.FGuildId) error {
	return gClient.ZRem(gCtx, key, guildId.String()).Err()
}

func HSet(key string, values ...interface{}) error {
	return gClient.HSet(gCtx, key, values...).Err()
}

func HGet(key, field string) (string, error) {
	return gClient.HGet(gCtx, key, field).Result()
}

func HGetInt(key, field string) (int, error) {
	str, err := gClient.HGet(gCtx, key, field).Result()
	if err != nil {
		return 0, err
	}
	return strconv.Atoi(str)
}

func HDel(key, field string) (int64, error) {
	return gClient.HDel(gCtx, key, field).Result()
}

func HMGet(key string, fields ...string) ([]string, error) {
	rawRes, err := gClient.HMGet(gCtx, key, fields...).Result()
	if err != nil {
		return nil, err
	}

	return sliceCmdValToStrings(rawRes)
}

func SaveAdv(userId cms.FUserId, serverId cms.FServerId,
	score uint64, winTime time.Time, heroFieldAndVals ...interface{}) error {

	rankingKey := MakeAdvRankingKey(serverId)
	heroKey := MakeHeroKey(userId)
	umVal := winTime.UnixMilli()

	heroFieldAndVals = append(heroFieldAndVals, GHighestStageUmField, umVal)

	pipe := gClient.Pipeline()
	pipe.HSet(gCtx, heroKey, heroFieldAndVals...)
	pipe.ZAdd(gCtx, rankingKey, redis.Z{Score: float64(score), Member: int(userId)})
	_, err := pipe.Exec(gCtx)

	return err
}

func SaveMateAdv(userId cms.FUserId, serverId cms.FServerId,
	score uint64, winTime time.Time, heroFieldAndVals ...interface{}) error {

	rankingKey := MakeMateAdvRankingKey(serverId)
	heroKey := MakeHeroKey(userId)
	umVal := winTime.UnixMilli()

	heroFieldAndVals = append(heroFieldAndVals, GMateHighestStageUmField, umVal)

	pipe := gClient.Pipeline()
	pipe.HSet(gCtx, heroKey, heroFieldAndVals...)
	pipe.ZAdd(gCtx, rankingKey, redis.Z{Score: float64(score), Member: int(userId)})
	_, err := pipe.Exec(gCtx)

	return err
}

func SaveMateAdvInCluster(userId cms.FUserId, clusterId cms.FClusterId,
	score uint64, winTime time.Time, heroFieldAndVals ...interface{}) error {

	rankingKey := MakeMateAdvRankingKeyInCluster(clusterId)
	heroKey := MakeHeroKey(userId)
	umVal := winTime.UnixMilli()

	heroFieldAndVals = append(heroFieldAndVals, GMateHighestStageUmField, umVal)

	pipe := gClient.Pipeline()
	pipe.HSet(gCtx, heroKey, heroFieldAndVals...)
	pipe.ZAdd(gCtx, rankingKey, redis.Z{Score: float64(score), Member: int(userId)})
	_, err := pipe.Exec(gCtx)

	return err
}

func SaveAllArenas(userId cms.FUserId, clusterId cms.FClusterId,
	resetCounter, girlScore, lordScore int,
	heroFieldAndVals ...interface{}) error {

	girlRankingKey := MakeArenaGirlRankingKey(clusterId, resetCounter)
	lordRankingKey := MakeArenaLordRankingKey(clusterId, resetCounter)
	heroKey := MakeHeroKey(userId)
	umVal := time.Now().UnixMilli()

	heroFieldAndVals = append(heroFieldAndVals,
		GArenaGirlFinishedUmField, umVal,
		GArenaLordFinishedUmField, umVal)

	pipe := gClient.Pipeline()
	pipe.HSet(gCtx, heroKey, heroFieldAndVals...)
	pipe.ZAdd(gCtx, girlRankingKey, redis.Z{Score: float64(girlScore), Member: int(userId)})
	pipe.ZAdd(gCtx, lordRankingKey, redis.Z{Score: float64(lordScore), Member: int(userId)})
	_, err := pipe.Exec(gCtx)

	return err
}

func SaveGirlArenaCombat(userId, oppId cms.FUserId, clusterId cms.FClusterId,
	resetCounter, myScore, oppScore int, myRecord, oppRecord []byte) error {

	rankingKey := MakeArenaGirlRankingKey(clusterId, resetCounter)
	recordsKey := MakeArenaRecordsKey(cms.RankingTypeArenaGirlWeekly, resetCounter)

	return saveArenaCombat(rankingKey, recordsKey, GArenaGirlFinishedUmField, userId, oppId,
		myScore, oppScore, myRecord, oppRecord)
}

func SaveLordArenaCombat(userId, oppId cms.FUserId, clusterId cms.FClusterId,
	resetCounter, myScore, oppScore int, myRecord, oppRecord []byte) error {

	rankingKey := MakeArenaLordRankingKey(clusterId, resetCounter)
	recordsKey := MakeArenaRecordsKey(cms.RankingTypeArenaLordWeekly, resetCounter)

	return saveArenaCombat(rankingKey, recordsKey, GArenaLordFinishedUmField, userId, oppId,
		myScore, oppScore, myRecord, oppRecord)
}

func SaveAnt(userId cms.FUserId, serverId cms.FServerId,
	packNo cms.FDgAntPackNo, resetCounter int, score float64, finishedTime time.Time) error {

	rankingKey := MakeAntRankingKey(serverId, packNo, resetCounter)
	heroKey := MakeHeroKey(userId)
	umField := GetAntFinishedUmField(packNo)
	umVal := finishedTime.UnixMilli()
	pipe := gClient.Pipeline()
	pipe.HSet(gCtx, heroKey, umField, umVal)
	pipe.ZAdd(gCtx, rankingKey, redis.Z{Score: score, Member: int(userId)})
	_, err := pipe.Exec(gCtx)
	return err
}

func SaveFestival(userId cms.FUserId, serverId cms.FServerId,
	resetContent cms.EResetContent, resetCounter int, score uint64) error {

	rankingKey := MakeFestivalRankingKey(serverId, resetContent, resetCounter)

	return ZAdd(rankingKey, userId, score)
}

func SaveDgMain(userId cms.FUserId, serverId cms.FServerId,
	rankingType cms.ERankingType, resetCounter int, score float64, finishedTime time.Time) error {

	rankingKey := MakeDgMainRankingKey(serverId, rankingType, resetCounter)

	return ZAddFloat64(rankingKey, userId, score)
}

func SaveEvent(userId cms.FUserId, serverId cms.FServerId,
	rankingType cms.ERankingType, score float64, resetCounter int) error {

	rankingKey := MakeEventRankingKey(serverId, rankingType, resetCounter)

	return ZAddFloat64(rankingKey, userId, score)
}

func IncGuildReyja(userId cms.FUserId, guildId cms.FGuildId, clusterId cms.FClusterId,
	resetCounter int, score float64, winTime time.Time) error {

	rankingKey := MakeGuildReyjaRankingKey(clusterId, resetCounter)
	memberScoreKey := MakeGuildMemberReyjaScoreKey(guildId, resetCounter)

	guildKey := MakeGuildKey(guildId)
	umVal := winTime.UnixMilli()

	pipe := gClient.Pipeline()
	pipe.HSet(gCtx, guildKey, GGuildReyjaFinishedUmField, umVal)
	pipe.ZIncrBy(gCtx, rankingKey, score, guildId.String())
	pipe.HIncrBy(gCtx, memberScoreKey, userId.String(), int64(score))

	_, err := pipe.Exec(gCtx)

	return err
}

// rankers param is in/out
func GetRankersHeroFields[T wdb.IPlayerRank](fields []string, rankers []T) error {
	pipe := gClient.Pipeline()

	for _, ranker := range rankers {
		heroKey := MakeHeroKey(ranker.PlayerRank().UserId)
		pipe.HMGet(gCtx, heroKey, fields...)
	}

	cmds, err := pipe.Exec(gCtx)
	if err != nil {
		return err
	}

	for i, cmd := range cmds {
		if err := parseHeroForRanker(cmd.(*redis.SliceCmd), rankers[i].PlayerRank()); err != nil {
			return err
		}
	}

	return nil
}

func GetClusterPlayerFields[T wdb.IClusterRank](fields []string, rankers []T) error {
	pipe := gClient.Pipeline()

	for _, ranker := range rankers {
		pipe.HMGet(gCtx, ranker.RedisKey(), fields...)
	}

	cmds, err := pipe.Exec(gCtx)
	if err != nil {
		return err
	}

	for i, cmd := range cmds {
		fieldVals, err := sliceCmdValToStrings(cmd.(*redis.SliceCmd).Val())
		if err != nil {
			return err
		}

		if err := rankers[i].ParseRedisFields(fieldVals); err != nil {
			return fmt.Errorf("parsing cluster player fields: %w", err)
		}
	}

	return nil
}

func GetAdvRank(userId cms.FUserId, serverId cms.FServerId) (*wdb.FPlayerStageRank, error) {
	rankingKey := MakeAdvRankingKey(serverId)

	player, err := getRank(rankingKey, userId, GAdvRankerHeroFields)
	if err != nil {
		return nil, err
	}

	uint64Score := uint64(player.Score)
	difficulty, stage := wdb.ConvertFromAdvScore(uint64Score)

	return &wdb.FPlayerStageRank{
		FBasePlayerRank: player,
		Uint64Score:     uint64Score,
		Difficulty:      difficulty,
		Stage:           stage,
	}, nil
}

func GetMateAdvRank(userId cms.FUserId, serverId cms.FServerId) (*wdb.FPlayerStageRank, error) {
	rankingKey := MakeMateAdvRankingKey(serverId)

	player, err := getRank(rankingKey, userId, GMateAdvRankerHeroFields)
	if err != nil {
		return nil, err
	}

	uint64Score := uint64(player.Score)
	difficulty, stage := wdb.ConvertFromAdvScore(uint64Score)

	return &wdb.FPlayerStageRank{
		FBasePlayerRank: player,
		Uint64Score:     uint64Score,
		Difficulty:      difficulty,
		Stage:           stage,
	}, nil
}

func GetMateAdvRankInCluster(rank *wdb.FClusterRank, clusterId cms.FClusterId) error {
	rankingKey := MakeMateAdvRankingKeyInCluster(clusterId)
	heroKey := MakeHeroKey(rank.UserId)

	pipe := gClient.Pipeline()
	rankCmd := pipe.ZRevRankWithScore(gCtx, rankingKey, rank.UserId.String())
	getCmd := pipe.HMGet(gCtx, heroKey, GMateAdvClusterFields...)
	_, err := pipe.Exec(gCtx)
	if err != nil {
		return err
	}

	return parseClusterRank(rankCmd, getCmd, rank)
}

func GetAntRank(userId cms.FUserId, serverId cms.FServerId,
	packNo cms.FDgAntPackNo, resetCounter int) (*wdb.FPlayerRank, error) {

	rankingKey := MakeAntRankingKey(serverId, packNo, resetCounter)

	var fields []string
	if packNo == cms.FreyjaMAntPackNo {
		fields = GMAntRankerHeroFields
	} else {
		fields = GPAntRankerHeroFields
	}

	player, err := getRank(rankingKey, userId, fields)
	if err != nil {
		return nil, err
	}

	return &wdb.FPlayerRank{FBasePlayerRank: player}, nil
}

func GetMyAntRank(userId cms.FUserId, serverId cms.FServerId,
	packNo cms.FDgAntPackNo, resetCounter int) (int, error) {

	rankingKey := MakeAntRankingKey(serverId, packNo, resetCounter)

	rank, err := ZRevRank(rankingKey, userId)
	if err == nil {
		return int(rank) + 1, nil
	}
	if err == GErrNil {
		return 0, nil
	}

	return 0, err
}

func GetDgMainRank(userId cms.FUserId, serverId cms.FServerId,
	rankingType cms.ERankingType, resetCounter int) (*wdb.FPlayerRank, error) {

	rankingKey := MakeDgMainRankingKey(serverId, rankingType, resetCounter)

	player, err := getRank(rankingKey, userId, GCommonRankerHeroFields)
	if err != nil {
		return nil, err
	}

	return &wdb.FPlayerRank{FBasePlayerRank: player}, nil
}

func GetMyDgMainRank(userId cms.FUserId, serverId cms.FServerId,
	rankingType cms.ERankingType, resetCounter int) (int, error) {

	rankingKey := MakeDgMainRankingKey(serverId, rankingType, resetCounter)

	rank, err := ZRevRank(rankingKey, userId)
	if err == nil {
		return int(rank) + 1, nil
	}
	if err == GErrNil {
		return 0, nil
	}

	return 0, err
}

func GetFestivalRank(userId cms.FUserId, serverId cms.FServerId,
	resetContent cms.EResetContent, resetCounter int) (*wdb.FPlayerRank, error) {

	rankingKey := MakeFestivalRankingKey(serverId, resetContent, resetCounter)

	player, err := getRank(rankingKey, userId, GCommonRankerHeroFields)
	if err != nil {
		return nil, err
	}

	return &wdb.FPlayerRank{FBasePlayerRank: player}, nil
}

func GetMyFestivalRank(userId cms.FUserId, serverId cms.FServerId,
	resetContent cms.EResetContent, resetCounter int) (int, error) {

	rankingKey := MakeFestivalRankingKey(serverId, resetContent, resetCounter)

	rank, err := ZRevRank(rankingKey, userId)
	if err == nil {
		return int(rank) + 1, nil
	}
	if err == GErrNil {
		return 0, nil
	}

	return 0, err
}

func GetFestivalStageRank(userId cms.FUserId, serverId cms.FServerId,
	resetContent cms.EResetContent, resetCounter int) (*wdb.FPlayerStageRank, error) {

	rankingKey := MakeFestivalRankingKey(serverId, resetContent, resetCounter)

	player, err := getRank(rankingKey, userId, GAdvRankerHeroFields)
	if err != nil {
		return nil, err
	}

	uint64Score := uint64(player.Score)
	difficulty, stage := wdb.ConvertFromAdvScore(uint64Score)

	return &wdb.FPlayerStageRank{
		FBasePlayerRank: player,
		Uint64Score:     uint64Score,
		Difficulty:      difficulty,
		Stage:           stage,
	}, nil
}

func GetEventRank(userId cms.FUserId, serverId cms.FServerId,
	rankingType cms.ERankingType, resetCounter int) (*wdb.FPlayerRank, error) {

	rankingKey := MakeEventRankingKey(serverId, rankingType, resetCounter)

	player, err := getRank(rankingKey, userId, GCommonRankerHeroFields)
	if err != nil {
		return nil, err
	}

	return &wdb.FPlayerRank{FBasePlayerRank: player}, nil
}

func GetMyEventRank(userId cms.FUserId, serverId cms.FServerId,
	rankingType cms.ERankingType, resetCounter int) (int, error) {

	rankingKey := MakeEventRankingKey(serverId, rankingType, resetCounter)

	rank, err := ZRevRank(rankingKey, userId)
	if err == nil {
		return int(rank) + 1, nil
	}
	if err == GErrNil {
		return 0, nil
	}

	return 0, err
}

func HasArenaGirlRank(userId cms.FUserId, clusterId cms.FClusterId,
	resetCounter int) (bool, error) {

	rankingKey := MakeArenaGirlRankingKey(clusterId, resetCounter)
	_, err := ZRevRank(rankingKey, userId)

	if err == nil {
		return true, nil
	}

	if errors.Is(err, GErrNil) {
		return false, nil
	}

	return false, err
}

func GetArenaGirlRank(rank *wdb.FClusterRank, clusterId cms.FClusterId, resetCounter int) error {
	rankingKey := MakeArenaGirlRankingKey(clusterId, resetCounter)
	heroKey := MakeHeroKey(rank.UserId)

	pipe := gClient.Pipeline()
	rankCmd := pipe.ZRevRankWithScore(gCtx, rankingKey, rank.UserId.String())
	getCmd := pipe.HMGet(gCtx, heroKey, GArenaGirlPlayerFields...)
	_, err := pipe.Exec(gCtx)
	if err != nil {
		return err
	}

	return parseClusterRank(rankCmd, getCmd, rank)
}

func GetArenaLordRank(rank *wdb.FClusterRank, clusterId cms.FClusterId, resetCounter int) error {
	rankingKey := MakeArenaLordRankingKey(clusterId, resetCounter)
	heroKey := MakeHeroKey(rank.UserId)

	pipe := gClient.Pipeline()
	rankCmd := pipe.ZRevRankWithScore(gCtx, rankingKey, rank.UserId.String())
	getCmd := pipe.HMGet(gCtx, heroKey, GArenaLordPlayerFields...)
	_, err := pipe.Exec(gCtx)
	if err != nil {
		return err
	}

	return parseClusterRank(rankCmd, getCmd, rank)
}

func GetGuildReyjaRank(rank *wdb.FGuildRank, clusterId cms.FClusterId, resetCounter int) error {
	rankingKey := MakeGuildReyjaRankingKey(clusterId, resetCounter)
	guildKey := MakeGuildKey(rank.GuildId)

	pipe := gClient.Pipeline()
	rankCmd := pipe.ZRevRankWithScore(gCtx, rankingKey, rank.GuildId.String())
	getCmd := pipe.HMGet(gCtx, guildKey, GGuildReyjaPlayerFields...)
	_, err := pipe.Exec(gCtx)
	if err != nil {
		return err
	}

	return parseClusterRank(rankCmd, getCmd, rank)
}

func GetGuildMemberReyjaScore(guildId cms.FGuildId,
	resetCounter int) (map[cms.FUserId]float64, error) {

	memberScoreKey := MakeGuildMemberReyjaScoreKey(guildId, resetCounter)

	fields, err := gClient.HGetAll(gCtx, memberScoreKey).Result()
	if err != nil {
		return nil, err
	}

	scores := make(map[cms.FUserId]float64, len(fields))
	for userIdStr, scoreStr := range fields {
		userId, err := strconv.Atoi(userIdStr)
		if err != nil {
			return nil, fmt.Errorf("invalid user id %s: %w", userIdStr, err)
		}

		score, err := strconv.Atoi(scoreStr)
		if err != nil {
			return nil, fmt.Errorf("invalid score %s for user %s: %w", scoreStr, userIdStr, err)
		}

		scores[cms.FUserId(userId)] = float64(score)
	}

	return scores, nil
}

func MakeRankingKeyWithoutCounter(serverId cms.FServerId, rankingName string) string {
	return fmt.Sprintf("server:%d:%s_ranking", serverId, rankingName)
}

func MakeRankingKeyWithCounter(serverId cms.FServerId, rankingName string, counter int) string {
	return fmt.Sprintf("server:%d:%s_ranking:%d", serverId, rankingName, counter)
}

func MakeClusterRankingKeyWithoutCounter(clusterId cms.FClusterId, rankingName string) string {
	return fmt.Sprintf("cluster:%d:%s_ranking", clusterId, rankingName)
}

func MakeClusterRankingKeyWithCounter(clusterId cms.FClusterId,
	rankingName string, counter int) string {

	return fmt.Sprintf("cluster:%d:%s_ranking:%d", clusterId, rankingName, counter)
}

func MakeGuildMemberScoreKeyWithCounter(guildId cms.FGuildId,
	rankingName string, resetCounter int) string {
	return fmt.Sprintf("guild:%d:%s_score:%d", guildId, rankingName, resetCounter)
}

func MakeAdvRankingKey(serverId cms.FServerId) string {
	return MakeRankingKeyWithoutCounter(serverId, "adv")
}

func MakeMateAdvRankingKey(serverId cms.FServerId) string {
	return MakeRankingKeyWithoutCounter(serverId, GMateAdvRankingName)
}

func MakeMateAdvRankingKeyInCluster(clusterId cms.FClusterId) string {
	return MakeClusterRankingKeyWithoutCounter(clusterId,
		MakeClusterRankingName(cms.RankingTypeMateStage))
}

func MakeAntRankingName(packNo cms.FDgAntPackNo) string {
	return fmt.Sprintf("ant%d", packNo)
}

func MakeAntRankingKey(serverId cms.FServerId, packNo cms.FDgAntPackNo, resetCounter int) string {
	return MakeRankingKeyWithCounter(serverId, MakeAntRankingName(packNo), resetCounter)
}

func MakeGuildReyjaRankingKey(clusterId cms.FClusterId, resetCounter int) string {
	return MakeClusterRankingKeyWithCounter(clusterId,
		MakeClusterRankingName(cms.RankingTypeGuildReyja), resetCounter)
}

func MakeGuildMemberReyjaScoreKey(guildId cms.FGuildId, resetCounter int) string {
	return MakeGuildMemberScoreKeyWithCounter(guildId,
		MakeClusterRankingName(cms.RankingTypeGuildMemberReyja), resetCounter)
}

func MakeArenaGirlRankingKey(clusterId cms.FClusterId, resetCounter int) string {
	return MakeClusterRankingKeyWithCounter(clusterId,
		MakeClusterRankingName(cms.RankingTypeArenaGirlWeekly), resetCounter)
}

func MakeArenaRecordsKey(rtype cms.ERankingType, resetCounter int) string {
	return fmt.Sprintf("arena_records:%s:%d", rtype.String(), resetCounter)
}

func MakeArenaLordRankingKey(clusterId cms.FClusterId, resetCounter int) string {
	return MakeClusterRankingKeyWithCounter(clusterId,
		MakeClusterRankingName(cms.RankingTypeArenaLordWeekly), resetCounter)
}

func MakeClusterRankingName(rankingType cms.ERankingType) string {
	return rankingType.String()
}

func GetAntFinishedUmField(packNo cms.FDgAntPackNo) string {
	if packNo == cms.FreyjaMAntPackNo {
		return GMAntFinishedUmField
	}
	return GPAntFinishedUmField
}

func MakeRankingSettleKey(rankingName string, serverId cms.FServerId) string {
	return fmt.Sprintf("server:%d:%s_ranking_settle", serverId, rankingName)
}

func MakeRankingSettleClusterKey(rankingName string, clusterId cms.FClusterId) string {
	return fmt.Sprintf("cluster:%d:%s_ranking_settle", clusterId, rankingName)
}

func MakeRankingSettleKeyByName(rankingName string) string {
	return fmt.Sprintf("%s_ranking_settle", rankingName)
}

func MakeAdvRankingSettleKey(serverId cms.FServerId) string {
	return MakeRankingSettleKey("adv", serverId)
}

func MakeMateAdvRankingSettleKey(serverId cms.FServerId) string {
	return MakeRankingSettleKey(GMateAdvRankingName, serverId)
}

func MakeAntRankingSettleKey(serverId cms.FServerId, packNo cms.FDgAntPackNo) string {
	return MakeRankingSettleKey(MakeAntRankingName(packNo), serverId)
}

func MakeGuildReyjaRankingSettleKey(clusterId cms.FClusterId) string {
	return MakeRankingSettleClusterKey(MakeClusterRankingName(cms.RankingTypeGuildReyja), clusterId)
}

func MakeHeroKey(userId cms.FUserId) string {
	return fmt.Sprintf("hero:%d", userId)
}

func MakeGuildKey(guildId cms.FGuildId) string {
	return fmt.Sprintf("guild:%d", guildId)
}

func MakeDgMainRankingName(rankingType cms.ERankingType) string {
	return rankingType.String()
}

func MakeDgMainRankingKey(serverId cms.FServerId, rankingType cms.ERankingType, resetCounter int) string {
	return MakeRankingKeyWithCounter(serverId, MakeDgMainRankingName(rankingType), resetCounter)
}

func MakeFestivalRankingKey(
	serverId cms.FServerId, resetContent cms.EResetContent, resetCounter int) string {

	return MakeRankingKeyWithCounter(serverId, MakeFestivalRankingName(resetContent), resetCounter)
}

func MakeFestivalRankingName(resetContent cms.EResetContent) string {
	return resetContent.String()
}

func MakeEventRankingKey(
	serverId cms.FServerId, rankingType cms.ERankingType, resetCounter int) string {

	return MakeRankingKeyWithCounter(serverId, MakeEventRankingName(rankingType), resetCounter)
}

func MakeEventRankingName(rankingType cms.ERankingType) string {
	return rankingType.String()
}

func MakeChatTranslationKey(userMessage, targetLang string) string {
	return fmt.Sprintf("translation:chat:%s:%s", targetLang, userMessage)
}

func GetArenaRecords(userId cms.FUserId, rtype cms.ERankingType, resetCounter int) (string, error) {
	recordsKey := MakeArenaRecordsKey(rtype, resetCounter)

	str, err := HGet(recordsKey, userId.String())
	if err != nil {
		if !errors.Is(err, GErrNil) {
			return "", err
		}
		return "", nil
	}

	return str, nil
}

func AddGuildApplicant(guildId cms.FGuildId, userId cms.FUserId) error {
	guildKey := fmt.Sprintf("guild:%d:applicants", guildId)

	pipe := gClient.Pipeline()
	pipe.SAdd(gCtx, guildKey, userId.String())
	_, err := pipe.Exec(gCtx)
	return err
}

func RemoveGuildApplicant(guildId cms.FGuildId, userId cms.FUserId) error {
	guildKey := fmt.Sprintf("guild:%d:applicants", guildId)

	pipe := gClient.Pipeline()
	pipe.SRem(gCtx, guildKey, userId.String())
	_, err := pipe.Exec(gCtx)
	return err
}

func GetGuildApplicants(guildId cms.FGuildId) (map[cms.FUserId]struct{}, error) {
	guildKey := fmt.Sprintf("guild:%d:applicants", guildId)
	applicants, err := gClient.SMembers(gCtx, guildKey).Result()
	if err != nil {
		return nil, err
	}

	ret := make(map[cms.FUserId]struct{}, len(applicants))
	for _, applicant := range applicants {
		userId, err := strconv.Atoi(applicant)
		if err != nil {
			continue
		}
		ret[cms.FUserId(userId)] = struct{}{}
	}
	return ret, nil
}

func AddGuildContrib(guildId cms.FGuildId, userId cms.FUserId, contrib, resetCounter int) error {
	totalContribKey := fmt.Sprintf("guild:%d:contrib", guildId)
	weeklyContribKey := fmt.Sprintf("guild:%d:contrib_weekly:%d", guildId, resetCounter)

	pipe := gClient.Pipeline()
	pipe.HIncrBy(gCtx, totalContribKey, userId.String(), int64(contrib))
	pipe.HIncrBy(gCtx, weeklyContribKey, userId.String(), int64(contrib))
	_, err := pipe.Exec(gCtx)
	return err
}

func DeleteGuildContrib(guildId cms.FGuildId, userId cms.FUserId, resetCounter int) error {
	totalContribKey := fmt.Sprintf("guild:%d:contrib", guildId)
	weeklyContribKey := fmt.Sprintf("guild:%d:contrib_weekly:%d", guildId, resetCounter)

	pipe := gClient.Pipeline()
	pipe.HDel(gCtx, totalContribKey, userId.String())
	pipe.HDel(gCtx, weeklyContribKey, userId.String())
	_, err := pipe.Exec(gCtx)
	return err
}

func GetGuildContribs(guildId cms.FGuildId, resetCounter int) (map[cms.FUserId]int, map[cms.FUserId]int, error) {
	totalContribKey := fmt.Sprintf("guild:%d:contrib", guildId)
	contribs, err := gClient.HGetAll(gCtx, totalContribKey).Result()
	if err != nil {
		return nil, nil, err
	}

	weeklyContribKey := fmt.Sprintf("guild:%d:contrib_weekly:%d", guildId, resetCounter)
	weeklyContribs, err := gClient.HGetAll(gCtx, weeklyContribKey).Result()
	if err != nil {
		return nil, nil, err
	}

	totalContrib := make(map[cms.FUserId]int, len(contribs))
	for userIdStr, contribStr := range contribs {
		userId, err := strconv.Atoi(userIdStr)
		if err != nil {
			continue
		}
		contrib, err := strconv.Atoi(contribStr)
		if err != nil {
			continue
		}
		totalContrib[cms.FUserId(userId)] = contrib
	}

	weeklyContrib := make(map[cms.FUserId]int, len(weeklyContribs))
	for userIdStr, contribStr := range weeklyContribs {
		userId, err := strconv.Atoi(userIdStr)
		if err != nil {
			continue
		}
		contrib, err := strconv.Atoi(contribStr)
		if err != nil {
			continue
		}
		weeklyContrib[cms.FUserId(userId)] = contrib
	}

	return totalContrib, weeklyContrib, nil
}

func DeleteGuild(guildId cms.FGuildId) error {
	pattern := fmt.Sprintf("guild:%d:*", guildId)

	var cursor uint64
	var keys []string
	for {
		var scanKeys []string
		var err error
		scanKeys, cursor, err = gClient.Scan(gCtx, cursor, pattern, 10).Result()
		if err != nil {
			return err
		}
		keys = append(keys, scanKeys...)
		if cursor == 0 {
			break
		}
	}

	if len(keys) == 0 {
		return nil
	}

	pipe := gClient.Pipeline()
	for _, key := range keys {
		pipe.Del(gCtx, key)
	}
	_, err := pipe.Exec(gCtx)
	return err
}

func UpdateGuildNotice(guildId cms.FGuildId, notice string) error {
	guildKey := fmt.Sprintf("guild:%d:notice", guildId)

	pipe := gClient.Pipeline()
	pipe.Set(gCtx, guildKey, notice, 0)
	_, err := pipe.Exec(gCtx)
	return err
}

func GuildGetNotice(guildId cms.FGuildId) string {
	guildKey := fmt.Sprintf("guild:%d:notice", guildId)

	notice, err := gClient.Get(gCtx, guildKey).Result()
	if err != nil {
		return ""
	}
	return notice
}

func GetUserGuildId(userId cms.FUserId) cms.FGuildId {
	heroKey := MakeHeroKey(userId)
	guildIdStr, err := gClient.HGet(gCtx, heroKey, GGuildIdField).Result()
	if err != nil {
		return cms.GuildIdInvalid
	}
	guildId, err := strconv.Atoi(guildIdStr)
	if err != nil {
		return cms.GuildIdInvalid
	}
	return cms.FGuildId(guildId)
}

func GetChatTranslation(userMessage, targetLang string) (string, error) {
	translationKey := MakeChatTranslationKey(userMessage, targetLang)

	return gClient.Get(gCtx, translationKey).Result()
}

func SaveChatTranslation(userMessage, targetLang, targetMessage string,
	expiration time.Duration) error {

	translationKey := MakeChatTranslationKey(userMessage, targetLang)

	_, err := gClient.Set(gCtx, translationKey, targetMessage, expiration).Result()

	return err
}

func makeAntFinishedUmField(packNo cms.FDgAntPackNo) string {
	return fmt.Sprintf("ant%d_finished_um", packNo)
}

func makeDgMainFinishedUmField(catNo cms.FDgMainCategoryNo) string {
	return fmt.Sprintf("dg_main%d_finished_um", catNo)
}

func makeGuildFinishedUmField(rankingType cms.ERankingType) string {
	return fmt.Sprintf("guild%d_finished_um", rankingType)
}

func makeArenaFinishedUmField(rankingType cms.ERankingType) string {
	return fmt.Sprintf("%s_finished_um", rankingType.String())
}

func getRank(rankingKey string, userId cms.FUserId,
	fields []string) (*wdb.FBasePlayerRank, error) {

	heroKey := MakeHeroKey(userId)

	pipe := gClient.Pipeline()
	rankCmd := pipe.ZRevRankWithScore(gCtx, rankingKey, userId.String())
	getCmd := pipe.HMGet(gCtx, heroKey, fields...)
	_, err := pipe.Exec(gCtx)
	if err != nil {
		return nil, err
	}

	player := &wdb.FBasePlayerRank{UserId: userId}

	if err := parseHeroForRanker(getCmd, player); err != nil {
		return nil, err
	}

	rank := rankCmd.Val()
	player.Rank = int(rank.Rank) + 1 // 0-based to 1-based
	player.Score = rank.Score

	return player, nil
}

func parseHeroForRanker(cmd *redis.SliceCmd, ranker *wdb.FBasePlayerRank) error {
	fieldVals, err := sliceCmdValToStrings(cmd.Val())
	if err != nil {
		return err
	}

	fieldIndex := 0
	if len(fieldVals) <= fieldIndex {
		return fmt.Errorf("no nickname field")
	}
	ranker.Nickname = fieldVals[fieldIndex]

	fieldIndex++
	if len(fieldVals) <= fieldIndex {
		return fmt.Errorf("no level field")
	}
	if lv, err := strconv.Atoi(fieldVals[fieldIndex]); err != nil {
		return fmt.Errorf("redis lv to int: %w", err)
	} else {
		ranker.Lv = lv
	}

	fieldIndex++
	if len(fieldVals) <= fieldIndex {
		// win time은 없을 수 있다
		return nil
	}
	if umVal, err := strconv.ParseInt(fieldVals[fieldIndex], 10, 64); err != nil {
		return fmt.Errorf("um val to int64: %v", err)
	} else {
		ranker.WinTime = time.UnixMilli(umVal)
	}

	return nil
}

func parseClusterRank(rankCmd *redis.RankWithScoreCmd, getCmd *redis.SliceCmd,
	rank wdb.IClusterRank) error {

	fieldVals, err := sliceCmdValToStrings(getCmd.Val())
	if err != nil {
		return err
	}

	if err := rank.ParseRedisFields(fieldVals); err != nil {
		return fmt.Errorf("parsing fields: %w", err)
	}

	rankVal := rankCmd.Val()
	rank.ClusterRank().Rank = int(rankVal.Rank) + 1 // 0-based to 1-based
	rank.ClusterRank().Score = rankVal.Score

	return nil
}

func sliceCmdValToStrings(cmdVal []interface{}) ([]string, error) {
	res := make([]string, len(cmdVal))

	nilCount := 0

	for i, v := range cmdVal {
		if v == nil {
			nilCount++
			continue
		}

		var ok bool
		res[i], ok = v.(string)
		if !ok {
			return nil, GErrNotString
		}
	}

	if nilCount == len(cmdVal) {
		return nil, GErrNil
	}

	return res, nil
}

func saveArenaCombat(rankingKey, recordsKey, umField string,
	userId, oppId cms.FUserId, myScore, oppScore int,
	userRecord, oppRecord []byte) error {

	heroKey := MakeHeroKey(userId)
	umVal := time.Now().UnixMilli()

	pipe := gClient.Pipeline()

	pipe.HSet(gCtx, heroKey, umField, umVal)
	pipe.HSet(gCtx, recordsKey, userId.String(), userRecord)
	pipe.ZAdd(gCtx, rankingKey, redis.Z{Score: float64(myScore), Member: int(userId)})

	if len(oppRecord) != 0 {
		pipe.HSet(gCtx, recordsKey, oppId.String(), oppRecord)
		pipe.ZAdd(gCtx, rankingKey, redis.Z{Score: float64(oppScore), Member: int(oppId)})
	}

	_, err := pipe.Exec(gCtx)

	return err
}

func GetHeroNameAndServerId(userId cms.FUserId) (string, cms.FServerId, error) {
	heroKey := MakeHeroKey(userId)

	fields, err := gClient.HMGet(gCtx, heroKey, GNicknameField, GServerIdField).Result()
	if err != nil {
		return "", 0, err
	}
	if len(fields) != 2 || fields[0] == nil || fields[1] == nil {
		return "", 0, fmt.Errorf("missing fields: nickname=%v serverId=%v", fields[0], fields[1])
	}

	name := fmt.Sprint(fields[0])
	sidStr := fmt.Sprint(fields[1])
	sid, err := strconv.Atoi(sidStr)
	if err != nil {
		return "", 0, fmt.Errorf("invalid server id %v: %w", sidStr, err)
	}

	return name, cms.FServerId(sid), nil
}

func AddBattlefieldHistory(
	clusterId cms.FClusterId,
	zoneNo cms.FBattlefieldZoneNo,
	attackerUserId cms.FUserId, attackerUserName string, attackerServerId cms.FServerId, attackerGuildName string,
	defenderUserId cms.FUserId, defenderUserName string, defenderServerId cms.FServerId, defenderGuildName string,
	bWin bool, historyUs cms.FI64Id,
) error {
	historyKey := fmt.Sprintf("battlefield_history:%d", clusterId)

	payload := co.FBattlefieldHistory{
		BattlefieldZoneNo: zoneNo,
		AttackerUserId:    attackerUserId,
		AttackerUserName:  attackerUserName,
		AttackerServerId:  attackerServerId,
		AttackerGuildName: attackerGuildName,
		DefenderUserId:    defenderUserId,
		DefenderUserName:  defenderUserName,
		DefenderServerId:  defenderServerId,
		DefenderGuildName: defenderGuildName,
		Win:               bWin,
		HistoryUs:         historyUs,
	}

	raw, err := json.Marshal(payload)
	if err != nil {
		return fmt.Errorf("marshal FBattlefieldHistory: %w", err)
	}

	_, err = gClient.XAdd(gCtx, &redis.XAddArgs{
		Stream: historyKey,
		MaxLen: 100,
		Approx: true,
		ID:     "*",
		Values: []interface{}{"data", string(raw)},
	}).Result()

	return err
}

func GetBattlefieldHistories(clusterId cms.FClusterId) ([]co.FBattlefieldHistory, error) {
	historyKey := fmt.Sprintf("battlefield_history:%d", clusterId)

	msgs, err := gClient.XRange(gCtx, historyKey, "-", "+").Result()
	if err != nil {
		if err == redis.Nil {
			return []co.FBattlefieldHistory{}, nil
		}
		return nil, fmt.Errorf("range %s: %w", historyKey, err)
	}

	out := make([]co.FBattlefieldHistory, 0, len(msgs))
	for _, m := range msgs {
		rawAny, ok := m.Values["data"]
		if !ok {
			continue
		}
		rawStr, ok := rawAny.(string)
		if !ok {
			rawStr = fmt.Sprintf("%v", rawAny)
		}
		var h co.FBattlefieldHistory
		if e := json.Unmarshal([]byte(rawStr), &h); e != nil {
			continue
		}
		out = append(out, h)
	}

	return out, nil
}
*/
