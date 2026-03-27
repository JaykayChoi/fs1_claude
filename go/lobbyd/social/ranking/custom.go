package ranking

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fmt"
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/plog"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/wredis"
	"runtime"
	"sync/atomic"
	"time"
)

type FRefreshManager struct {
	name         string
	conf         *gconf.FRanking
	rankingType  cms.ERankingType
	resetContent cms.EResetContent
	isSettling   atomic.Bool
	settleFn     func(*fSettleRefreshYard) error
}

type fInitRefreshManParam struct {
	name         string
	conf         *gconf.FRanking
	rankingType  cms.ERankingType
	resetContent cms.EResetContent
	settleFn     func(*fSettleRefreshYard) error
}

type fSettleRefreshYard struct {
	man             *FRefreshManager
	settleKey       string
	shouldSettle    bool
	oldResetCounter int
	curResetCounter int
}

func (this *FRefreshManager) init(param *fInitRefreshManParam) error {
	this.conf = param.conf

	if len(param.name) == 0 {
		this.name = this.conf.Name
	} else {
		this.name = param.name
	}

	this.rankingType = param.rankingType
	this.resetContent = param.resetContent
	this.settleFn = param.settleFn

	if err := this.refresh(); err != nil {
		return fmt.Errorf("ranking %s: %w", this.name, err)
	}

	scheduleRefresh(this)

	return nil
}

func (this *FRefreshManager) getName() string {
	if len(this.name) == 0 {
		return this.conf.Name
	}
	return this.name
}

func (this *FRefreshManager) getRefreshInterval() time.Duration {
	if this.conf == nil {
		return 0
	}
	return this.conf.RefreshInterval
}

func (this *FRefreshManager) refresh() error {
	sYard, err := this.prepareSettle()
	if err != nil {
		return fmt.Errorf("prepare settlement: %w", err)
	}

	if sYard.shouldSettle {
		this.goSettle(sYard)
	}

	return nil
}

func (this *FRefreshManager) prepareSettle() (*fSettleRefreshYard, error) {
	settleKey := wredis.MakeRankingSettleKeyByName(this.name)
	curResetCounter := genv.GResetCounter(this.resetContent)

	yard := &fSettleRefreshYard{
		man:             this,
		settleKey:       settleKey,
		shouldSettle:    false,
		oldResetCounter: curResetCounter,
		curResetCounter: curResetCounter,
	}

	if this.isSettling.Load() {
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

	return yard, nil
}

func (this *FRefreshManager) finishSettle(yard *fSettleRefreshYard) error {
	if !yard.shouldSettle {
		return nil
	}

	err := wredis.HSet(yard.settleKey, wredis.GResetCounterField, yard.curResetCounter)
	if err != nil {
		return fmt.Errorf("Failed to update ranking settle key: %w", err)
	}

	return nil
}

func (this *FRefreshManager) goSettle(yard *fSettleRefreshYard) {
	if !this.isSettling.CompareAndSwap(false, true) {
		return
	}

	zapper.Info("Ranking settlement starts", "Name", this.name)

	go func() {
		defer yard.man.isSettling.Store(false)

		defer func() {
			if p := recover(); p != nil {
				var buf [4096]byte
				n := runtime.Stack(buf[:], false)
				origin := fmt.Sprintf("%s settlement", yard.man.name)
				plog.Dump(p, origin, buf[:n])
			}
		}()

		if err := this.settleFn(yard); err != nil {
			zapper.Error("Failed to settle ranking", "Name", yard.man.name, "Error", err)
			return
		}

		if err := yard.man.finishSettle(yard); err != nil {
			zapper.Error("Failed to finish ranking settlement", "Name", yard.man.name, "Error", err)
			return
		}

	}()
}

func settleRankingTypeGuildMember(yard *fSettleRefreshYard) error {
	if yard.man.rankingType != cms.RankingTypeGuildMemberReyja {
		return fmt.Errorf("invalid ranking type %s for guild member settlement", yard.man.rankingType)
	}

	keyPattern := fmt.Sprintf(wredis.GGuildMemberScoreKeyPatternToSettle,
		yard.man.name, yard.oldResetCounter)

	keys, err := wredis.Keys(keyPattern)
	if err != nil {
		return err
	}

	guildIds := genv.GGetGuildIds()

	for _, guildId := range guildIds {
		scores := GNewGuildMemberScore(guildId)
		if len(scores) == 0 {
			zapper.Warn("Empty guild for settlement of members", "GuildId", guildId)
			continue
		}

		if err := GetGuildMemberReyjaScore(guildId, yard.oldResetCounter, scores); err != nil {
			zapper.Error("Failed to get guild member reyja score for settlement",
				"Name", yard.man.conf.Name, "GuildId", guildId, "Error", err)
			continue
		}

		rankingType := yard.man.rankingType
		packRow := cms.RankingPackRowsByType[rankingType]

		for i, score := range scores {
			rank := i + 1
			rewardRow := getRankingRewardRow(rankingType, rank)

			if err := wdb.RewardTopRanker(&wdb.FRewardTopRanker{
				UserId:       score.UserId,
				PackNo:       packRow.No,
				ResetCounter: yard.oldResetCounter,
				RewardNo:     rewardRow.No,
			}); err != nil {
				zapper.Error("Failed to reward top ranker", "GuildId", guildId,
					"Name", yard.man.name, "UserId", int(score.UserId), "Rank", rank, "Error", err)
				return err
			}
		}

		if yard.man.conf.DebugLogEnabled {
			zapper.Info("Guild member settlement done", "GuildId", guildId, "Name", yard.man.name)
		}
	}

	zapper.Info("Guild member settlement done", "Name", yard.man.name, "Guilds", len(keys))

	return nil
}
*/
