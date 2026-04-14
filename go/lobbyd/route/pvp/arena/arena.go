package pvp_arena

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
package pvp_arena

import (
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/social/lookup"
	"fs1/lobbyd/social/ranking"
	"fs1/lobbyd/world/wpvp"
	"fs1/lobbyd/world/wunlock"
	"fs1/proto/c2l"
	"fs1/proto/co"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

func Route(secure *gin.RouterGroup) {
	secure.POST("/pvp/arena/register", handleRegister)
	secure.POST("/pvp/arena/home", handleHome)
	secure.POST("/pvp/arena/candidates", handleCandidates)
	secure.POST("/pvp/arena/enter", handleEnter)
	secure.POST("/pvp/arena/win", handleWin)
	secure.POST("/pvp/arena/lose", handleLose)
}

func handleRegister(c *gin.Context) {
	packet := &c2l.FPvpArenaRegister{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := validateCommonArena(c)
	if s == nil {
		return
	}

	myHero := s.Store().User

	if myHero.IsRegisteredArena() {
		rtutil.JsonSerr(c, serr.CodeInvalidParamIgnored)
		return
	}

	if err := lookup.SaveAll(s); err != nil {
		zapper.Warn("Failed to save lookup to redis",
			"AccountId", s.NumAccountId(), "UserId", s.NumUserId(), "Error", err)
	}

	if err := ranking.RegisterArena(s.UserId(), s.Store(),
		packet.GirlCombatPower, packet.LordCombatPower); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	rtutil.Log(c,
		zapper.Int("ServerFlag", int(myHero.RegServer.ServerFlag)),
	)

	out := &l2c.FPvpArenaRegister{
		RegServer: myHero.RegServer,
	}

	c.JSON(http.StatusOK, out)
}

func handleHome(c *gin.Context) {
	packet := &c2l.FPvpArenaHome{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := validateCommonArena(c)
	if s == nil {
		return
	}

	myHero := s.Store().User

	if !myHero.IsRegisteredArena() {
		if err := lookup.SaveAll(s); err != nil {
			zapper.Warn("Failed to save lookup to redis",
				"AccountId", s.NumAccountId(), "UserId", s.NumUserId(), "Error", err)
		}

		if err := ranking.RegisterArena(s.UserId(), s.Store(),
			packet.GirlCombatPower, packet.LordCombatPower); err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}
	} else {
		wpvp.SaveClientCombatPower(s, packet.GirlCombatPower, packet.LordCombatPower)
		if err := wpvp.RefreshStore(s); err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}
	}

	rankings := make([]co.FArenaRanking, len(cms.ArenaRankingTypes))
	resetCounter := myHero.Pvp.Arena.ResetCounter
	rankingRecords := make([]co.FRankingArenaRecords, len(cms.ArenaRankingTypes))

	myArena := myHero.Pvp.Arena
	myArena.RankingRecords = make(map[cms.ERankingType][]co.FArenaRecord)

	for i, rtype := range cms.ArenaRankingTypes {
		rankings[i].RankingType = rtype
		if err := wpvp.GetArenaRanking(s, resetCounter, cms.ArenaHomeMaxTopCount,
			&rankings[i]); err != nil {
			rtutil.JsonSerrFull(c, err)
			return
		}

		rankingRecords[i].RankingType = rtype
		rankingRecords[i].Records = ranking.GetArenaRecords(s.UserId(), rtype)

		myArena.RankingRecords[rtype] = rankingRecords[i].Records
	}

	rtutil.Log(c,
		zapper.Int("ServerFlag", int(myHero.RegServer.ServerFlag)),
		zapper.Int("Rankings", len(rankings)),
		zapper.Int("RankingRecords", len(rankingRecords)),
	)

	out := &l2c.FPvpArenaHome{
		RegServer:               myHero.RegServer,
		PreSettlementMarginSec:  int32(gconf.GameRule.ArenaPreSettlementMarginSec),
		PostSettlementMarginSec: int32(gconf.GameRule.ArenaPostSettlementMarginSec),
		Rankings:                rankings,
		RankingRecords:          rankingRecords,
		PvpAttackMults:          gconf.Var().PvpAttackMults,
	}

	c.JSON(http.StatusOK, out)
}

func validateCommonArena(c *gin.Context) *session.FSession {
	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return nil
	}

	if !wunlock.IsArenaUnlocked(s.Store()) {
		rtutil.JsonSerr(c, serr.CodeUnlockFirst)
		return nil
	}

	if !gconf.IsToggleContentOn(cms.ToggleContentArena) {
		rtutil.JsonSerr(c, serr.CodeUnavailable)
		return nil
	}

	return s
}
*/
