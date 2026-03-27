package social

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fs1/cms"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/social/guild"
	"fs1/lobbyd/social/ranking"
	"fs1/lobbyd/world/wunlock"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

func handleGuildJoin(c *gin.Context) {
	packet := &c2l.FSocialGuildJoin{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	if !wunlock.IsGuildUnlocked(s.Store()) {
		rtutil.JsonSerr(c, serr.CodeUnlockFirst)
		return
	}

	guildToJoin, err := guild.Join(s.Store().Hero.RegServer.ServerId, packet.GuildId, s.UserId())
	if err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}

	if guildToJoin.JoinPolicy == cms.GuildJoinPolicyAuto {
		s.Store().Hero.UserGuild.GuildId = guildToJoin.GuildId
		joinGuildChannel(s.UserId(), packet.GuildId)
		guild.AddGuildRaidUser(packet.GuildId, s.UserId())
		ranking.UpdateArenaUserGuild(guild.NewRankUserGuildWithProto(s.UserId(), &guildToJoin))
	}

	// resp
	out := &l2c.FSocialGuildJoin{
		Guild: guildToJoin,
	}

	c.JSON(http.StatusOK, out)
}
*/
