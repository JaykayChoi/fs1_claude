package adv

/*
import (
	"errors"
	"fmt"
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/hack"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/social/guild"
	"fs1/lobbyd/social/ranking"
	"fs1/lobbyd/subsys/notifier"
	"fs1/lobbyd/world"
	"fs1/lobbyd/world/wmon"
	"fs1/lobbyd/world/wtrack"
	"fs1/lobbyd/wredis"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

func handleStatus(c *gin.Context) {
	s := session.Default(c)

	if s.Store().Adv == nil {
		var err error
		s.Store().Adv, err = getOrCreateAdv(s.UserId())
		if err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}
	}

	// adv/status is last one for client's loading
	if !rtutil.RevalidateStoreComplete(c, s.Store()) {
		return
	}

	myAdv := s.Store().Adv
	myHero := s.Store().Hero

	out := &l2c.FAdvStatus{
		Difficulty:        int32(myAdv.Difficulty),
		HighestStageNo:    myAdv.HighestStageNo,
		HighestDifficulty: int32(myAdv.HighestStageDiff),
		HighestStageUs:    cms.FI64Id(myAdv.HighestStageTime.Unix()),
		CurrentStageUs:    cms.FI64Id(myAdv.CurrentStageTime.Unix()),
		AreaFlag:          int8(myAdv.AreaFlag),
		FoundMonsters:     mapToProtoFoundMonsters(myAdv.FoundMonMap),
		SummonStageUs:     cms.FI64Id(myAdv.SummonStageTime.Unix()),
		SummonRepeatCount: int32(myAdv.SummonRepeatCount),
		SummonDropMult:    int32(myAdv.SummonDropMult),
	}

	if myAdv.CurrentStageRow == nil {
		out.CurrentStageNo = cms.AdvStageNoInvalid
	} else {
		out.CurrentStageNo = myAdv.CurrentStageRow.No

		if len(myAdv.CurrentStageSpawns) == 0 {
			myAdv.IsNewStage = genv.IsHighestStageRenewal(myAdv)
			yard := wmon.SpawnForStageByAdv(s.Store(), cms.AdvTypeHero)
			if yard.Err != nil {
				rtutil.JsonSerrWithError(c, serr.CodeGeneral, yard.Err)
				return
			}

			myAdv.CurrentStageSpawns = yard.SpawnWaves
		}

		if len(myAdv.CurrentStageSpawns) == 0 {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral,
				fmt.Errorf("no spawn for adv stage %d", myAdv.CurrentStageRow.No))
			return
		}

		out.SpawnWaves = myAdv.CurrentStageSpawns
	}

	if myAdv.SummonStageRow == nil {
		out.SummonStageNo = cms.AdvStageNoInvalid
	} else {
		out.SummonStageNo = myAdv.SummonStageRow.No

		if len(myAdv.SummonStageSpawns) == 0 {
			yard := wmon.SpawnForStageBySummon(myAdv, s.Store().Hero, s.Store().Inven)
			if yard.Err != nil {
				rtutil.JsonSerrWithError(c, serr.CodeGeneral, yard.Err)
				return
			}
			myAdv.SummonStageSpawns = yard.SpawnWaves
		}

		if len(myAdv.SummonStageSpawns) == 0 {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral,
				fmt.Errorf("no spawn for summon stage %d", myAdv.SummonStageRow.No))
			return
		}

		out.SummonSpawnWaves = myAdv.SummonStageSpawns
	}

	myMateAdvCommon := &s.Store().MateReg.Adv.FAdvCommon
	if srr := postProcessCommonOnStatus(s, myMateAdvCommon, cms.AdvTypeMate); srr != nil {
		rtutil.JsonSerrFull(c, srr)
		return
	}

	out.MateAdv = genv.ToProtoAdv(myMateAdvCommon)
	out.MadDailyLimits = genv.ToProtoMadDailyLimits(s.Store().MateReg.Adv.DropDailyLimit)

	if !finalizeStoreComplete(c, s, out) {
		return
	}

	rtutil.Log(c,
		zapper.Int("StageNo", int(out.CurrentStageNo)),
		zapper.Int("AreaFlag", myAdv.AreaFlag),
		zapper.Int("HighStageNo", int(out.HighestStageNo)),
		zapper.Int("Difficulty", int(out.Difficulty)),
		zapper.Int("SummonStageNo", int(out.SummonStageNo)),
		zapper.Int("SummonRepeatCount", myAdv.SummonRepeatCount),
		zapper.Int("SummonDropMult", myAdv.SummonDropMult),
		zapper.Int("MateStageNo", int(out.MateAdv.CurrentStageNo)),
		zapper.Int("MateAreaFlag", myMateAdvCommon.AreaFlag),
		zapper.Int("MateHighStageNo", int(out.MateAdv.HighestStageNo)),
		zapper.Int("MateDifficulty", int(out.MateAdv.Difficulty)),
		myHero.CombatPowerLogField())

	c.JSON(http.StatusOK, out)
}

func finalizeStoreComplete(c *gin.Context, s *session.FSession, out *l2c.FAdvStatus) bool {
	myHero := s.Store().Hero

	if myHero.CombatPower() == 0 {
		world.ResetHeroStat(s)
	}

	guildId := guild.GetGuildIdByUser(s.UserId())
	s.Store().Hero.UserGuild.GuildId = guildId

	if gconf.IsPushdEnabled {
		if err := notifier.RegisterUser(s.UserId(), s.Nickname(), s.ChatProfileImageNo(), s.NumId(),
			&myHero.RegServer, guildId); err != nil {
			zapper.Error("RegisterUser failed",
				"AccountId", s.NumAccountId(), "UserId", s.NumUserId(), "NickName", s.Nickname(),
				"Error", err)
		}
	}

	rank, err := getRanking(s)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, fmt.Errorf("get ranking failed: %w", err))
		return false
	}

	out.Rank = int32(rank)

	wtrack.RegisterFestivalStageRankingIfNeeded(s)

	return true
}

func getRanking(s *session.FSession) (int, error) {
	userId := s.UserId()
	myHero := s.Store().Hero
	myAdv := s.Store().Adv

	if !myHero.IsRegisteredRanking() {
		return 0, nil
	}

	player, err := ranking.GetAdvRank(userId, myHero.RegServer.ServerId)
	if err == nil {
		return player.Rank, nil
	}

	if !errors.Is(err, wredis.GErrNil) {
		return 0, err
	}

	// redis nil error is not possible for normal players,
	// but it's convenient to recover for test accounts
	if myAdv.HighestStageNo.IsInvalid() {
		return 0, nil
	}

	if err = ranking.SaveAdv(s, hack.ColorValToIgnoreRanking); err != nil {
		return 0, err
	}

	// try again
	player, err = ranking.GetAdvRank(userId, myHero.RegServer.ServerId)
	if err != nil {
		return 0, err
	}

	return player.Rank, nil
}
*/
