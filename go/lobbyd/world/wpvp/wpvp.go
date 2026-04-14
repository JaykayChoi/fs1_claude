package wpvp

/*
import (
	"errors"
	"fmt"
	"fs1/cms"
	"fs1/common/container"
	"fs1/common/zapper"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/session"
	"fs1/lobbyd/social/lookup"
	"fs1/lobbyd/social/ranking"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world"
	"fs1/lobbyd/world/witem"
	"fs1/lobbyd/wredis"
	"fs1/proto/co"
	"fs1/serr"
	"time"
)

type FClusterRanking = ranking.FClusterRanking[*wdb.FClusterRank]

// not critical if failed
func SaveClientCombatPower(s *session.FSession, girlCombatPower, lordCombatPower float64) {
	myHero := s.Store().User
	if girlCombatPower <= 0 {
		girlCombatPower = myHero.GirlCombatPower
	}
	if lordCombatPower <= 0 {
		lordCombatPower = myHero.LordCombatPower
	}

	if myHero.GirlCombatPower == girlCombatPower && myHero.LordCombatPower == lordCombatPower {
		return
	}

	if err := wdb.UpdateCombatPower(s.UserId(), girlCombatPower, lordCombatPower); err != nil {
		zapper.Error("Cannot save combat power to db", "UserId", s.NumUserId(), "Error", err)
		return
	}

	myHero.GirlCombatPower = girlCombatPower
	myHero.LordCombatPower = lordCombatPower

	if err := lookup.SaveCombatPower(s.UserId(), girlCombatPower, lordCombatPower); err != nil {
		zapper.Error("Cannot save combat power to redis", "UserId", s.NumUserId(), "Error", err)
		return
	}

	ranking.UpdateArenaUserCombatPower(s)
}

func OnLogout(s *session.FSession) {
	if s == nil {
		return
	}

	myHero := s.Store().User
	if myHero == nil {
		return
	}

	if !myHero.IsRegisteredArena() {
		return
	}

	resetArenaOnLogout(s)
}

func OnCheckIn(s *session.FSession) {
	if s == nil {
		return
	}

	myHero := s.Store().User
	if myHero == nil {
		return
	}

	if !myHero.IsRegisteredArena() {
		return
	}

	myArena := myHero.Pvp.Arena
	resetCounter := genv.GResetCounter(cms.ResetContentArenaWeekly)

	if myArena.ResetCounter == resetCounter {
		if loseArenaCombatIfTimeout(s) {
			resetArena(myArena)
		}
		return
	}

	world.UpdateHeroStat(s, true)

	if err := ranking.ReregisterArena(s.UserId(), s.Store(), resetCounter); err != nil {
		zapper.Warn("Cannot reregister arena on check-in", "UserId", s.NumUserId(), "Error", err)
	} else {
		myArena.ResetCounter = resetCounter
	}

	resetArena(myArena)
}

func RefreshStore(s *session.FSession) error {
	if !gconf.IsToggleContentOn(cms.ToggleContentArena) {
		return nil
	}

	store := s.Store()
	myHero := store.User

	// arena
	if !myHero.IsRegisteredArena() {
		return nil
	}

	userId := s.UserId()
	myArena := myHero.Pvp.Arena
	myClusterId := myHero.RegServer.ClusterId
	resetCounter := genv.GResetCounter(cms.ResetContentArenaWeekly)

	if myArena.ResetCounter == 0 {
		// login without cache
		// checking only one ranking type is enough
		if ok, err := wredis.HasArenaGirlRank(userId, myClusterId, resetCounter); err != nil {
			return fmt.Errorf("cannot get arena rank: %w", err)
		} else if !ok {
			world.UpdateHeroStat(s, true)

			if err := ranking.ReregisterArena(userId, store, resetCounter); err != nil {
				return fmt.Errorf("cannot reregister arena: %w", err)
			}
		}
		myArena.ResetCounter = resetCounter
		resetArena(myArena)
		return nil
	}

	if myArena.ResetCounter == resetCounter {
		loseArenaCombatIfTimeout(s)
		resetArena(myArena)
		return nil
	}

	world.UpdateHeroStat(s, true)

	if err := ranking.ReregisterArena(userId, store, resetCounter); err != nil {
		return fmt.Errorf("cannot reregister arena: %w", err)
	}

	myArena.ResetCounter = resetCounter

	resetArena(myArena)

	return nil
}

func GetArenaRanking(s *session.FSession,
	resetCounter int, maxTopCount int, out *co.FArenaRanking) *serr.FError {

	rtype := out.RankingType
	myHero := s.Store().User
	myClusterId := myHero.RegServer.ClusterId
	myRank, err := ranking.GetClusterRank(s.UserId(), myClusterId, rtype, resetCounter)
	if err != nil {
		if !errors.Is(err, wredis.GErrNil) {
			return serr.New(serr.CodeGeneral, err)
		}
		myRank = &wdb.FClusterRank{
			FBaseClusterRank: &wdb.FBaseClusterRank{
				Uint32Id: uint32(s.UserId()),
			},
		}
	}

	clusterRanking := ranking.GetClusterRanking(myClusterId, rtype)

	top := clusterRanking.Top
	if len(top) > maxTopCount {
		top = top[:maxTopCount]
	}

	out.MyRank = ToProtoArenaRank(myRank)
	out.TopTimeUs = cms.FI64Id(clusterRanking.RefreshTime.Unix())
	out.TopRanking = container.TransformSlice(top, ToProtoArenaRank)

	return nil
}

func ToProtoArenaRank(v1 *wdb.FClusterRank) co.FArenaRank {
	return co.FArenaRank{
		UserId:             v1.UserId,
		ServerId:           v1.ServerId,
		Nickname:           v1.Nickname,
		ChatProfileImageNo: v1.ChatProfileImageNo,
		GuildId:            v1.GuildId,
		GuildName:          v1.GuildName,
		GuildEmblemNo:      v1.GuildEmblemNo,
		CombatPower:        v1.CombatPower,
		Rank:               int32(v1.Rank),
		Score:              int32(v1.Score),
		WinTimeUs:          cms.FI64Id(v1.WinTime.Unix()),
	}
}

func resetArena(myArena *genv.FArena) {
	// clear data set from home
	// client should visit home after combat
	myArena.RankingRecords = nil
	myArena.RankingType = cms.RankingTypeMax

	// cleanup data set from get candidates ~ combat end
	myArena.MyRank = nil
	myArena.CandiPool = nil
	myArena.Candidates = nil
	myArena.CandiPoolTime = time.Time{}
	myArena.OppId = cms.UserIdInvalid
	myArena.EnterTime = time.Time{}
}

func resetArenaOnLogout(s *session.FSession) {
	myArena := s.Store().User.Pvp.Arena

	defer resetArena(myArena)

	if !hasPendingArenaCombat(s) {
		return
	}

	// no timeout checking
	forceLoseArenaCombat(s)
}

func loseArenaCombatIfTimeout(s *session.FSession) bool {
	myArena := s.Store().User.Pvp.Arena

	if !hasPendingArenaCombat(s) {
		return false
	}

	rankingPackRow := cms.RankingPackRowsByType[myArena.RankingType]
	if !isArenaTimeoutByArenaPack(rankingPackRow.ArenaPackNoRow, myArena.EnterTime) {
		return false
	}

	forceLoseArenaCombat(s)

	return true
}

func hasPendingArenaCombat(s *session.FSession) bool {
	myArena := s.Store().User.Pvp.Arena

	if myArena.OppId.IsInvalid() {
		return false
	}

	if !cms.IsValidRankingType(int32(myArena.RankingType)) {
		zapper.Warn("Arena ranking type is invalid when OppId is valid",
			"UserId", s.NumUserId(),
			"OppId", int(myArena.OppId),
			"EnterTime", myArena.EnterTime,
		)
		return false
	}

	if !isValidArenaOpponent(myArena, myArena.OppId) {
		zapper.Warn("Arena opponent is not valid",
			"UserId", s.NumUserId(),
			"OppId", int(myArena.OppId),
			"CandidatesLength", len(myArena.Candidates),
			"EnterTime", myArena.EnterTime,
		)
		return false
	}

	if myArena.EnterTime.IsZero() {
		zapper.Warn("Arena EnterTime is zero when OppId and RankingType is valid",
			"UserId", s.NumUserId(),
			"OppId", int(myArena.OppId),
			"RankingType", myArena.RankingType,
		)
		return false
	}

	return true
}

func forceLoseArenaCombat(s *session.FSession) {
	myArena := s.Store().User.Pvp.Arena
	rankingPackRow := cms.RankingPackRowsByType[myArena.RankingType]

	yard := &FArenaCombatYard{
		s:       s,
		packRow: rankingPackRow,
		isWin:   false,
		oppId:   myArena.OppId,
		myArena: s.Store().User.Pvp.Arena,
	}

	err := procCombat(yard)
	if err != nil {
		zapper.Error("Failed to force lose arena combat",
			"UserId", s.NumUserId(),
			"RankingType", myArena.RankingType,
			"OppId", int(myArena.OppId),
			"EnterTime", myArena.EnterTime,
		)
		return
	}

	zapper.Info("Force lose arena combat", "UserId", s.NumUserId(), "OppId", int(myArena.OppId))

	if yard.ItemDiff() != nil {
		if err := witem.ValidateDiff(nil, s, yard.ItemDiff()); err != nil {
			zapper.Error("Invalid item diff to force lose arena combat",
				"UserId", s.NumUserId(),
				"OppId", int(myArena.OppId),
				"RankingType", myArena.RankingType,
				"EnterTime", myArena.EnterTime,
				"Error", err,
			)
			return
		}

		if err := wdb.SaveInventory(s.UserId(), yard.ItemDiff()); err != nil {
			zapper.Error("Failed to save item diff to force lose arena combat",
				"UserId", s.NumUserId(),
				"OppId", int(myArena.OppId),
				"RankingType", myArena.RankingType,
				"EnterTime", myArena.EnterTime,
				"Error", err,
			)
			return
		}

		witem.ApplyToInventory(s, yard.ItemDiff())
	}
}
*/
