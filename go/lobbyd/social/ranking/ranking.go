package ranking

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"database/sql"
	"fmt"
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/hack"
	"fs1/lobbyd/session"
	"fs1/lobbyd/social/ranking/provider"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/wredis"
	"fs1/proto/co"
	"runtime"
	"slices"
	"sort"
	"strconv"
	"strings"
	"sync"
	"sync/atomic"
	"time"
)

type fTieRanker struct {
	id      string
	breaker int64 // secondary score to break tie
	mine    bool
}

type fReloadAdvJob struct {
	advType    cms.EAdvType
	userId     cms.FUserId
	nickname   string
	serverId   cms.FServerId
	serverFlag int8
	lv         int
	score      uint64
	winTime    time.Time
}

type fRefreshRankingRes[T wdb.IPlayerRank] struct {
	serverId  cms.FServerId
	serverAdv *FServerRanking[T]
	err       error
}

type fRefreshAntRes = fRefreshRankingRes[*wdb.FPlayerRank]
type fRefreshAdvRes = fRefreshRankingRes[*wdb.FPlayerStageRank]

type fSettleAdvYard struct {
	serverId        cms.FServerId
	settleKey       string
	shouldSettle    bool
	oldResetCounter int
	curResetCounter int
	cfgTopCount     int
	top             []*wdb.FPlayerStageRank
}

const GGeneralMinScore = 1
const GDamageMinScore = 1
const GScoreShiftForSoftTieBreak = 1000000 // SoftTieBreak(페스티벌, 이벤트) 점수의 뒷 6자리는 시간 점수
const GMaxOriScoreForSoftTieBreak = 9007199254

var GAdvMinScore uint64

// set by parent(social.go)
var GNewGuildRank func(base *wdb.FBaseClusterRank) *wdb.FGuildRank
var GNewGuildMemberScore func(guildId cms.FGuildId) []co.FGuildMemberScore

var gWg sync.WaitGroup
var gQuitCh chan struct{}

var gManagers map[cms.ERankingType]*FManager[*wdb.FPlayerRank]
var gStageManagers map[cms.ERankingType]*FManager[*wdb.FPlayerStageRank]
var gClusterManagers map[cms.ERankingType]*FClusterManager[*wdb.FClusterRank]
var gGuildManagers map[cms.ERankingType]*FClusterManager[*wdb.FGuildRank]
var gRefreshManagers map[cms.ERankingType]*FRefreshManager
var gClusterProviders map[cms.ERankingType]*provider.FClusterProvider

func Init() error {
	GAdvMinScore = wdb.ConvertToAdvScore(1, cms.GetFirstStageNo())

	gQuitCh = make(chan struct{})

	gManagers = map[cms.ERankingType]*FManager[*wdb.FPlayerRank]{}
	gStageManagers = map[cms.ERankingType]*FManager[*wdb.FPlayerStageRank]{}
	gClusterManagers = map[cms.ERankingType]*FClusterManager[*wdb.FClusterRank]{}
	gGuildManagers = map[cms.ERankingType]*FClusterManager[*wdb.FGuildRank]{}
	gRefreshManagers = map[cms.ERankingType]*FRefreshManager{}
	gClusterProviders = map[cms.ERankingType]*provider.FClusterProvider{}

	if err := initAdv(); err != nil {
		return err
	}

	if err := initAnt(); err != nil {
		return err
	}

	if err := initDgMain(); err != nil {
		return err
	}

	if err := initFestival(); err != nil {
		return err
	}

	if err := initFestivalStage(); err != nil {
		return err
	}

	if err := initEvent(); err != nil {
		return err
	}

	if err := initGuild(); err != nil {
		return err
	}

	if err := initGuildRaid(); err != nil {
		return err
	}

	if err := initArena(); err != nil {
		return err
	}

	zapper.Info("Initialized ranking")

	return nil
}

// this is mainly used internally, but exported to benchmark
func ReloadRedisAdv() error {
	return reloadRedisAdvWithType(cms.AdvTypeHero)
}

func ReloadRedisMateAdv() error {
	return reloadRedisAdvWithType(cms.AdvTypeMate)
}

func Shutdown() {
	close(gQuitCh)
	gWg.Wait()
}

func GetServerRanking(serverId cms.FServerId,
	rankingType cms.ERankingType) *FServerRanking[*wdb.FPlayerRank] {

	man, ok := gManagers[rankingType]
	if !ok {
		return nil
	}
	rank := man.ranking.Load()

	if rank == nil {
		return nil
	}

	return rank.Servers[serverId]
}

func GetStageServerRanking(serverId cms.FServerId,
	rankingType cms.ERankingType) *FServerRanking[*wdb.FPlayerStageRank] {

	man, ok := gStageManagers[rankingType]
	if !ok {
		return nil
	}
	rank := man.ranking.Load()

	if rank == nil {
		return nil
	}

	return rank.Servers[serverId]
}

func GetClusterGuildRanking(clusterId cms.FClusterId,
	rankingType cms.ERankingType) *FClusterRanking[*wdb.FGuildRank] {

	man, ok := gGuildManagers[rankingType]
	if !ok {
		return nil
	}
	rank := man.ranking.Load()

	if rank == nil {
		return nil
	}

	return rank.Clusters[clusterId]
}

func Register(userId cms.FUserId, store *genv.FStore) error {
	myHero := store.Hero
	myAdv := store.Adv
	myRankingCheckIn := &store.CheckIn.Ranking

	dbRanking := wdb.FRegisterRanking{
		UserId:          userId,
		ServerId:        myHero.RegServer.ServerId,
		ServerFlag:      myHero.RegServer.ServerFlag | genv.ServerFlagLookupSavedAll | genv.ServerFlagRegisteredRanking,
		AdvResetCounter: genv.GResetCounter(cms.ResetContentAdvWeekly),
	}

	if err := wdb.RegisterRanking(&dbRanking); err != nil {
		return err
	}

	myHero.RegServer.ServerFlag = dbRanking.ServerFlag
	myRankingCheckIn.AdvRankCandi.RecentRc = dbRanking.AdvResetCounter

	serverId := myHero.RegServer.ServerId
	score := wdb.ConvertToAdvScore(myAdv.HighestStageDiff, myAdv.HighestStageNo)
	return wredis.SaveAdv(userId, serverId, score, myAdv.HighestStageTime,
		wredis.GServerFlagField, dbRanking.ServerFlag)
}

func RegisterArena(userId cms.FUserId, store *genv.FStore,
	girlCombatPower, lordCombatPower float64) error {

	myHero := store.Hero

	dbRanking := wdb.FRegisterArena{
		UserId:          userId,
		ServerFlag:      myHero.RegServer.ServerFlag | genv.ServerFlagRegisteredArena,
		GirlCombatPower: girlCombatPower,
		LordCombatPower: lordCombatPower,
	}

	if err := wdb.RegisterArena(&dbRanking); err != nil {
		return err
	}

	myHero.RegServer.ServerFlag = dbRanking.ServerFlag
	myHero.GirlCombatPower = girlCombatPower
	myHero.LordCombatPower = lordCombatPower
	resetCounter := genv.GResetCounter(cms.ResetContentArenaWeekly)
	myHero.Pvp.Arena.ResetCounter = resetCounter

	girlScore, lordScore := cms.GetArenaBaseScores()

	girlRank := provider.NewClusterRankWith(userId, store, girlScore, girlCombatPower)
	lordRank := provider.NewClusterRankWith(userId, store, lordScore, lordCombatPower)

	clusterId := myHero.RegServer.ClusterId
	gClusterProviders[cms.RankingTypeArenaGirlWeekly].Register(clusterId, resetCounter, girlRank)
	gClusterProviders[cms.RankingTypeArenaLordWeekly].Register(clusterId, resetCounter, lordRank)

	redisGirlCombatPower := fmt.Sprintf("%.0f", store.Hero.GirlCombatPower)
	redisLordCombatPower := fmt.Sprintf("%.0f", store.Hero.LordCombatPower)

	return wredis.SaveAllArenas(userId, myHero.RegServer.ClusterId, resetCounter,
		girlScore, lordScore,
		wredis.GServerFlagField, dbRanking.ServerFlag,
		wredis.GGirlCombatPowerField, redisGirlCombatPower,
		wredis.GLordCombatPowerField, redisLordCombatPower)
}

func ReregisterArena(userId cms.FUserId, store *genv.FStore, resetCounter int) error {
	myHero := store.Hero

	girlScore, lordScore := cms.GetArenaBaseScores()

	girlRank := provider.NewClusterRankWith(userId, store, girlScore, myHero.GirlCombatPower)
	lordRank := provider.NewClusterRankWith(userId, store, lordScore, myHero.LordCombatPower)

	clusterId := myHero.RegServer.ClusterId
	gClusterProviders[cms.RankingTypeArenaGirlWeekly].Register(clusterId, resetCounter, girlRank)
	gClusterProviders[cms.RankingTypeArenaLordWeekly].Register(clusterId, resetCounter, lordRank)

	return wredis.SaveAllArenas(userId, myHero.RegServer.ClusterId, resetCounter,
		girlScore, lordScore)
}

func SaveAdv(s *session.FSession, colorVal float64) error {
	userId := s.UserId()
	myHero := s.Store().Hero
	serverId := myHero.RegServer.ServerId
	myAdv := s.Store().Adv

	hack.DetectRanking(s, cms.RankingTypeStage, colorVal)

	var score uint64
	if s.IsSavingRankingBlocked() {
		score = GAdvMinScore
	} else {
		score = wdb.ConvertToAdvScore(myAdv.HighestStageDiff, myAdv.HighestStageNo)
	}

	if err := wredis.SaveAdv(userId, serverId, score, myAdv.HighestStageTime); err != nil {
		return err
	}

	return nil
}

func SaveAdvWithType(advType cms.EAdvType, s *session.FSession, colorVal float64) error {
	if advType == cms.AdvTypeHero {
		return SaveAdv(s, colorVal)
	}

	// mate

	userId := s.UserId()
	myHero := s.Store().Hero
	serverId := myHero.RegServer.ServerId
	clusterId := myHero.RegServer.ClusterId
	myAdv := s.Store().MateReg.Adv

	hack.DetectRanking(s, cms.RankingTypeMateStage, colorVal)

	var score uint64
	if s.IsSavingRankingBlocked() {
		score = GAdvMinScore
	} else {
		score = wdb.ConvertToAdvScore(myAdv.HighestStageDiff, myAdv.HighestStageNo)
	}

	var err error
	if gconf.GameRule.MateAdvRankingInCluster {
		err = wredis.SaveMateAdvInCluster(userId, clusterId, score, myAdv.HighestStageTime)
	} else {
		err = wredis.SaveMateAdv(userId, serverId, score, myAdv.HighestStageTime)
	}

	if err != nil {
		return err
	}

	return nil
}

func SaveArenaCombat(yard provider.IArenaCombatYard) error {

	provider, ok := gClusterProviders[yard.RankingType()]
	if !ok {
		return fmt.Errorf("unknown ranking type: %v", yard.RankingType())
	}

	return provider.SaveArenaCombat(yard)
}

func UpdateArenaUserNickname(s *session.FSession) {
	if !s.Store().Hero.IsRegisteredArena() {
		return
	}

	for _, provider := range gClusterProviders {
		if err := provider.UpdateUserNickname(s); err != nil {
			zapper.Warn("Failed to update arena user nickname", "UserId", s.NumUserId(), "Error", err)
		}
	}
}

func UpdateArenaUserCombatPower(s *session.FSession) {
	if !s.Store().Hero.IsRegisteredArena() {
		return
	}

	for _, provider := range gClusterProviders {
		if err := provider.UpdateUserCombatPower(s); err != nil {
			zapper.Warn("Failed to update arena user combat power", "UserId", s.NumUserId(), "Error", err)
		}
	}
}

func UpdateArenaUserChatProfile(s *session.FSession) {
	if !s.Store().Hero.IsRegisteredArena() {
		return
	}

	for _, provider := range gClusterProviders {
		if err := provider.UpdateUserChatProfile(s); err != nil {
			zapper.Warn("Failed to update arena user chat profile", "UserId", s.NumUserId(), "Error", err)
		}
	}
}

func UpdateArenaUserGuild(guild *genv.FRankUserGuild) {
	for _, provider := range gClusterProviders {
		if err := provider.UpdateUserGuild(guild); err != nil {
			zapper.Warn("Failed to update arena user guild", "UserId", int(guild.UserId), "Error", err)
		}
	}
}

func GetArenaRecords(userId cms.FUserId, rtype cms.ERankingType) []co.FArenaRecord {
	provider, ok := gClusterProviders[rtype]
	if !ok {
		return nil
	}

	return provider.GetArenaRecords(userId)
}

func SaveAnt(s *session.FSession, dbAnt *wdb.FDgAntScore) error {
	myHero := s.Store().Hero
	userId := dbAnt.UserId
	serverId := myHero.RegServer.ServerId
	packNo := dbAnt.AntPackNo
	resetCounter := int(dbAnt.DgScore.ResetCounter)
	score := dbAnt.DgScore.HighestScore

	switch packNo {
	case cms.FreyjaMAntPackNo:
		hack.DetectRanking(s, cms.RankingTypeAntMagic, score)
	case cms.FreyjaPAntPackNo:
		hack.DetectRanking(s, cms.RankingTypeAntPhysical, score)
	default:
		return fmt.Errorf("cannot save ant ranking for invalid ant pack no: %d", packNo)
	}

	if s.IsSavingRankingBlocked() {
		score = GDamageMinScore
	}

	return wredis.SaveAnt(userId, serverId, packNo, resetCounter, score, dbAnt.FinishedTime)
}

func SaveEvent(s *session.FSession,
	rankingType cms.ERankingType, oriScore int, timeScore int, resetCounter int) error {

	userId := s.UserId()
	serverId := s.Store().Hero.RegServer.ServerId

	// 기획상 이벤트 기간이 최대 23일이라 하였기 때문에 발생할 일은 없지만 혹시 모르니 가드
	if timeScore >= GScoreShiftForSoftTieBreak {
		timeScore = GScoreShiftForSoftTieBreak - 1
	}
	if timeScore < 0 {
		timeScore = 0
	}

	score := oriScore*GScoreShiftForSoftTieBreak + timeScore

	return wredis.SaveEvent(userId, serverId, rankingType, float64(score), resetCounter)
}

func SaveDgEvent(s *session.FSession,
	rankingType cms.ERankingType, score float64, resetCounter int) error {

	userId := s.UserId()
	serverId := s.Store().Hero.RegServer.ServerId

	switch rankingType {
	case cms.RankingTypeEventDg1:
		hack.DetectRanking(s, cms.RankingTypeEventDg1, score)
	case cms.RankingTypeEventDg2:
		hack.DetectRanking(s, cms.RankingTypeEventDg2, score)
	default:
		return fmt.Errorf("cannot save dg event ranking for invalid ranking type: %v", rankingType)
	}

	if s.IsSavingRankingBlocked() {
		score = GDamageMinScore
	}

	return wredis.SaveEvent(userId, serverId, rankingType, score, resetCounter)
}

func SaveFestival(s *session.FSession,
	resetContent cms.EResetContent, oriScore uint64, timeScore uint64) error {

	userId := s.UserId()
	serverId := s.Store().Hero.RegServer.ServerId
	resetCounter := genv.GServerResetCounter(serverId, resetContent)

	if timeScore >= GScoreShiftForSoftTieBreak {
		timeScore = GScoreShiftForSoftTieBreak - 1
	}

	score := oriScore*GScoreShiftForSoftTieBreak + timeScore

	return wredis.SaveFestival(userId, serverId, resetContent, resetCounter, score)
}

func SaveFestivalStage(s *session.FSession) error {
	userId := s.UserId()
	myHero := s.Store().Hero
	serverId := myHero.RegServer.ServerId
	myAdv := s.Store().Adv
	resetContent := cms.ResetContentFestivalStage

	resetCounter := genv.GServerResetCounter(serverId, resetContent)

	var score uint64
	if s.IsSavingRankingBlocked() {
		score = GAdvMinScore
	} else {
		score = wdb.ConvertToAdvScore(myAdv.HighestStageDiff, myAdv.HighestStageNo)
	}

	return wredis.SaveFestival(userId, serverId, resetContent, resetCounter, score)
}

func IncGuildReyja(s *session.FSession, resetCounter int, score float64) error {
	if s.IsSavingRankingBlocked() {
		score = GGeneralMinScore
	}

	guildId := s.Store().Hero.UserGuild.GuildId
	clusterId := s.Store().Hero.RegServer.ClusterId

	return wredis.IncGuildReyja(s.UserId(), guildId, clusterId, resetCounter, score, time.Now())
}

func GetAdvRank(userId cms.FUserId, serverId cms.FServerId) (*wdb.FPlayerStageRank, error) {
	player, err := wredis.GetAdvRank(userId, serverId)
	if err != nil {
		return nil, err
	}

	if player.Rank <= gconf.AdvRanking.BreakTieWithinRank {
		err = breakTie(wredis.MakeAdvRankingKey(serverId), wredis.GHighestStageUmField, player)
		if err != nil {
			return nil, err
		}
	}

	return player, nil
}

func GetAdvRankByType(advType cms.EAdvType, userId cms.FUserId,
	regServer *co.FRegServer) (*wdb.FPlayerStageRank, error) {

	serverId := regServer.ServerId
	clusterId := regServer.ClusterId

	if advType == cms.AdvTypeHero {
		return GetAdvRank(userId, serverId)
	}

	// mate

	if gconf.GameRule.MateAdvRankingInCluster {
		rank := provider.NewClusterRank(&wdb.FBaseClusterRank{Uint32Id: uint32(userId)})
		err := wredis.GetMateAdvRankInCluster(rank, clusterId)
		if err != nil {
			return nil, err
		}
		player := wdb.ClusterToStageRank(rank)

		if player.Rank <= gconf.AdvRanking.BreakTieWithinRank {
			err = breakTie(wredis.MakeMateAdvRankingKeyInCluster(clusterId),
				wredis.GMateHighestStageUmField, player)
			if err != nil {
				return nil, err
			}
		}

		return player, nil
	}

	player, err := wredis.GetMateAdvRank(userId, serverId)
	if err != nil {
		return nil, err
	}

	if player.Rank <= gconf.AdvRanking.BreakTieWithinRank {
		err = breakTie(wredis.MakeMateAdvRankingKey(serverId), wredis.GMateHighestStageUmField, player)
		if err != nil {
			return nil, err
		}
	}

	return player, nil
}

func GetClusterRank(userId cms.FUserId, clusterId cms.FClusterId,
	rtype cms.ERankingType, resetCounter int) (*wdb.FClusterRank, error) {

	rank := provider.NewClusterRank(&wdb.FBaseClusterRank{Uint32Id: uint32(userId)})
	var err error

	switch rtype {
	case cms.RankingTypeArenaGirlWeekly:
		err = wredis.GetArenaGirlRank(rank, clusterId, resetCounter)
	case cms.RankingTypeArenaLordWeekly:
		err = wredis.GetArenaLordRank(rank, clusterId, resetCounter)
	case cms.RankingTypeGuildRaidUser:
		err = wredis.GetGuildRaidUserRank(rank, clusterId, resetCounter)
	default:
		return nil, fmt.Errorf("cannot get cluster rank for invalid ranking type: %v", rtype)
	}

	return rank, err
}

func GetClusterRanking(clusterId cms.FClusterId,
	rankingType cms.ERankingType) *FClusterRanking[*wdb.FClusterRank] {

	man, ok := gClusterManagers[rankingType]
	if !ok {
		return nil
	}
	rank := man.ranking.Load()

	if rank == nil {
		return nil
	}

	return rank.Clusters[clusterId]
}

func GetAntRank(userId cms.FUserId, serverId cms.FServerId,
	packNo cms.FDgAntPackNo, resetCounter int) (*wdb.FPlayerRank, error) {

	return wredis.GetAntRank(userId, serverId, packNo, resetCounter)
}

func GetMyAntRank(userId cms.FUserId, serverId cms.FServerId,
	packNo cms.FDgAntPackNo, resetCounter int) (int, error) {

	return wredis.GetMyAntRank(userId, serverId, packNo, resetCounter)
}

func GetFestivalRank(userId cms.FUserId, serverId cms.FServerId,
	festivalType cms.EFestivalType, resetCounter int) (*wdb.FPlayerRank, error) {

	resetContent, _ := cms.MapFestivalTypeToResetContent(festivalType)
	return wredis.GetFestivalRank(userId, serverId, resetContent, resetCounter)
}

func GetMyFestivalRank(userId cms.FUserId, serverId cms.FServerId,
	festivalType cms.EFestivalType, resetCounter int) (int, error) {

	resetContent, _ := cms.MapFestivalTypeToResetContent(festivalType)
	return wredis.GetMyFestivalRank(userId, serverId, resetContent, resetCounter)
}

func GetFestivalStageRank(userId cms.FUserId, serverId cms.FServerId,
	resetCounter int) (*wdb.FPlayerStageRank, error) {

	return wredis.GetFestivalStageRank(userId, serverId, cms.ResetContentFestivalStage, resetCounter)
}

func GetMyEventRank(userId cms.FUserId, serverId cms.FServerId,
	rankPackRow *cms.FRankingPackRow, resetCounter int) (int, error) {
	if rankPackRow == nil {
		return 0, nil
	}

	rankingType := rankPackRow.RankingType
	return wredis.GetMyEventRank(userId, serverId, rankingType, resetCounter)
}

func GetEventRank(userId cms.FUserId, serverId cms.FServerId,
	rankPackRow *cms.FRankingPackRow, resetCounter int) (*wdb.FPlayerRank, error) {
	if rankPackRow == nil {
		return nil, nil
	}

	rankingType := rankPackRow.RankingType
	return wredis.GetEventRank(userId, serverId, rankingType, resetCounter)
}

func GetGuildRank(rankType cms.ERankingType, rank *wdb.FGuildRank, clusterId cms.FClusterId, resetCounter int) error {
	switch rankType {
	case cms.RankingTypeGuildReyja:
		return wredis.GetGuildReyjaRank(rank, clusterId, resetCounter)
	case cms.RankingTypeGuildRaid:
		return wredis.GetGuildRaidRank(rank, clusterId, resetCounter)
	default:
		return fmt.Errorf("non guild ranking type: %d", rankType)
	}
}

// scores is in-out parameter
func GetGuildMemberReyjaScore(guildId cms.FGuildId, resetCounter int,
	scores []co.FGuildMemberScore) error {

	allScores, err := wredis.GetGuildMemberReyjaScore(guildId, resetCounter)
	if err != nil {
		if err == wredis.GErrNil {
			return nil
		}
		return err
	}

	if len(allScores) == 0 {
		return nil
	}

	for i, v := range scores {
		scores[i].Score = allScores[v.UserId]
	}

	slices.SortFunc(scores, func(a, b co.FGuildMemberScore) int {
		if a.Score > b.Score {
			return -1
		} else if a.Score < b.Score {
			return 1
		}
		return 0
	})

	return nil
}

func RankingTypeToScoreShift(rankingType cms.ERankingType) (int, bool) {
	switch rankingType {
	case cms.RankingTypeStage:
		return 1, true
	case cms.RankingTypeAntMagic:
		return 1, true
	case cms.RankingTypeAntPhysical:
		return 1, true
	case cms.RankingTypeFestivalSummonSkill:
		return GScoreShiftForSoftTieBreak, true
	case cms.RankingTypeFestivalStage:
		return 1, true
	case cms.RankingTypeFestivalSummonWeapon:
		return GScoreShiftForSoftTieBreak, true
	case cms.RankingTypeFestivalSummonArmor:
		return GScoreShiftForSoftTieBreak, true
	case cms.RankingTypeFestivalSummonRelic:
		return GScoreShiftForSoftTieBreak, true
	case cms.RankingTypeFestivalLumi:
		return GScoreShiftForSoftTieBreak, true
	case cms.RankingTypeFestivalDgTraining:
		return GScoreShiftForSoftTieBreak, true
	case cms.RankingTypeFestivalWeaponMasteryMagic:
		return GScoreShiftForSoftTieBreak, true
	case cms.RankingTypeFestivalWeaponMasteryPhysical:
		return GScoreShiftForSoftTieBreak, true
	case cms.RankingTypeEventPass1:
		return GScoreShiftForSoftTieBreak, true
	case cms.RankingTypeEventPass2:
		return GScoreShiftForSoftTieBreak, true
	case cms.RankingTypeEventDg1:
		return 1, true
	case cms.RankingTypeEventDg2:
		return 1, true
	case cms.RankingTypeDgMain1:
		return 1, true
	case cms.RankingTypeDgMain2:
		return 1, true
	case cms.RankingTypeGuildReyja:
		return 1, true
	case cms.RankingTypeGuildMemberReyja:
		return 1, true
	case cms.RankingTypeArenaGirlWeekly:
		return 1, true
	case cms.RankingTypeArenaGirlDaily:
		return 1, true
	case cms.RankingTypeArenaLordWeekly:
		return 1, true
	case cms.RankingTypeArenaLordDaily:
		return 1, true
	case cms.RankingTypeGuildRaid:
		return 1, true
	case cms.RankingTypeGuildRaidUser:
		return 1, true
	}

	return 1, false
}

func initAdv() error {
	if err := ReloadRedisAdv(); err != nil {
		return err
	}

	if err := ReloadRedisMateAdv(); err != nil {
		return err
	}

	man := &FManager[*wdb.FPlayerStageRank]{}
	gStageManagers[cms.RankingTypeStage] = man

	newPlayerFn := func(base *wdb.FBasePlayerRank) *wdb.FPlayerStageRank {
		player := &wdb.FPlayerStageRank{}
		player.Init(base)
		return player
	}

	if err := man.init(&fInitManParam[*wdb.FPlayerStageRank]{
		conf:           &gconf.AdvRanking,
		rankingType:    cms.RankingTypeStage,
		resetContent:   cms.ResetContentAdvWeekly,
		keyScorePolicy: eKeyScorePolicyBreakTieKeepRank,
		heroFields:     wredis.GAdvRankerHeroFields,
		newPlayerFn:    newPlayerFn,
		cmpPlayerFn:    cmpPlayerStageRank,
	}); err != nil {
		return err
	}

	if gconf.GameRule.MateAdvRankingInCluster {
		mateMan := &FClusterManager[*wdb.FClusterRank]{}
		gClusterManagers[cms.RankingTypeMateStage] = mateMan

		if err := mateMan.init(&fInitClusterManParam[*wdb.FClusterRank]{
			name:           wredis.MakeClusterRankingName(cms.RankingTypeMateStage),
			conf:           &gconf.ClusterRanking,
			rankingType:    cms.RankingTypeMateStage,
			resetContent:   cms.ResetContentAdvWeekly,
			keyScorePolicy: eKeyScorePolicyBreakTieKeepRank,
			playerFields:   wredis.GMateAdvClusterFields,
			newPlayerFn:    provider.NewClusterRank,
			cmpPlayerFn:    provider.CmpClusterRank,
		}); err != nil {
			return err
		}
	} else {
		mateMan := &FManager[*wdb.FPlayerStageRank]{}
		gStageManagers[cms.RankingTypeMateStage] = mateMan

		if err := mateMan.init(&fInitManParam[*wdb.FPlayerStageRank]{
			name:           wredis.GMateAdvRankingName,
			conf:           &gconf.AdvRanking,
			rankingType:    cms.RankingTypeMateStage,
			resetContent:   cms.ResetContentAdvWeekly,
			keyScorePolicy: eKeyScorePolicyBreakTieKeepRank,
			heroFields:     wredis.GMateAdvRankerHeroFields,
			newPlayerFn:    newPlayerFn,
			cmpPlayerFn:    cmpPlayerStageRank,
		}); err != nil {
			return err
		}
	}

	return nil
}

func initAnt() error {
	if err := removeOldRedisWithCounter(
		gconf.AntRanking.ThresholdToRemoveOld,
		cms.ResetContentDgWeekly,
		wredis.GAntRankingKeyPattern); err != nil {
		return err
	}

	pAntMan := &FManager[*wdb.FPlayerRank]{}
	mAntMan := &FManager[*wdb.FPlayerRank]{}

	gManagers[cms.RankingTypeAntPhysical] = pAntMan
	gManagers[cms.RankingTypeAntMagic] = mAntMan

	newPlayerFn := func(base *wdb.FBasePlayerRank) *wdb.FPlayerRank {
		player := &wdb.FPlayerRank{}
		player.Init(base)
		return player
	}

	if err := mAntMan.init(&fInitManParam[*wdb.FPlayerRank]{
		name:           wredis.MakeAntRankingName(cms.FreyjaMAntPackNo),
		conf:           &gconf.AntRanking,
		rankingType:    cms.RankingTypeAntMagic,
		resetContent:   cms.ResetContentDgWeekly,
		keyScorePolicy: eKeyScorePolicyIgnoreTieResetRank,
		heroFields:     wredis.GMAntRankerHeroFields,
		newPlayerFn:    newPlayerFn,
		cmpPlayerFn:    cmpPlayerRank,
	}); err != nil {
		return err
	}

	if err := pAntMan.init(&fInitManParam[*wdb.FPlayerRank]{
		name:           wredis.MakeAntRankingName(cms.FreyjaPAntPackNo),
		conf:           &gconf.AntRanking,
		rankingType:    cms.RankingTypeAntPhysical,
		resetContent:   cms.ResetContentDgWeekly,
		keyScorePolicy: eKeyScorePolicyIgnoreTieResetRank,
		heroFields:     wredis.GPAntRankerHeroFields,
		newPlayerFn:    newPlayerFn,
		cmpPlayerFn:    cmpPlayerRank,
	}); err != nil {
		return err
	}

	return nil
}

func initFestival() error {
	newPlayerFn := func(base *wdb.FBasePlayerRank) *wdb.FPlayerRank {
		player := &wdb.FPlayerRank{}
		player.Init(base)
		return player
	}

	for festivalType := range cms.FestivalScheduleByType {
		rankingType, _ := cms.MapFestivalTypeToRankingType(festivalType)
		rankingPackRow := cms.RankingPackRowsByType[rankingType]
		if rankingPackRow == nil {
			continue
		}

		resetContent, _ := cms.MapFestivalTypeToResetContent(festivalType)

		// TODO jk: ResetContent 서버 분리 적용 (old key 제거는 급하지 않기 때문에 차후 구현)
		// if err := removeOldRedisWithCounter(
		// 	gconf.FestivalRanking.ThresholdToRemoveOld,
		// 	resetContent,
		// 	wredis.GFestivalRankingKeyPattern); err != nil {
		// 	continue
		// }

		if festivalType == cms.FestivalTypeStage {
			continue
		}

		man := &FManager[*wdb.FPlayerRank]{}

		if err := man.init(&fInitManParam[*wdb.FPlayerRank]{
			name:           wredis.MakeFestivalRankingName(resetContent),
			conf:           &gconf.FestivalRanking,
			rankingType:    rankingType,
			resetContent:   resetContent,
			keyScorePolicy: eKeyScorePolicyIgnoreTieResetRank,
			heroFields:     wredis.GCommonRankerHeroFields,
			newPlayerFn:    newPlayerFn,
			cmpPlayerFn:    cmpPlayerRank,
		}); err != nil {
			return err
		}

		gManagers[rankingType] = man
	}

	return nil
}

func initFestivalStage() error {
	man := &FManager[*wdb.FPlayerStageRank]{}

	_, bIsValidSchedule := cms.FestivalScheduleByType[cms.FestivalTypeStage]
	if !bIsValidSchedule {
		return nil
	}
	rankingPackRow := cms.RankingPackRowsByType[cms.RankingTypeFestivalStage]
	if rankingPackRow == nil {
		return nil
	}

	newPlayerFn := func(base *wdb.FBasePlayerRank) *wdb.FPlayerStageRank {
		player := &wdb.FPlayerStageRank{}
		player.Init(base)
		return player
	}

	if err := man.init(&fInitManParam[*wdb.FPlayerStageRank]{
		name:           wredis.MakeFestivalRankingName(cms.ResetContentFestivalStage),
		conf:           &gconf.FestivalRanking,
		rankingType:    cms.RankingTypeFestivalStage,
		resetContent:   cms.ResetContentFestivalStage,
		keyScorePolicy: eKeyScorePolicyBreakTieResetRank,
		heroFields:     wredis.GAdvRankerHeroFields,
		newPlayerFn:    newPlayerFn,
		cmpPlayerFn:    cmpPlayerStageRank,
	}); err != nil {
		return err
	}

	gStageManagers[cms.RankingTypeFestivalStage] = man

	return nil
}

func initEvent() error {
	newPlayerFn := func(base *wdb.FBasePlayerRank) *wdb.FPlayerRank {
		player := &wdb.FPlayerRank{}
		player.Init(base)
		return player
	}

	for resetContent, packRow := range cms.ValidEventTemplatePackByResetContent {
		if packRow.PassRankingPackNoRow != nil {
			rankingType := cms.RankingTypeEventPass1
			if packRow.ResetContent == cms.ResetContentEvent2 {
				rankingType = cms.RankingTypeEventPass2
			}
			man := &FManager[*wdb.FPlayerRank]{}
			if err := man.init(&fInitManParam[*wdb.FPlayerRank]{
				name:           wredis.MakeEventRankingName(rankingType),
				conf:           &gconf.EventRanking,
				rankingType:    rankingType,
				resetContent:   resetContent,
				keyScorePolicy: eKeyScorePolicyIgnoreTieResetRank,
				heroFields:     wredis.GCommonRankerHeroFields,
				newPlayerFn:    newPlayerFn,
				cmpPlayerFn:    cmpPlayerRank,
			}); err != nil {
				return err
			}

			gManagers[rankingType] = man
		}
		if packRow.DgRankingPackNoRow != nil {
			rankingType := cms.RankingTypeEventDg1
			if packRow.ResetContent == cms.ResetContentEvent2 {
				rankingType = cms.RankingTypeEventDg2
			}
			man := &FManager[*wdb.FPlayerRank]{}
			if err := man.init(&fInitManParam[*wdb.FPlayerRank]{
				name:           wredis.MakeEventRankingName(rankingType),
				conf:           &gconf.EventRanking,
				rankingType:    rankingType,
				resetContent:   resetContent,
				keyScorePolicy: eKeyScorePolicyIgnoreTieResetRank,
				heroFields:     wredis.GCommonRankerHeroFields,
				newPlayerFn:    newPlayerFn,
				cmpPlayerFn:    cmpPlayerRank,
			}); err != nil {
				return err
			}

			gManagers[rankingType] = man
		}
	}

	return nil
}

func initGuild() error {
	if err := removeOldClusterRedisWithCounter(
		cms.RankingTypeGuildReyja,
		gconf.ClusterRanking.ThresholdToRemoveOld,
		cms.ResetContentDgWeekly,
	); err != nil {
		return err
	}

	if err := removeOldRedisWithCounter(
		gconf.ClusterRanking.ThresholdToRemoveOld,
		cms.ResetContentDgWeekly,
		wredis.GGuildMemberScoreKeyPattern); err != nil {
		return err
	}

	reyjaMan := &FClusterManager[*wdb.FGuildRank]{}

	gGuildManagers[cms.RankingTypeGuildReyja] = reyjaMan

	if err := reyjaMan.init(&fInitClusterManParam[*wdb.FGuildRank]{
		name:           wredis.MakeClusterRankingName(cms.RankingTypeGuildReyja),
		conf:           &gconf.ClusterRanking,
		rankingType:    cms.RankingTypeGuildReyja,
		resetContent:   cms.ResetContentDgWeekly,
		keyScorePolicy: eKeyScorePolicyBreakTieResetRank,
		playerFields:   wredis.GGuildReyjaPlayerFields,
		newPlayerFn:    GNewGuildRank,
		cmpPlayerFn:    cmpGuildRank,
	}); err != nil {
		return err
	}

	reyjaMemberMan := &FRefreshManager{}

	gRefreshManagers[cms.RankingTypeGuildMemberReyja] = reyjaMemberMan

	if err := reyjaMemberMan.init(&fInitRefreshManParam{
		name:         wredis.MakeClusterRankingName(cms.RankingTypeGuildMemberReyja),
		conf:         &gconf.ClusterRanking,
		rankingType:  cms.RankingTypeGuildMemberReyja,
		resetContent: cms.ResetContentDgWeekly,
		settleFn:     settleRankingTypeGuildMember,
	}); err != nil {
		return err
	}

	return nil
}

func initArena() error {
	removeList := []struct {
		rankingType  cms.ERankingType
		resetContent cms.EResetContent
	}{
		{cms.RankingTypeArenaGirlDaily, cms.ResetContentArenaDaily},
		{cms.RankingTypeArenaGirlWeekly, cms.ResetContentArenaWeekly},
		{cms.RankingTypeArenaLordDaily, cms.ResetContentArenaDaily},
		{cms.RankingTypeArenaLordWeekly, cms.ResetContentArenaWeekly},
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

	if err := removeOldArenaRecordsWithCounter(
		cms.RankingTypeArenaGirlWeekly,
		gconf.ClusterRanking.ThresholdToRemoveOld,
		cms.ResetContentArenaWeekly,
	); err != nil {
		return err
	}

	if err := removeOldArenaRecordsWithCounter(
		cms.RankingTypeArenaLordWeekly,
		gconf.ClusterRanking.ThresholdToRemoveOld,
		cms.ResetContentArenaWeekly,
	); err != nil {
		return err
	}

	agdm := &FClusterManager[*wdb.FClusterRank]{}
	gClusterManagers[cms.RankingTypeArenaGirlDaily] = agdm

	if err := agdm.init(&fInitClusterManParam[*wdb.FClusterRank]{
		name:           wredis.MakeClusterRankingName(cms.RankingTypeArenaGirlDaily),
		conf:           &gconf.ClusterRanking,
		rankingType:    cms.RankingTypeArenaGirlDaily,
		resetContent:   cms.ResetContentArenaDaily,
		keyScorePolicy: eKeyScorePolicyBreakTieResetRank,
		playerFields:   wredis.GArenaGirlPlayerFields,
		newPlayerFn:    provider.NewClusterRank,
		cmpPlayerFn:    provider.CmpClusterRank,
	}); err != nil {
		return err
	}

	agp := provider.NewClusterProvider(cms.RankingTypeArenaGirlWeekly)
	gClusterProviders[cms.RankingTypeArenaGirlWeekly] = agp

	agwm := &FClusterManager[*wdb.FClusterRank]{}
	gClusterManagers[cms.RankingTypeArenaGirlWeekly] = agwm

	if err := agwm.init(&fInitClusterManParam[*wdb.FClusterRank]{
		name:           wredis.MakeClusterRankingName(cms.RankingTypeArenaGirlWeekly),
		conf:           &gconf.ClusterRanking,
		rankingType:    cms.RankingTypeArenaGirlWeekly,
		resetContent:   cms.ResetContentArenaWeekly,
		keyScorePolicy: eKeyScorePolicyBreakTieResetRank,
		playerFields:   wredis.GArenaGirlPlayerFields,
		child:          agdm,
		provider:       agp,
		newPlayerFn:    provider.NewClusterRank,
		cmpPlayerFn:    provider.CmpClusterRank,
	}); err != nil {
		return err
	}

	aldm := &FClusterManager[*wdb.FClusterRank]{}
	gClusterManagers[cms.RankingTypeArenaLordDaily] = aldm

	if err := aldm.init(&fInitClusterManParam[*wdb.FClusterRank]{
		name:           wredis.MakeClusterRankingName(cms.RankingTypeArenaLordDaily),
		conf:           &gconf.ClusterRanking,
		rankingType:    cms.RankingTypeArenaLordDaily,
		resetContent:   cms.ResetContentArenaDaily,
		keyScorePolicy: eKeyScorePolicyBreakTieResetRank,
		playerFields:   wredis.GArenaLordPlayerFields,
		newPlayerFn:    provider.NewClusterRank,
		cmpPlayerFn:    provider.CmpClusterRank,
	}); err != nil {
		return err
	}

	alp := provider.NewClusterProvider(cms.RankingTypeArenaLordWeekly)
	gClusterProviders[cms.RankingTypeArenaLordWeekly] = alp

	alwm := &FClusterManager[*wdb.FClusterRank]{}
	gClusterManagers[cms.RankingTypeArenaLordWeekly] = alwm

	if err := alwm.init(&fInitClusterManParam[*wdb.FClusterRank]{
		name:           wredis.MakeClusterRankingName(cms.RankingTypeArenaLordWeekly),
		conf:           &gconf.ClusterRanking,
		rankingType:    cms.RankingTypeArenaLordWeekly,
		resetContent:   cms.ResetContentArenaWeekly,
		keyScorePolicy: eKeyScorePolicyBreakTieResetRank,
		playerFields:   wredis.GArenaLordPlayerFields,
		child:          aldm,
		provider:       alp,
		newPlayerFn:    provider.NewClusterRank,
		cmpPlayerFn:    provider.CmpClusterRank,
	}); err != nil {
		return err
	}

	return nil
}

func reloadRedisAdvWithType(advType cms.EAdvType) error {
	if gconf.AdvRanking.ReloadWredisMode == gconf.ReloadRankingDisabled {
		return nil
	}

	if advType == cms.AdvTypeMate && gconf.GameRule.MateAdvRankingInCluster {
		zapper.Debug("Reloading redis mateAdv_ranking from MySQL is not supported in cluster ranking")
		return nil
	}

	var rankingKey string
	if advType == cms.AdvTypeHero {
		rankingKey = wredis.MakeAdvRankingKey(1)
	} else {
		rankingKey = wredis.MakeMateAdvRankingKey(1)
	}

	if gconf.AdvRanking.ReloadWredisMode == gconf.ReloadRankingOnCondition {
		// checking first server is enough
		count, err := wredis.ZCard(rankingKey)
		if err != nil {
			return err
		}
		if count > 0 {
			zapper.Info("Skip reloading redis from MySQL",
				"Count", count, "AdvType", advType, "Key", rankingKey)
			return nil
		}
	}

	start := time.Now()
	zapper.Debug("Reloading redis from MySQL", "AdvType", advType, "Key", rankingKey)

	const queryFmt = `
	SELECT
		h.user_id,
		n.nickname,
		u.server_id,
		u.server_flag,
		h.lv,
		a.highest_score,
		a.highest_stage_dt
	FROM
		%s a
	JOIN heroes h ON a.user_id = h.user_id
	JOIN nicknames n ON a.user_id = n.user_id
	JOIN users u ON a.user_id = u.user_id
	WHERE
		u.server_flag & 1 = 1 AND u.server_id > 0
	`

	var query string
	if advType == cms.AdvTypeHero {
		query = fmt.Sprintf(queryFmt, "adventures")
	} else {
		query = fmt.Sprintf(queryFmt, "mate_adventures")
	}

	rows, err := wdb.GetDbe().Query(query)
	if err != nil {
		return err
	}
	defer rows.Close()

	count := 0
	servers := map[cms.FServerId]bool{}

	parallel := runtime.NumCPU()
	jobCh := make(chan *fReloadAdvJob, parallel)
	wg := sync.WaitGroup{}
	var pJobErr atomic.Pointer[error]

	for i := 0; i < parallel; i++ {
		wg.Add(1)
		go func() {
			defer wg.Done()
			for job := range jobCh {
				err := saveReloadAdv(job)
				if err != nil {
					pJobErr.Store(&err)
				}
			}
		}()
	}

	for rows.Next() {
		var uid, sid, lv int
		var nickname string
		var sflag int8
		var score uint64
		var dt sql.NullTime
		err = rows.Scan(&uid, &nickname, &sid, &sflag, &lv, &score, &dt)
		if err != nil {
			return err
		}
		if score == 0 {
			continue
		}
		if !dt.Valid {
			continue
		}

		serverId := cms.FServerId(sid)
		if !servers[serverId] {
			// ignore error
			if advType == cms.AdvTypeHero {
				wredis.Del(wredis.MakeAdvRankingKey(serverId))
			} else {
				wredis.Del(wredis.MakeMateAdvRankingKey(serverId))
			}
			servers[serverId] = true
		}

		jobCh <- &fReloadAdvJob{
			advType:    advType,
			userId:     cms.FUserId(uid),
			nickname:   nickname,
			serverId:   serverId,
			serverFlag: sflag,
			lv:         lv,
			score:      score,
			winTime:    dt.Time,
		}

		count++

		if pJobErr.Load() != nil {
			break
		}
	}

	close(jobCh)
	wg.Wait()

	if err := pJobErr.Load(); err != nil {
		return *err
	}

	if rows.Err() != nil {
		return err
	}

	zapper.Info("Reloaded redis from MySQL", "Count", count,
		"AdvType", advType, "Key", rankingKey,
		"Duration", time.Since(start), "ServerCount", len(servers))

	return nil
}

func saveReloadAdv(job *fReloadAdvJob) error {
	var rankingKey string
	var umField string

	if job.advType == cms.AdvTypeHero {
		rankingKey = wredis.MakeAdvRankingKey(job.serverId)
		umField = wredis.GHighestStageUmField
	} else {
		rankingKey = wredis.MakeMateAdvRankingKey(job.serverId)
		umField = wredis.GMateHighestStageUmField
	}

	if err := wredis.ZAdd(rankingKey, job.userId, job.score); err != nil {
		return err
	}

	zapper.Debug("Reloaded adv ranker", "UserId", job.userId, "Score", job.score, "Key", rankingKey)

	heroKey := wredis.MakeHeroKey(job.userId)
	umVal := job.winTime.UnixMilli()
	if err := wredis.HSet(heroKey,
		wredis.GNicknameField, job.nickname,
		wredis.GServerIdField, int(job.serverId),
		wredis.GServerFlagField, job.serverFlag,
		wredis.GLvField, job.lv,
		umField, umVal); err != nil {

		return err
	}

	return nil
}

// player is in/out parameter
func breakTie(key, umField string, player *wdb.FPlayerStageRank) error {
	userId := player.UserId
	rankerIds, err := wredis.ZRangeBySameScore(key, player.Uint64Score)
	if err != nil {
		return err
	}
	if len(rankerIds) == 0 {
		return fmt.Errorf("no ranker found for breaking tie")
	}
	if len(rankerIds) == 1 {
		// no tie
		return nil
	}

	myId := userId.String()
	myOrgIndex := -1
	heroKey := wredis.MakeHeroKey(userId)
	rankers := make([]*fTieRanker, 0, len(rankerIds))

	for i, id := range rankerIds {
		ranker := &fTieRanker{id: id}
		if ranker.id == myId {
			myOrgIndex = i
			ranker.mine = true
			ranker.breaker = player.WinTime.UnixMilli()
		} else {
			if umVal, err := wredis.HGetInt(heroKey, umField); err != nil {
				return fmt.Errorf("get um field: %w", err)
			} else {
				ranker.breaker = int64(umVal)
			}
		}
		rankers = append(rankers, ranker)
	}

	if myOrgIndex == -1 {
		return fmt.Errorf("my ranker not found")
	}

	// sort rankers by breaker score in ascending order
	sort.Slice(rankers, func(i, j int) bool {
		return rankers[i].breaker < rankers[j].breaker
	})

	// find my new index
	myNewIndex := slices.IndexFunc(rankers, func(elem *fTieRanker) bool {
		return elem.mine
	})

	player.Rank = player.Rank + myNewIndex - myOrgIndex
	return nil
}

func cmpPlayerStageRank(a, b *wdb.FPlayerStageRank) int {
	if a.Uint64Score > b.Uint64Score {
		return -1
	}
	if a.Uint64Score < b.Uint64Score {
		return 1
	}
	if a.WinTime.Before(b.WinTime) {
		return -1
	}
	return 1
}

func cmpPlayerRank(a, b *wdb.FPlayerRank) int {
	if a.Score > b.Score {
		return -1
	}
	if a.Score < b.Score {
		return 1
	}
	if a.WinTime.Before(b.WinTime) {
		return -1
	}
	return 1
}

func cmpGuildRank(a, b *wdb.FGuildRank) int {
	if a.Score > b.Score {
		return -1
	}
	if a.Score < b.Score {
		return 1
	}
	if a.WinTime.Before(b.WinTime) {
		return -1
	}
	return 1
}

func getRankingRewardRow(rtype cms.ERankingType, rank int) *cms.FRankingRewardRow {
	packRow := cms.RankingPackRowsByType[rtype]
	if rank > len(packRow.RankToRewardNoRows) {
		// last row of ranking reward
		return packRow.RankingRewardNoRows[len(packRow.RankingRewardNoRows)-1]
	}

	return packRow.RankToRewardNoRows[rank-1]
}

func removeOldClusterRedisWithCounter(rtype cms.ERankingType, threshold int,
	resetContent cms.EResetContent) error {

	pattern := fmt.Sprintf(wredis.GClusterRankingKeyPattern, rtype.String())
	return removeOldRedisWithCounter(threshold, resetContent, pattern)
}

func removeOldArenaRecordsWithCounter(rtype cms.ERankingType, threshold int,
	resetContent cms.EResetContent) error {

	pattern := fmt.Sprintf(wredis.GArenaRecordsKeyPattern, rtype.String())
	return removeOldRedisWithCounter(threshold, resetContent, pattern)
}

func removeOldRedisWithCounter(
	threshold int, resetContent cms.EResetContent, rankingKeyPattern string) error {
	if threshold == 0 {
		return nil
	}

	resetCounter := genv.GResetCounter(resetContent)

	keys, err := wredis.Keys(rankingKeyPattern)
	if err != nil {
		return err
	}

	for _, key := range keys {
		parts := strings.Split(key, ":")
		counterStr := parts[len(parts)-1]
		counter, err := strconv.Atoi(counterStr)
		if err != nil {
			zapper.Warn("Failed to parse reset counter", "Key", key, "Error", err)
			continue
		}
		if counter < resetCounter-threshold {
			if err := wredis.Del(key); err != nil {
				zapper.Warn("Failed to remove old with counter ranking", "Key", key, "Error", err)
			}
			zapper.Info("Removed old with counter ranking", "Key", key)
		}
	}
	return nil
}

// returns next time to refresh ranking
func calcTruncatedRefreshTime(now time.Time, interval time.Duration) time.Time {
	// this causes settlement begins at --:--:--.100
	const marginToWaitForNewResetCounter = 100 * time.Millisecond

	// Assuming the interval is a divisor of 60 seconds,
	// align so that the next refresh time is a multiple of the interval
	// e.g. if interval is 10 seconds, the next refresh time will be 00:00:00, 00:00:10, 00:00:20, ...
	nextRefresh := now.Truncate(interval).Add(interval)
	if nextRefresh.Before(now) {
		nextRefresh = nextRefresh.Add(interval)
	}
	return nextRefresh.Add(marginToWaitForNewResetCounter)
}
*/
