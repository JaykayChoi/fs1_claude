package social

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fs1/cms"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/social/guild"
	"fs1/lobbyd/social/ranking"
	"fs1/lobbyd/world"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

func handleGuildKick(c *gin.Context) {
	packet := &c2l.FSocialGuildKick{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	guildId, err := guild.Kick(packet.GuildId, s.UserId(), packet.UserId,
		world.ResetCounter(cms.ResetContentGuildContribWeekly))
	if err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}

	leaveGuildChannel(packet.UserId, packet.GuildId)
	guild.RemoveGuildRaidUser(packet.GuildId, packet.UserId)
	ranking.UpdateArenaUserGuild(guild.NewRankUserEmptyGuild(packet.UserId))

	if s.UserId() == packet.UserId {
		s.Store().Hero.UserGuild.GuildId = cms.GuildIdInvalid
	} else {
		s.Store().Hero.UserGuild.GuildId = guildId
	}

	// resp
	out := &l2c.FSocialGuildKick{
		UserId: packet.UserId,
	}

	c.JSON(http.StatusOK, out)
}
*/
