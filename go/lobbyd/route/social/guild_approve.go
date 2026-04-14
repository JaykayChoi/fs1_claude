package social

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/social/guild"
	"fs1/lobbyd/social/lookup"
	"fs1/lobbyd/social/ranking"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

func handleGuildApprove(c *gin.Context) {
	packet := &c2l.FSocialGuildApprove{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	userGuild, err := guild.Approve(packet.GuildId, s.UserId(), packet.UserId)
	if err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}

	s.Store().User.UserGuild.GuildId = userGuild.GuildId

	joinGuildChannel(packet.UserId, packet.GuildId)
	guild.AddGuildRaidUser(packet.GuildId, packet.UserId)

	ranking.UpdateArenaUserGuild(userGuild)

	// resp
	out := &l2c.FSocialGuildApprove{}
	lookup.GetGuildMember(packet.UserId, &out.Member)

	c.JSON(http.StatusOK, out)
}
*/
