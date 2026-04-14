package social

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/social/guild"
	"fs1/lobbyd/wredis"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

func handleGuildGetNotice(c *gin.Context) {
	packet := &c2l.FSocialGuildGetNotice{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	guildId := guild.GetGuildIdByUser(s.UserId())
	s.Store().User.UserGuild.GuildId = guildId

	if guildId.IsInvalid() || guildId != packet.GuildId {
		rtutil.JsonSerr(c, serr.CodeGuildNotMember)
		return
	}

	// resp
	out := &l2c.FSocialGuildGetNotice{
		Notice: wredis.GuildGetNotice(packet.GuildId),
	}

	c.JSON(http.StatusOK, out)
}
*/
