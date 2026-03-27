package ranking

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fmt"
	"fs1/cms"
	"fs1/common/num"
	"fs1/common/zapper"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/plog"
	"fs1/lobbyd/social/ranking/provider"
	"fs1/lobbyd/social/server"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/wredis"
	"runtime"
	"slices"
	"strconv"
	"sync"
	"sync/atomic"
	"time"

	"github.com/redis/go-redis/v9"
)

type FClusterRanking[T wdb.IClusterRank] struct {
	RefreshTime time.Time
	Top         []T
}

type FAllClustersRanking[T wdb.IClusterRank] struct {
	Clusters map[cms.FClusterId]*FClusterRanking[T]
}

type FClusterManager[T wdb.IClusterRank] struct {
	name              string
	conf              *gconf.FRanking
	ranking           atomic.Pointer[FAllClustersRanking[T]]
	rankingType       cms.ERankingType
	resetContent      cms.EResetContent
	playerFields      []string
	child             *FClusterManager[T]
	provider          provider.IClusterProvider[T]
	isSettling        sync.Map // key: clusterId, value: bool
	newPlayerFn       func(*wdb.FBaseClusterRank) T
	cmpPlayerFn       func(T, T) int
	settleFn          func(*fSettleClusterYard[T])
	refreshByPolicyFn func(clusterId cms.FClusterId) (*FClusterRanking[T], error)
}

type fInitClusterManParam[T wdb.IClusterRank] struct {
	name           string
	conf           *gconf.FRanking
	rankingType    cms.ERankingType
	resetContent   cms.EResetContent
	keyScorePolicy eKeyScorePolicy
	playerFields   []string
	child          *FClusterManager[T]
	provider       provider.IClusterProvider[T]
	newPlayerFn    func(*wdb.FBaseClusterRank) T
	cmpPlayerFn    func(T, T) int
}

type fSettleClusterYard[T wdb.IClusterRank] struct {
	man             *FClusterManager[T]
	clusterId       cms.FClusterId
	settleKey       string
	shouldSettle    bool
	oldResetCounter int
	curResetCounter int
	cfgTopCount     int
	top             []T
	isSettling      *sync.Map
}

type fRefreshClusterRankingRes[T wdb.IClusterRank] struct {
	clusterId      cms.FClusterId
	clusterRanking *FClusterRanking[T]
	err            error
}

func (this *FClusterManager[T]) init(param *fInitClusterManParam[T]) error {
	this.conf = param.conf

	if len(param.name) == 0 {
		this.name = this.conf.Name
	} else {
		this.name = param.name
	}

	this.rankingType = param.rankingType
	this.resetContent = param.resetContent
	this.playerFields = param.playerFields
	this.child = param.child
	this.provider = param.provider
	this.newPlayerFn = param.newPlayerFn
	this.cmpPlayerFn = param.cmpPlayerFn

	switch param.keyScorePolicy {
	// TODO: case eKeyScorePolicyIgnoreTieResetRank:
	case eKeyScorePolicyBreakTieKeepRank:
		if this.child != nil || this.provider != nil {
			return fmt.Errorf("child or provider should not be set for %v", this.resetContent)
		}
		this.refreshByPolicyFn = this.refreshClusterBreakTieKeepRank
		this.settleFn = settleClusterToKeepRank
	case eKeyScorePolicyIgnoreTieResetRank:
		if this.child != nil || this.provider != nil {
			return fmt.Errorf("child or provider should not be set for %v", this.resetContent)
		}

		this.refreshByPolicyFn = this.refreshClusterIgnoreTieResetRank
		this.settleFn = settleClusterToResetRank

	// TODO: case eKeyScorePolicyBreakTieKeepRank:
	case eKeyScorePolicyBreakTieResetRank:
		if this.resetContent == cms.ResetContentArenaWeekly {
			this.refreshByPolicyFn = this.refreshClusterBreakTieResetRankForParent
			if this.child == nil {
				return fmt.Errorf("child manager is required for %v", this.resetContent)
			}
			if this.provider == nil {
				return fmt.Errorf("provider is required for %v", this.resetContent)
			}
		} else {
			if this.child != nil || this.provider != nil {
				return fmt.Errorf("child or provider should not be set for %v", this.resetContent)
			}
			this.refreshByPolicyFn = this.refreshClusterBreakTieResetRank
		}
		this.settleFn = settleClusterToResetRank
	default:
		return fmt.Errorf("invalid key score policy: %s", param.keyScorePolicy)
	}

	if this.resetContent == cms.ResetContentArenaDaily {
		// only settlement is needed for daily arena ranking
		// the settlement is called by weekly manager
		return nil
	}

	if err := this.refresh(); err != nil {
		return fmt.Errorf("ranking %s: %w", this.name, err)
	}

	if this.provider != nil {
		// first refresh would initialize all clusters of provider
		this.provider.SetInitialized()
	}

	scheduleRefresh(this)

	return nil
}

func (this *FClusterManager[T]) getName() string {
	return this.name
}

func (this *FClusterManager[T]) getRefreshInterval() time.Duration {
	return this.conf.RefreshInterval
}

func (this *FClusterManager[T]) refresh() error {
	regClusters := server.GetAllClusters()
	oldRanking := this.ranking.Load()
	newRanking := &FAllClustersRanking[T]{
		Clusters: make(map[cms.FClusterId]*FClusterRanking[T], len(regClusters)),
	}

	jobCh := make(chan cms.FClusterId)
	resCh := make(chan *fRefreshClusterRankingRes[T])

	for i := 0; i < len(regClusters); i++ {
		go func() {
			clusterId := <-jobCh
			var old *FClusterRanking[T]
			if oldRanking == nil {
				old = nil
			} else {
				old = oldRanking.Clusters[clusterId]
			}
			new, err := this.refreshCluster(clusterId, old)
			resCh <- &fRefreshClusterRankingRes[T]{clusterId, new, err}
		}()
	}

	for clusterId := range regClusters {
		jobCh <- clusterId
	}

	var err error
	for i := 0; i < len(regClusters); i++ {
		res := <-resCh
		if res.err != nil {
			err = fmt.Errorf("cluster id %d: %w", res.clusterId, res.err)
			continue
		}
		newRanking.Clusters[res.clusterId] = res.clusterRanking
	}

	if err != nil {
		return err
	}

	this.ranking.Swap(newRanking)

	return nil
}

func (this *FClusterManager[T]) refreshCluster(clusterId cms.FClusterId,
	old *FClusterRanking[T]) (*FClusterRanking[T], error) {

	var new *FClusterRanking[T]
	var err error

	new, err = this.refreshByPolicyFn(clusterId)

	if err != nil {
		return nil, err
	}

	packRow := cms.RankingPackRowsByType[this.rankingType]
	if this.conf.DebugLogEnabled {
		zapper.Debug("Loaded cluster ranking", "ClusterId", clusterId, "Name", this.name,
			"Top", packRow.MaxTopRankersCount, "LoadedPlayers", len(new.Top))
	}

	if this.isTopChanged(old, new) {
		ranker := new.Top[0]
		base := ranker.ClusterRank()
		keysAndValues := []any{
			"Name", this.name,
			"ClusterId", int(clusterId),
			"PlayerId", int(base.Uint32Id),
		}
		keysAndValues = append(keysAndValues, ranker.LogKeysAndValues()...)
		zapper.Info("1st Player", keysAndValues...)
	}

	return new, nil
}

func (this *FClusterManager[T]) refreshClusterBreakTieKeepRank(
	clusterId cms.FClusterId) (*FClusterRanking[T], error) {

	sYard, err := this.prepareSettle(clusterId)
	if err != nil {
		return nil, fmt.Errorf("prepare settlement: %w", err)
	}

	ranking, err := this.loadTopRankingBreakTie(sYard)
	if err != nil {
		return nil, err
	}

	if len(ranking) == 0 {
		_ = this.finishSettle(sYard)
		return &FClusterRanking[T]{time.Now(), []T{}}, nil
	}

	if sYard.shouldSettle {
		topSettleCount := num.Min(len(ranking), sYard.cfgTopCount)
		this.goSettle(ranking[:topSettleCount], sYard)
	}

	return this.makeClusterRankingWith(ranking), nil
}

func (this *FClusterManager[T]) refreshClusterIgnoreTieResetRank(
	clusterId cms.FClusterId) (*FClusterRanking[T], error) {

	sYard, err := this.prepareSettle(clusterId)
	if err != nil {
		return nil, fmt.Errorf("prepare settlement: %w", err)
	}

	ranking, err := this.loadTopOrAllRanking(sYard, false)
	if err != nil {
		return nil, err
	}

	if len(ranking) == 0 {
		_ = this.finishSettle(sYard)
		return &FClusterRanking[T]{time.Now(), []T{}}, nil
	}

	if sYard.shouldSettle {
		this.goSettle(ranking, sYard)
	}

	return this.makeClusterRankingWith(ranking), nil
}

func (this *FClusterManager[T]) refreshClusterBreakTieResetRank(
	clusterId cms.FClusterId) (*FClusterRanking[T], error) {

	sYard, err := this.prepareSettle(clusterId)
	if err != nil {
		return nil, fmt.Errorf("prepare settlement: %w", err)
	}

	if !sYard.shouldSettle {
		ranking, err := this.loadTopRankingBreakTie(sYard)
		if err != nil {
			return nil, err
		}
		return this.makeClusterRankingWith(ranking), nil
	}

	ranking, err := this.loadTopOrAllRanking(sYard, false)
	if err != nil {
		return nil, err
	}

	if len(ranking) == 0 {
		_ = this.finishSettle(sYard)
		return &FClusterRanking[T]{time.Now(), []T{}}, nil
	}

	packRow := cms.RankingPackRowsByType[this.rankingType]
	cfgTopCount := num.Max(sYard.cfgTopCount, int(packRow.MaxTopRankersCount))

	if len(ranking) <= cfgTopCount {
		slices.SortFunc(ranking, this.cmpPlayerFn)
	} else {
		lastScore := ranking[cfgTopCount-1].ClusterRank().Score
		lastIndex := cfgTopCount
		for ; lastIndex < len(ranking); lastIndex++ {
			if ranking[lastIndex].ClusterRank().Score != lastScore {
				break
			}
		}
		slices.SortFunc(ranking[:lastIndex], this.cmpPlayerFn)
	}

	setCount := num.Min(len(ranking), cfgTopCount)
	for i := range setCount {
		ranking[i].ClusterRank().Rank = i + 1
	}

	this.goSettle(ranking, sYard)

	return this.makeClusterRankingWith(ranking), nil
}

func (this *FClusterManager[T]) refreshClusterBreakTieResetRankForParent(
	clusterId cms.FClusterId) (*FClusterRanking[T], error) {

	sYard, err := this.prepareSettle(clusterId)
	if err != nil {
		return nil, fmt.Errorf("prepare settlement: %w", err)
	}

	var ranking []T

	if this.provider.IsInitialized() {
		if sYard.shouldSettle {
			ranking = this.provider.RefreshCluster(clusterId, sYard.oldResetCounter)
		} else {
			ranking = this.provider.RefreshCluster(clusterId, sYard.curResetCounter)
		}
	} else {
		redisRanking, err := this.loadTopOrAllRanking(sYard, true)
		if err != nil {
			return nil, err
		}
		ranking = this.provider.InitCluster(clusterId, sYard.curResetCounter, redisRanking)
	}

	this.child.trySettleByParent(clusterId, ranking)

	if !sYard.shouldSettle {
		return &FClusterRanking[T]{time.Now(), ranking}, nil
	}

	this.provider.RefreshCluster(clusterId, sYard.curResetCounter)

	if len(ranking) == 0 {
		_ = this.finishSettle(sYard)
		return &FClusterRanking[T]{time.Now(), []T{}}, nil
	}

	this.goSettle(ranking, sYard)

	return &FClusterRanking[T]{time.Now(), ranking}, nil
}

func (this *FClusterManager[T]) trySettleByParent(
	clusterId cms.FClusterId, ranking []T) error {

	sYard, err := this.prepareSettle(clusterId)
	if err != nil {
		return fmt.Errorf("prepare settlement: %w", err)
	}

	if !sYard.shouldSettle {
		return nil
	}

	if len(ranking) == 0 {
		_ = this.finishSettle(sYard)
		return nil
	}

	this.goSettle(ranking, sYard)

	return nil
}

func (this *FClusterManager[T]) loadTopOrAllRanking(yard *fSettleClusterYard[T],
	forceAll bool) ([]T, error) {

	packRow := cms.RankingPackRowsByType[this.rankingType]
	cfgTopCount := num.Max(yard.cfgTopCount, int(packRow.MaxTopRankersCount))
	rankingKey := this.getRedisKey(yard)

	var top []redis.Z
	var err error

	if yard.shouldSettle || forceAll {
		top, err = wredis.ZRevRangeWithScoresAll(rankingKey)
	} else {
		top, err = wredis.ZRevRangeWithScores(rankingKey, int64(cfgTopCount))
	}

	if err != nil {
		return nil, fmt.Errorf("zrevrange: %w", err)
	}

	if len(top) == 0 {
		return []T{}, nil
	}

	ranking := make([]T, 0, len(top))
	for i := 0; i < len(top); i++ {
		strMember, ok := top[i].Member.(string)
		if !ok {
			return nil, fmt.Errorf("top member is not string")
		}

		ranker, err := this.newPlayer(strMember, top[i].Score)
		if err != nil {
			return nil, fmt.Errorf("new player: %w", err)
		}

		ranker.ClusterRank().Rank = i + 1
		ranking = append(ranking, ranker)
	}

	if err := wredis.GetClusterPlayerFields(this.playerFields, ranking); err != nil {
		return nil, fmt.Errorf("player fields: %w", err)
	}

	return ranking, nil
}

func (this *FClusterManager[T]) makeClusterRankingWith(ranking []T) *FClusterRanking[T] {
	packRow := cms.RankingPackRowsByType[this.rankingType]
	resCount := num.Min(len(ranking), int(packRow.MaxTopRankersCount))
	resRanking := ranking[:resCount]
	return &FClusterRanking[T]{time.Now(), resRanking}
}

func (this *FClusterManager[T]) isSettlingCluster(clusterId cms.FClusterId) bool {
	if isSettling, ok := this.isSettling.Load(clusterId); ok {
		return isSettling.(bool)
	}
	return false
}

func (this *FClusterManager[T]) goSettle(top []T, yard *fSettleClusterYard[T]) {
	if this.isSettlingCluster(yard.clusterId) {
		return
	}

	this.isSettling.Store(yard.clusterId, true)
	yard.top = top
	yard.isSettling = &this.isSettling

	zapper.Info("Ranking(Cluster) settlement starts", "Name", this.name, "ClusterId", yard.clusterId,
		"Top", len(yard.top))

	go this.settleFn(yard)
}

func (this *FClusterManager[T]) prepareSettle(clusterId cms.FClusterId) (*fSettleClusterYard[T], error) {
	settleKey := wredis.MakeRankingSettleClusterKey(this.name, clusterId)
	curResetCounter := genv.GResetCounter(this.resetContent)

	yard := &fSettleClusterYard[T]{
		man:             this,
		clusterId:       clusterId,
		settleKey:       settleKey,
		shouldSettle:    false,
		oldResetCounter: curResetCounter,
		curResetCounter: curResetCounter,
		cfgTopCount:     0,
	}

	if this.isSettlingCluster(clusterId) {
		return yard, nil
	}

	oldResetCounter, err := wredis.HGetInt(settleKey, wredis.GResetCounterField)
	if err != nil {
		if err != wredis.GErrNil {
			return nil, fmt.Errorf("cannot get %s: %w", settleKey, err)
		}

		err := wredis.HSet(settleKey, wredis.GResetCounterField, curResetCounter)
		if err != nil {
			return nil, fmt.Errorf("cannot set %s: %w", settleKey, err)
		}

		return yard, nil
	}

	if oldResetCounter == curResetCounter {
		return yard, nil
	}

	yard.shouldSettle = true
	yard.oldResetCounter = oldResetCounter
	yard.cfgTopCount = cms.RankerCountToSettle[this.rankingType]

	return yard, nil
}

func (this *FClusterManager[T]) loadTopRankingBreakTie(
	yard *fSettleClusterYard[T],
) ([]T, error) {
	packRow := cms.RankingPackRowsByType[this.rankingType]
	cfgTopCount := num.Max(yard.cfgTopCount, int(packRow.MaxTopRankersCount))
	rankingKey := this.getRedisKey(yard)
	top, err := wredis.ZRevRangeWithScores(rankingKey, int64(cfgTopCount))
	if err != nil {
		return nil, fmt.Errorf("zrevrange: %w", err)
	}

	if len(top) == 0 {
		return []T{}, nil
	}

	var bottom []string
	orgBottomScore := top[len(top)-1].Score
	bottomScore := uint64(orgBottomScore)
	bottomCount := 0
	topCount := len(top)
	if len(top) == cfgTopCount {
		bottom, err = wredis.ZRangeBySameScore(rankingKey, bottomScore)
		if err != nil {
			return nil, err
		}
		if len(bottom) != 0 {
			for i := len(top) - 1; i >= 0; i-- {
				if top[i].Score != orgBottomScore {
					break
				}
				topCount--
			}
		}
		bottomCount = len(bottom)
	}

	ranking := make([]T, 0, topCount+bottomCount)
	for i := 0; i < topCount; i++ {
		strMember, ok := top[i].Member.(string)
		if !ok {
			return nil, fmt.Errorf("top member is not string")
		}

		ranker, err := this.newPlayer(strMember, top[i].Score)
		if err != nil {
			return nil, fmt.Errorf("new player: %w", err)
		}
		ranking = append(ranking, ranker)
	}
	for i := 0; i < bottomCount; i++ {
		ranker, err := this.newPlayer(bottom[i], orgBottomScore)
		if err != nil {
			return nil, err
		}
		ranking = append(ranking, ranker)
	}

	if err := wredis.GetClusterPlayerFields(this.playerFields, ranking); err != nil {
		if err == redis.Nil {
			// 레디스에 값이 없을 때는 에러처리가 아닌 빈 값을 반환
			return []T{}, nil
		} else {
			return nil, fmt.Errorf("player fields: %w", err)
		}
	}

	// optimization opportunity: sort only the same score rankers
	slices.SortFunc(ranking, this.cmpPlayerFn)

	setCount := num.Min(len(ranking), cfgTopCount)
	for i := range setCount {
		ranking[i].ClusterRank().Rank = i + 1
	}

	return ranking, nil
}

func (this *FClusterManager[T]) getRedisKey(yard *fSettleClusterYard[T]) string {
	// 스테이지 랭킹은 카운터가 없다
	if this.rankingType == cms.RankingTypeStage || this.rankingType == cms.RankingTypeMateStage {
		return wredis.MakeClusterRankingKeyWithoutCounter(yard.clusterId, this.name)
	}

	if yard.shouldSettle {
		return wredis.MakeClusterRankingKeyWithCounter(yard.clusterId, this.name, yard.oldResetCounter)
	} else {
		return wredis.MakeClusterRankingKeyWithCounter(yard.clusterId, this.name, yard.curResetCounter)
	}
}

func (this *FClusterManager[T]) rewardTopSettle(yard *fSettleClusterYard[T]) error {
	rankingType := this.rankingType
	packRow := cms.RankingPackRowsByType[rankingType]

	for _, ranker := range yard.top {
		rank := ranker.ClusterRank().Rank
		rewardRow := getRankingRewardRow(rankingType, rank)

		if len(ranker.GetUserIdsToReward()) == 0 {
			zapper.Warn("No user to reward in cluster ranker", "ClusterId", yard.clusterId,
				"Name", this.name, "PlayerId", ranker.ClusterRank().Uint32Id)
			continue
		}

		for _, userId := range ranker.GetUserIdsToReward() {
			if err := wdb.RewardTopRanker(&wdb.FRewardTopRanker{
				UserId:       userId,
				PackNo:       packRow.No,
				ResetCounter: yard.oldResetCounter,
				RewardNo:     rewardRow.No,
			}); err != nil {
				zapper.Error("Failed to reward top ranker", "ClusterId", yard.clusterId,
					"Name", this.name, "PlayerId", ranker.ClusterRank().Uint32Id,
					"UserId", int(userId), "Rank", rank, "Error", err)
				return err
			}
		}
	}

	return nil
}

func (this *FClusterManager[T]) finishSettle(yard *fSettleClusterYard[T]) error {
	if !yard.shouldSettle {
		return nil
	}

	err := wredis.HSet(yard.settleKey, wredis.GResetCounterField, yard.curResetCounter)
	if err != nil {
		zapper.Error("Failed to update ranking settle key", "ClusterId", yard.clusterId,
			"Name", this.name, "Error", err)
	}

	return err
}

func (this *FClusterManager[T]) newPlayer(playerIdStr string, score float64) (T, error) {
	playerId, err := strconv.Atoi(playerIdStr)
	if err != nil {
		var zero T
		return zero, err
	}

	base := &wdb.FBaseClusterRank{
		Uint32Id: uint32(playerId),
		Score:    score,
	}

	return this.newPlayerFn(base), nil
}

func (this *FClusterManager[T]) isTopChanged(old, new *FClusterRanking[T]) bool {
	if len(new.Top) == 0 {
		return false
	}
	if old == nil {
		return true
	}
	if len(old.Top) == 0 {
		return true
	}
	if old.Top[0].ClusterRank().Uint32Id != new.Top[0].ClusterRank().Uint32Id {
		return true
	}
	return false
}

func settleClusterToKeepRank[T wdb.IClusterRank](yard *fSettleClusterYard[T]) {
	defer yard.isSettling.Store(yard.clusterId, false)

	defer func() {
		if p := recover(); p != nil {
			var buf [4096]byte
			n := runtime.Stack(buf[:], false)
			origin := fmt.Sprintf("%s settlement cluster %d", yard.man.name, yard.clusterId)
			plog.Dump(p, origin, buf[:n])
		}
	}()

	rankingType := yard.man.rankingType
	rankingName := yard.man.name
	packRow := cms.RankingPackRowsByType[rankingType]

	if err := yard.man.rewardTopSettle(yard); err != nil {
		return
	}

	n, err := wdb.RewardBottomRankers(&wdb.FRewardBottomRankers{
		ServerId:     cms.FServerId(yard.clusterId),
		PackNo:       packRow.No,
		ResetCounter: yard.oldResetCounter,
		RewardNo:     packRow.RankingRewardNo[len(packRow.RankingRewardNo)-1],
	})
	if err != nil {
		zapper.Error("Failed to reward bottom rankers", "ClusterId", yard.clusterId,
			"Name", rankingName, "Error", err)
		return
	}

	if err := wdb.RemoveRankCandidates(cms.FServerId(yard.clusterId),
		packRow.No, yard.oldResetCounter); err != nil {

		zapper.Error("Failed to remove rank candidates", "ClusterId",
			yard.clusterId, "Name", rankingName, "Error", err)
		return
	}

	if err := yard.man.finishSettle(yard); err != nil {
		return
	}

	zapper.Info("Ranking settlement ends", "Name", rankingName, "ClusterId", int(yard.clusterId),
		"Top", len(yard.top), "Bottom", int(n))
}

func settleClusterToResetRank[T wdb.IClusterRank](yard *fSettleClusterYard[T]) {
	defer yard.isSettling.Store(yard.clusterId, false)

	defer func() {
		if p := recover(); p != nil {
			var buf [4096]byte
			n := runtime.Stack(buf[:], false)
			origin := fmt.Sprintf("%s settlement cluster %d", yard.man.name, yard.clusterId)
			plog.Dump(p, origin, buf[:n])
		}
	}()

	rankingName := yard.man.name

	// top has all the rankers in this case
	if err := yard.man.rewardTopSettle(yard); err != nil {
		return
	}

	if err := yard.man.finishSettle(yard); err != nil {
		return
	}

	zapper.Info("Ranking(Cluster) settlement ends", "Name", rankingName, "ClusterId", int(yard.clusterId),
		"Count", len(yard.top))
}
*/
