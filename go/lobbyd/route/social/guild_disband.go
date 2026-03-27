package social

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/social/guild"
	"fs1/lobbyd/social/ranking"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

func handleGuildDisband(c *gin.Context) {
	packet := &c2l.FSocialGuildDisband{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	if err := guild.Disband(packet.GuildId, s.UserId()); err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}

	// 실패시 로그만 추가
	if err := guild.DeleteGuildRaidStatus(packet.GuildId); err != nil {
		rtutil.Log(c, zapper.Int("guildId", int(packet.GuildId)))
	}

	leaveGuildChannel(s.UserId(), s.Store().Hero.UserGuild.GuildId)
	guild.RemoveGuildRaidUser(s.Store().Hero.UserGuild.GuildId, s.UserId())

	s.Store().Hero.UserGuild.GuildId = cms.GuildIdInvalid

	ranking.UpdateArenaUserGuild(guild.NewRankUserEmptyGuild(s.UserId()))

	// resp
	out := &l2c.FSocialGuildDisband{}

	c.JSON(http.StatusOK, out)
}
*/
