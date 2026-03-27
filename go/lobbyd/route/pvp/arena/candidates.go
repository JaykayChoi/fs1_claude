package pvp_arena

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
package pvp_arena

import (
	"errors"
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/world/wpvp"
	"fs1/proto/c2l"
	"fs1/proto/co"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

type fAfterHomeYard struct {
	s       *session.FSession
	packRow *cms.FRankingPackRow
}

func handleCandidates(c *gin.Context) {
	packet := &c2l.FPvpArenaGetCandidates{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	yard := validateAfterHome(c, packet.ArenaPackNo)
	if yard == nil {
		return
	}

	ranking := &co.FArenaRanking{RankingType: yard.packRow.RankingType}

	if err := wpvp.GetArenaCandidates(yard.s, ranking); err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}

	rtutil.Log(c,
		zapper.Int("Candidates", len(ranking.TopRanking)),
	)

	out := &l2c.FPvpArenaGetCandidates{
		TopTimeUs:   ranking.TopTimeUs,
		ArenaPackNo: packet.ArenaPackNo,
		Candidates:  ranking.TopRanking,
	}

	c.JSON(http.StatusOK, out)
}

func validateAfterHome(c *gin.Context, arenaPackNo cms.FArenaPackNo) *fAfterHomeYard {
	arenaPackRow := cms.ArenaPack[arenaPackNo]
	if arenaPackRow == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return nil
	}

	s := validateCommonArena(c)
	if s == nil {
		return nil
	}

	if !s.Store().Hero.IsRegisteredArena() {
		rtutil.JsonSerr(c, serr.CodeDisqualifiedForRanking)
		return nil
	}

	myArena := s.Store().Hero.Pvp.Arena
	if myArena.RankingRecords == nil {
		rtutil.JsonSerrWithError(c, serr.CodeContentReset, errors.New("no ranking records"))
		return nil
	}

	return &fAfterHomeYard{
		s:       s,
		packRow: arenaPackRow.RankingPackNoRow,
	}
}
*/
