package social

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"errors"
	"fs1/cms"
	"fs1/common/container"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/social/guild"
	"fs1/lobbyd/social/ranking"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world"
	"fs1/lobbyd/wredis"
	"fs1/proto/c2l"
	"fs1/proto/co"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"
	"time"

	"github.com/gin-gonic/gin"
)

func handleGuildGetRanking(c *gin.Context) {
	packet := &c2l.FSocialGuildGetRanking{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	packRow := cms.RankingPack[packet.PackNo]
	if packRow == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	rankingType := packRow.RankingType

	if rankingType != cms.RankingTypeGuildReyja && rankingType != cms.RankingTypeGuildRaid {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	yard := validateGetRanking(c, rankingType)
	if yard == nil {
		return
	}

	myHero := yard.s.Store().Hero
	myClusterId := myHero.RegServer.ClusterId

	myRank := guild.NewGuildRankByUser(yard.s.UserId())
	if myRank == nil {
		myRank = guild.NewEmptyGuildRank()
	} else {
		var resetCounter int
		switch rankingType {
		case cms.RankingTypeGuildReyja:
			resetCounter = world.ResetCounter(cms.ResetContentDgWeekly)
		case cms.RankingTypeGuildRaid:
			resetCounter = world.ResetCounter(cms.ResetContentGuildRaid)
		}
		err := ranking.GetGuildRank(rankingType, myRank, myClusterId, resetCounter)
		if err != nil {
			if !errors.Is(err, wredis.GErrNil) {
				rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
				return
			}
		}
	}

	yard.entry.MyRefreshTime = time.Now()

	out := &l2c.FSocialGuildGetRanking{
		PackNo: packet.PackNo,
		MyRank: toProtoGuildRank(myRank, yard.scoreShift),
	}

	topRanking := ranking.GetClusterGuildRanking(myClusterId, rankingType)
	if topRanking.RefreshTime != yard.entry.TopRefreshTime {
		out.TopTimeUs = cms.FI64Id(topRanking.RefreshTime.Unix())
		out.TopRanking = container.TransformSlice(topRanking.Top,
			func(v1 *wdb.FGuildRank) co.FGuildRank {
				return toProtoGuildRank(v1, yard.scoreShift)
			})
	} else {
		out.TopTimeUs = cms.FI64Id(cms.DateTimeZeroUs)
	}

	c.JSON(http.StatusOK, out)
}

func handleGuildGetMemberRanking(c *gin.Context) {
	packet := &c2l.FSocialGuildGetMemberRanking{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	packRow := cms.RankingPack[packet.PackNo]
	if packRow == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	rankingType := packRow.RankingType

	if rankingType != cms.RankingTypeGuildMemberReyja {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	guildId, scores := guild.NewGuildMemberScoreByUser(s.UserId())
	if guildId.IsInvalid() || guildId != packet.GuildId {
		rtutil.JsonSerr(c, serr.CodeGuildNotMember)
		return
	}

	resetCounter := world.ResetCounter(cms.ResetContentDgWeekly)
	if err := ranking.GetGuildMemberReyjaScore(guildId, resetCounter, scores); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	out := &l2c.FSocialGuildGetMemberRanking{
		GuildId: guildId,
		PackNo:  packet.PackNo,
		Scores:  scores,
	}

	c.JSON(http.StatusOK, out)
}

func handleGetGuildRaidUserRanking(c *gin.Context) {
	packet := &c2l.FSocialGetGuildRaidUserRanking{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	rtype := cms.RankingTypeGuildRaidUser

	yard := validateGetRanking(c, rtype)
	if yard == nil {
		return
	}

	guildId := guild.GetGuildIdByUser(yard.s.UserId())
	if guildId.IsInvalid() {
		rtutil.JsonSerr(c, serr.CodeGuildNotMember)
		return
	}

	myClusterId := yard.s.Store().Hero.RegServer.ClusterId
	resetCounter := world.ResetCounter(cms.ResetContentGuildRaid)

	myRank, err := ranking.GetClusterRank(yard.s.UserId(), myClusterId, rtype, resetCounter)
	if err != nil {
		if !errors.Is(err, wredis.GErrNil) {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}
		myRank = &wdb.FClusterRank{
			FBaseClusterRank: &wdb.FBaseClusterRank{
				Uint32Id: uint32(yard.s.UserId()),
			},
		}
	}

	packRow := cms.RankingPackRowsByType[rtype]
	cfgTopCount := int(packRow.MaxTopRankersCount)

	yard.entry.MyRefreshTime = time.Now()

	out := &l2c.FSocialGetGuildRaidUserRanking{
		PackNo: cms.GuildRaidUserRankingPackNo,
		MyRank: clusterRankToProtoPlayerRank(myRank),
	}

	clusterRanking := ranking.GetClusterRanking(myClusterId, rtype)
	top := clusterRanking.Top
	if len(top) > cfgTopCount {
		top = top[:cfgTopCount]
	}

	if clusterRanking.RefreshTime != yard.entry.TopRefreshTime {
		out.TopTimeUs = cms.FI64Id(clusterRanking.RefreshTime.Unix())
		out.TopRanking = container.TransformSlice(top, clusterRankToProtoPlayerRank)
	} else {
		out.TopTimeUs = cms.FI64Id(cms.DateTimeZeroUs)
	}

	c.JSON(http.StatusOK, out)
}

func toProtoGuildRank(v1 *wdb.FGuildRank, scoreDivisor int) co.FGuildRank {
	score := v1.Score
	if scoreDivisor > 1 {
		score = float64(int64(score) / int64(scoreDivisor))
	}

	return co.FGuildRank{
		GuildId:   v1.GuildId,
		ServerId:  v1.ServerId,
		Name:      v1.Name,
		EmblemNo:  v1.EmblemNo,
		Rank:      int32(v1.Rank),
		Score:     score,
		WinTimeUs: cms.FI64Id(v1.WinTime.Unix()),
	}
}

func clusterRankToProtoPlayerRank(v1 *wdb.FClusterRank) co.FPlayerRank {
	return co.FPlayerRank{
		UserId:    v1.UserId,
		Nickname:  v1.Nickname,
		Rank:      int32(v1.Rank),
		Score:     float64(v1.Score),
		WinTimeUs: cms.FI64Id(v1.WinTime.Unix()),
	}
}
*/
