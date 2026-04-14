package wpvp

/*
import (
	"errors"
	"fs1/cms"
	"fs1/common/num"
	"fs1/common/zapper"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/session"
	"fs1/lobbyd/social/ranking"
	"fs1/lobbyd/social/ranking/provider"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/witem"
	"fs1/proto/co"
	"fs1/serr"
	"math"
	"time"
)

type FArenaCombatYard struct {
	s       *session.FSession
	packRow *cms.FRankingPackRow
	isWin   bool
	oppId   cms.FUserId
	myArena *genv.FArena

	// output
	itemDiff       *genv.FItemDiff
	myArenaRecord  co.FArenaRecord
	oppArenaRecord co.FArenaRecord
}

func HandleArenaCombatResult(s *session.FSession,
	packRow *cms.FRankingPackRow, oppId cms.FUserId, isWin bool) (*FArenaCombatYard, *serr.FError) {

	yard := &FArenaCombatYard{
		s:       s,
		packRow: packRow,
		isWin:   isWin,
		oppId:   oppId,
		myArena: s.Store().User.Pvp.Arena,
	}

	defer resetArena(yard.myArena)

	err := procCombat(yard)
	if err != nil {
		return nil, err
	}

	return yard, nil
}

func procCombat(yard *FArenaCombatYard) *serr.FError {
	if yard.myArena.OppId.IsInvalid() {
		return serr.New(serr.CodePlayerNotFound, errors.New("combat without candidate"))
	}

	if yard.myArena.OppId != yard.oppId {
		return serr.New(serr.CodePlayerNotFound, errors.New("opponent mismatch"))
	}

	if isArenaTimeout(yard) {
		return serr.New(serr.CodeContentTimeout, errors.New("arena timeout"))
	}

	if err := rewardCombat(yard); err != nil {
		return err
	}

	if err := ranking.SaveArenaCombat(yard); err != nil {
		zapper.Error("Cannot save arena combat",
			"UserId", yard.s.NumUserId(), "OppId", int(yard.oppId), "Error", err)
		return serr.New(serr.CodeUnavailable, errors.New("cannot save arena combat"))
	}

	return nil
}

func isArenaTimeout(yard *FArenaCombatYard) bool {
	arenaPackRow := yard.packRow.ArenaPackNoRow
	return isArenaTimeoutByArenaPack(arenaPackRow, yard.myArena.EnterTime)
}

func isArenaTimeoutByArenaPack(packRow *cms.FArenaPackRow, enterTime time.Time) bool {
	factor := gconf.Var().ArenaTimeoutMultParam
	timeout := time.Duration(factor*float64(packRow.StageLimitTime)) * time.Second
	return time.Now().After(enterTime.Add(timeout))
}

func rewardCombat(yard *FArenaCombatYard) *serr.FError {
	if !shouldRewardArena(yard) {
		return nil
	}

	yard.itemDiff = genv.NewItemDiff()
	arenaPackRow := yard.packRow.ArenaPackNoRow

	witem.IncItemGroupToDiff(yard.s, &genv.FItem{
		Row:    arenaPackRow.ItemNoRow,
		Amount: int(arenaPackRow.Amount),
	}, yard.itemDiff)

	if arenaPackRow.Item2NoRow != nil {
		witem.IncItemGroupToDiff(yard.s, &genv.FItem{
			Row:    arenaPackRow.Item2NoRow,
			Amount: int(arenaPackRow.Amount2),
		}, yard.itemDiff)
	}

	if arenaPackRow.Item3NoRow != nil {
		witem.IncItemGroupToDiff(yard.s, &genv.FItem{
			Row:    arenaPackRow.Item3NoRow,
			Amount: int(arenaPackRow.Amount3),
		}, yard.itemDiff)
	}

	return nil
}

func shouldRewardArena(yard *FArenaCombatYard) bool {
	if gconf.GameRule.ArenaShouldRewardWinner && yard.isWin {
		return true
	}

	if gconf.GameRule.ArenaShouldRewardLoser && !yard.isWin {
		return true
	}

	return false
}

func (this *FArenaCombatYard) Session() *session.FSession {
	return this.s
}

func (this *FArenaCombatYard) ItemDiff() *genv.FItemDiff {
	return this.itemDiff
}

func (this *FArenaCombatYard) MyArenaRecord() *co.FArenaRecord {
	return &this.myArenaRecord
}

func (this *FArenaCombatYard) OppArenaRecord() *co.FArenaRecord {
	return &this.oppArenaRecord
}

func (this *FArenaCombatYard) RankingType() cms.ERankingType {
	return this.packRow.RankingType
}

func (this *FArenaCombatYard) ClusterId() cms.FClusterId {
	return this.s.Store().User.RegServer.ClusterId
}

func (this *FArenaCombatYard) UserId() cms.FUserId {
	return this.s.UserId()
}

func (this *FArenaCombatYard) OppId() cms.FUserId {
	return this.oppId
}

func (this *FArenaCombatYard) ResetCounter() int {
	return this.myArena.ResetCounter
}

func (this *FArenaCombatYard) CalcNewScores(
	user, opponent *wdb.FClusterRank, isOppProtected bool) (*co.FArenaRecord, *co.FArenaRecord) {

	calcArenaRecordScoreDiff(this, user, opponent, isOppProtected)
	finalizeArenaRecord(this, user, opponent)

	return &this.myArenaRecord, &this.oppArenaRecord
}

func calcArenaRecordScoreDiff(yard *FArenaCombatYard, user, opponent *wdb.FClusterRank,
	isOppProtected bool) {

	myOldScore := int32(user.Score)
	oppOldScore := int32(opponent.Score)

	myScoreDiff := &yard.myArenaRecord.MyScoreDiff
	oppScoreDiff := &yard.oppArenaRecord.MyScoreDiff

	myScoreDiff.OldScore = myOldScore
	oppScoreDiff.OldScore = oppOldScore

	if yard.s.IsSavingRankingBlocked() {
		myScoreDiff.NewScore = yard.packRow.ArenaPackNoRow.BaseScore
		oppScoreDiff.NewScore = oppOldScore
	} else {
		deltaScore := oppOldScore - myOldScore
		scoreRow := cms.FindArenaScoreRow(yard.RankingType(), deltaScore)

		var myEarnedScore int32
		if yard.isWin {
			myEarnedScore = scoreRow.WinScore
		} else {
			myEarnedScore = scoreRow.LoseScore
		}
		myScoreDiff.NewScore = myOldScore + myEarnedScore
		myScoreDiff.NewScore = num.Max(myScoreDiff.NewScore, 0)

		if isOppProtected {
			oppScoreDiff.NewScore = oppOldScore
		} else {
			oppScoreDiff.NewScore = oppOldScore - calcOppEarnedScore(myEarnedScore)
			oppScoreDiff.NewScore = num.Max(oppScoreDiff.NewScore, 0)
		}
	}

	yard.myArenaRecord.OppScoreDiff = yard.oppArenaRecord.MyScoreDiff
	yard.oppArenaRecord.OppScoreDiff = yard.myArenaRecord.MyScoreDiff
}

func finalizeArenaRecord(yard *FArenaCombatYard, user, opponent *wdb.FClusterRank) {
	yard.myArenaRecord.IsWin = yard.isWin
	yard.myArenaRecord.IsAttacked = false
	yard.myArenaRecord.Opponent = cloneToArenaRank(opponent)

	yard.oppArenaRecord.IsWin = !yard.isWin
	yard.oppArenaRecord.IsAttacked = true
	yard.oppArenaRecord.Opponent = cloneToArenaRank(user)
}

func cloneToArenaRank(src *wdb.FClusterRank) co.FArenaRank {
	clone := provider.CloneClusterRank(src)
	clone.WinTime = time.Now()
	return ToProtoArenaRank(clone)
}

func calcOppEarnedScore(myEarnedScore int32) int32 {
	rate := gconf.Var().ArenaOppEarnedScoreRate
	rounded := math.Round(float64(myEarnedScore) * rate)
	score := int32(rounded)

	if score == 0 {
		if myEarnedScore > 0 {
			return 1
		} else if myEarnedScore < 0 {
			return -1
		} else {
			return 0
		}
	}

	return score
}
*/
