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

type iManager interface {
	refresh() error
	getName() string
	getRefreshInterval() time.Duration
}

type FServerRanking[T wdb.IPlayerRank] struct {
	RefreshTime time.Time
	Top         []T
}

type FRanking[T wdb.IPlayerRank] struct {
	Servers map[cms.FServerId]*FServerRanking[T]
}

type FManager[T wdb.IPlayerRank] struct {
	name              string
	conf              *gconf.FRanking
	ranking           atomic.Pointer[FRanking[T]]
	rankingType       cms.ERankingType
	resetContent      cms.EResetContent
	heroFields        []string
	isSettling        sync.Map // key: serverId, value: bool
	newPlayerFn       func(*wdb.FBasePlayerRank) T
	cmpPlayerFn       func(T, T) int
	settleFn          func(*fSettleYard[T])
	refreshByPolicyFn func(serverId cms.FServerId) (*FServerRanking[T], error)
}

type fInitManParam[T wdb.IPlayerRank] struct {
	name           string
	conf           *gconf.FRanking
	rankingType    cms.ERankingType
	resetContent   cms.EResetContent
	keyScorePolicy eKeyScorePolicy
	heroFields     []string
	newPlayerFn    func(*wdb.FBasePlayerRank) T
	cmpPlayerFn    func(T, T) int
}

type fSettleYard[T wdb.IPlayerRank] struct {
	man             *FManager[T]
	serverId        cms.FServerId
	settleKey       string
	shouldSettle    bool
	oldResetCounter int
	curResetCounter int
	cfgTopCount     int
	top             []T
	isSettling      *sync.Map
}

type eKeyScorePolicy uint8

const (
	eKeyScorePolicyIgnoreTieResetRank eKeyScorePolicy = iota
	eKeyScorePolicyBreakTieKeepRank
	eKeyScorePolicyBreakTieResetRank
	eKeyScorePolicyMax
)

var gKeyScorePolicyValues = [...]string{
	"IgnoreTieResetRank",
	"BreakTieKeepRank",
	"BreakTieResetRank",
}

func (this eKeyScorePolicy) String() string {
	if this >= eKeyScorePolicyMax {
		return "eKeyScorePolicy(" + strconv.Itoa(int(this)) + ")"
	}
	return gKeyScorePolicyValues[this]
}

func (this *FManager[T]) init(param *fInitManParam[T]) error {
	this.conf = param.conf

	if len(param.name) == 0 {
		this.name = this.conf.Name
	} else {
		this.name = param.name
	}

	this.rankingType = param.rankingType
	this.resetContent = param.resetContent
	this.heroFields = param.heroFields
	this.newPlayerFn = param.newPlayerFn
	this.cmpPlayerFn = param.cmpPlayerFn

	switch param.keyScorePolicy {
	case eKeyScorePolicyIgnoreTieResetRank:
		this.refreshByPolicyFn = this.refreshServerIgnoreTieResetRank
		this.settleFn = settleToResetRank
	case eKeyScorePolicyBreakTieKeepRank:
		this.refreshByPolicyFn = this.refreshServerBreakTieKeepRank
		this.settleFn = settleToKeepRank
	case eKeyScorePolicyBreakTieResetRank:
		this.refreshByPolicyFn = this.refreshServerBreakTieResetRank
		this.settleFn = settleToResetRank
	default:
		return fmt.Errorf("invalid key score policy: %s", param.keyScorePolicy)
	}

	if err := this.refresh(); err != nil {
		return fmt.Errorf("ranking %s: %w", this.name, err)
	}

	scheduleRefresh(this)

	return nil
}

func (this *FManager[T]) getName() string {
	return this.name
}

func (this *FManager[T]) getRefreshInterval() time.Duration {
	return this.conf.RefreshInterval
}

func (this *FManager[T]) refresh() error {
	regServers := server.GetAll()
	oldRanking := this.ranking.Load()
	newRanking := &FRanking[T]{Servers: make(map[cms.FServerId]*FServerRanking[T], len(regServers))}

	jobCh := make(chan cms.FServerId)
	resCh := make(chan *fRefreshRankingRes[T])

	for i := 0; i < len(regServers); i++ {
		go func() {
			serverId := <-jobCh
			var old *FServerRanking[T]
			if oldRanking == nil {
				old = nil
			} else {
				old = oldRanking.Servers[serverId]
			}
			new, err := this.refreshServer(serverId, old)
			resCh <- &fRefreshRankingRes[T]{serverId, new, err}
		}()
	}

	for serverId := range regServers {
		jobCh <- serverId
	}

	var err error
	for i := 0; i < len(regServers); i++ {
		res := <-resCh
		if res.err != nil {
			err = fmt.Errorf("server id %d: %w", res.serverId, res.err)
			continue
		}
		newRanking.Servers[res.serverId] = res.serverAdv
	}

	if err != nil {
		return err
	}

	this.ranking.Swap(newRanking)

	return nil
}

func (this *FManager[T]) refreshServer(serverId cms.FServerId,
	old *FServerRanking[T]) (*FServerRanking[T], error) {

	var new *FServerRanking[T]
	var err error

	new, err = this.refreshByPolicyFn(serverId)

	if err != nil {
		return nil, err
	}

	packRow := cms.RankingPackRowsByType[this.rankingType]
	if this.conf.DebugLogEnabled {
		zapper.Debug("Loaded ranking", "ServerId", serverId, "Name", this.name,
			"Top", packRow.MaxTopRankersCount, "LoadedPlayers", len(new.Top))
	}

	if this.isTopChanged(old, new) {
		ranker := new.Top[0]
		base := ranker.PlayerRank()
		keysAndValues := []any{
			"Name", this.name,
			"ServerId", int(serverId),
			"Nickname", base.Nickname,
			"Lv", base.Lv,
			"WinTime", base.WinTime,
		}
		keysAndValues = append(keysAndValues, ranker.LogKeysAndValues()...)
		zapper.Info("1st Player", keysAndValues...)
	}

	return new, nil
}

func (this *FManager[T]) refreshServerBreakTieKeepRank(
	serverId cms.FServerId) (*FServerRanking[T], error) {

	sYard, err := this.prepareSettle(serverId)
	if err != nil {
		return nil, fmt.Errorf("prepare settlement: %w", err)
	}

	ranking, err := this.loadTopRankingBreakTie(sYard)
	if err != nil {
		return nil, err
	}

	if len(ranking) == 0 {
		_ = this.finishSettle(sYard)
		return &FServerRanking[T]{}, nil
	}

	if sYard.shouldSettle {
		topSettleCount := num.Min(len(ranking), sYard.cfgTopCount)
		this.goSettle(ranking[:topSettleCount], sYard)
	}

	return this.makeServerRankingWith(ranking), nil
}

func (this *FManager[T]) refreshServerBreakTieResetRank(
	serverId cms.FServerId) (*FServerRanking[T], error) {

	sYard, err := this.prepareSettle(serverId)
	if err != nil {
		return nil, fmt.Errorf("prepare settlement: %w", err)
	}

	if !sYard.shouldSettle {
		ranking, err := this.loadTopRankingBreakTie(sYard)
		if err != nil {
			return nil, err
		}
		return this.makeServerRankingWith(ranking), nil
	}

	ranking, err := this.loadTopOrAllRanking(sYard)
	if err != nil {
		return nil, err
	}

	if len(ranking) == 0 {
		_ = this.finishSettle(sYard)
		return &FServerRanking[T]{time.Now(), []T{}}, nil
	}

	packRow := cms.RankingPackRowsByType[this.rankingType]
	cfgTopCount := num.Max(sYard.cfgTopCount, int(packRow.MaxTopRankersCount))

	if len(ranking) <= cfgTopCount {
		slices.SortFunc(ranking, this.cmpPlayerFn)
	} else {
		lastScore := ranking[cfgTopCount-1].PlayerRank().Score
		lastIndex := cfgTopCount
		for ; lastIndex < len(ranking); lastIndex++ {
			if ranking[lastIndex].PlayerRank().Score != lastScore {
				break
			}
		}
		slices.SortFunc(ranking[:lastIndex], this.cmpPlayerFn)
	}

	setCount := num.Min(len(ranking), cfgTopCount)
	for i := range setCount {
		ranking[i].PlayerRank().Rank = i + 1
	}

	this.goSettle(ranking, sYard)

	return this.makeServerRankingWith(ranking), nil
}

func (this *FManager[T]) refreshServerIgnoreTieResetRank(
	serverId cms.FServerId) (*FServerRanking[T], error) {

	sYard, err := this.prepareSettle(serverId)
	if err != nil {
		return nil, fmt.Errorf("prepare settlement: %w", err)
	}

	if cms.IsServerResetContent(this.resetContent) && sYard.shouldSettle {
		zapper.Debug("Festival ranking should settle", "ResetContent", this.resetContent.String())
	}

	ranking, err := this.loadTopOrAllRanking(sYard)
	if err != nil {
		return nil, err
	}

	if len(ranking) == 0 {
		_ = this.finishSettle(sYard)

		if sYard.shouldSettle {
			zapper.Info("Ranking settlement ends",
				"Name", this.name, "ServerId", int(serverId), "Count", 0)
		}

		return &FServerRanking[T]{time.Now(), []T{}}, nil
	}

	if sYard.shouldSettle {
		this.goSettle(ranking, sYard)
	}

	return this.makeServerRankingWith(ranking), nil
}

func (this *FManager[T]) loadTopRankingBreakTie(
	yard *fSettleYard[T],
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
		if len(bottom) == 0 {
			return nil, fmt.Errorf("no tail found")
		}
		for i := len(top) - 1; i >= 0; i-- {
			if top[i].Score != orgBottomScore {
				break
			}
			topCount--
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

	if err := wredis.GetRankersHeroFields(this.heroFields, ranking); err != nil {
		return nil, fmt.Errorf("hero fields: %w", err)
	}

	// optimization opportunity: sort only the same score rankers
	slices.SortFunc(ranking, this.cmpPlayerFn)

	setCount := num.Min(len(ranking), cfgTopCount)
	for i := range setCount {
		ranking[i].PlayerRank().Rank = i + 1
	}

	return ranking, nil
}

func (this *FManager[T]) loadTopOrAllRanking(yard *fSettleYard[T]) ([]T, error) {
	packRow := cms.RankingPackRowsByType[this.rankingType]
	cfgTopCount := num.Max(yard.cfgTopCount, int(packRow.MaxTopRankersCount))
	rankingKey := this.getRedisKey(yard)

	var top []redis.Z
	var err error

	if yard.shouldSettle {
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

		ranker.PlayerRank().Rank = i + 1
		ranking = append(ranking, ranker)
	}

	if err := wredis.GetRankersHeroFields(this.heroFields, ranking); err != nil {
		return nil, fmt.Errorf("hero fields: %w", err)
	}

	return ranking, nil
}

func (this *FManager[T]) makeServerRankingWith(ranking []T) *FServerRanking[T] {
	packRow := cms.RankingPackRowsByType[this.rankingType]
	resCount := num.Min(len(ranking), int(packRow.MaxTopRankersCount))
	resRanking := ranking[:resCount]
	return &FServerRanking[T]{time.Now(), resRanking}
}

func (this *FManager[T]) goSettle(top []T, yard *fSettleYard[T]) {
	if this.isSettlingServer(yard.serverId) {
		return
	}

	this.isSettling.Store(yard.serverId, true)
	yard.top = top
	yard.isSettling = &this.isSettling

	zapper.Debug("Ranking settlement starts", "Name", this.name, "ServerId", yard.serverId,
		"Top", len(yard.top))

	go this.settleFn(yard)
}

func (this *FManager[T]) isSettlingServer(serverId cms.FServerId) bool {
	if isSettling, ok := this.isSettling.Load(serverId); ok {
		return isSettling.(bool)
	}
	return false
}

func (this *FManager[T]) prepareSettle(serverId cms.FServerId) (*fSettleYard[T], error) {
	settleKey := wredis.MakeRankingSettleKey(this.name, serverId)
	var curResetCounter int
	if cms.IsServerResetContent(this.resetContent) {
		curResetCounter = genv.GServerResetCounter(serverId, this.resetContent)
	} else {
		curResetCounter = genv.GResetCounter(this.resetContent)
	}

	yard := &fSettleYard[T]{
		man:             this,
		serverId:        serverId,
		settleKey:       settleKey,
		shouldSettle:    false,
		oldResetCounter: curResetCounter,
		curResetCounter: curResetCounter,
		cfgTopCount:     0,
	}

	if this.isSettlingServer(serverId) {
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

func (this *FManager[T]) rewardTopSettle(yard *fSettleYard[T]) error {
	rankingType := this.rankingType
	packRow := cms.RankingPackRowsByType[rankingType]

	for _, ranker := range yard.top {
		rank := ranker.PlayerRank().Rank
		userId := ranker.PlayerRank().UserId
		rewardRow := getRankingRewardRow(rankingType, rank)
		if err := wdb.RewardTopRanker(&wdb.FRewardTopRanker{
			UserId:       userId,
			PackNo:       packRow.No,
			ResetCounter: yard.oldResetCounter,
			RewardNo:     rewardRow.No,
		}); err != nil {
			zapper.Error("Failed to reward top ranker", "ServerId", yard.serverId,
				"Name", this.name, "UserId", int(userId), "Rank", rank, "Error", err)
			return err
		}
	}

	return nil
}

func (this *FManager[T]) finishSettle(yard *fSettleYard[T]) error {
	if !yard.shouldSettle {
		return nil
	}

	err := wredis.HSet(yard.settleKey, wredis.GResetCounterField, yard.curResetCounter)
	if err != nil {
		zapper.Error("Failed to update ranking settle key", "ServerId", yard.serverId,
			"Name", this.name, "Error", err)
	}

	return err
}

func (this *FManager[T]) newPlayer(userIdStr string, score float64) (T, error) {
	userId, err := strconv.Atoi(userIdStr)
	if err != nil {
		var zero T
		return zero, err
	}

	base := &wdb.FBasePlayerRank{
		UserId: cms.FUserId(userId),
		Score:  score,
	}

	return this.newPlayerFn(base), nil
}

func (this *FManager[T]) isTopChanged(old, new *FServerRanking[T]) bool {
	if len(new.Top) == 0 {
		return false
	}
	if old == nil {
		return true
	}
	if len(old.Top) == 0 {
		return true
	}
	if old.Top[0].PlayerRank().UserId != new.Top[0].PlayerRank().UserId {
		return true
	}
	return false
}

func (this *FManager[T]) getRedisKey(yard *fSettleYard[T]) string {
	// 스테이지 랭킹은 카운터가 없다
	if this.rankingType == cms.RankingTypeStage || this.rankingType == cms.RankingTypeMateStage {
		return wredis.MakeRankingKeyWithoutCounter(yard.serverId, this.name)
	}

	if yard.shouldSettle {
		return wredis.MakeRankingKeyWithCounter(yard.serverId, this.name, yard.oldResetCounter)
	} else {
		return wredis.MakeRankingKeyWithCounter(yard.serverId, this.name, yard.curResetCounter)
	}
}

func settleToKeepRank[T wdb.IPlayerRank](yard *fSettleYard[T]) {
	defer yard.isSettling.Store(yard.serverId, false)

	defer func() {
		if p := recover(); p != nil {
			var buf [4096]byte
			n := runtime.Stack(buf[:], false)
			origin := fmt.Sprintf("Adv settlement server %d", yard.serverId)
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
		ServerId:     yard.serverId,
		PackNo:       packRow.No,
		ResetCounter: yard.oldResetCounter,
		RewardNo:     packRow.RankingRewardNo[len(packRow.RankingRewardNo)-1],
	})
	if err != nil {
		zapper.Error("Failed to reward bottom rankers", "ServerId", yard.serverId,
			"Name", rankingName, "Error", err)
		return
	}

	if err := wdb.RemoveRankCandidates(yard.serverId, packRow.No, yard.oldResetCounter); err != nil {
		zapper.Error("Failed to remove rank candidates", "ServerId",
			yard.serverId, "Name", rankingName, "Error", err)
		return
	}

	if err := yard.man.finishSettle(yard); err != nil {
		return
	}

	zapper.Info("Ranking settlement ends", "Name", rankingName, "ServerId", int(yard.serverId),
		"Top", len(yard.top), "Bottom", int(n))
}

func settleToResetRank[T wdb.IPlayerRank](yard *fSettleYard[T]) {
	defer yard.isSettling.Store(yard.serverId, false)

	defer func() {
		if p := recover(); p != nil {
			var buf [4096]byte
			n := runtime.Stack(buf[:], false)
			origin := fmt.Sprintf("%s settlement server %d", yard.man.name, yard.serverId)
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

	zapper.Info("Ranking settlement ends", "Name", rankingName, "ServerId", int(yard.serverId),
		"Count", len(yard.top))
}

func scheduleRefresh(man iManager) {
	gWg.Add(1)

	go func() {
		defer gWg.Done()

		for {
			now := time.Now()
			nextTime := calcTruncatedRefreshTime(now, man.getRefreshInterval())
			timer := time.NewTimer(time.Until(nextTime))

			select {
			case <-timer.C:
				err := man.refresh()
				if err != nil {
					zapper.Error("Failed to refresh ranking", "Name", man.getName(), "Error", err)
				}
			case <-gQuitCh:
				timer.Stop()
				return
			}
		}
	}()
}
*/
