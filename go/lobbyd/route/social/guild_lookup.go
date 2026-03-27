package social

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fs1/cms"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/social/guild"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

func handleLookupGuild(c *gin.Context) {
	s := session.Default(c)
	if !s.IsAuthorized() {
		c.AbortWithStatus(http.StatusUnauthorized)
		return
	}

	packet := &c2l.FSocialLookupGuild{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	foundGuild := guild.GetProtoGuild(cms.ServerIdInvalid, packet.GuildId)
	if foundGuild.GuildId.IsInvalid() {
		rtutil.JsonSerr(c, serr.CodeGuildNotFound)
		return
	}

	// resp
	out := &l2c.FSocialLookupGuild{
		Guild: foundGuild,
	}

	c.JSON(http.StatusOK, out)
}
*/
