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

func handleGuildChangeNotice(c *gin.Context) {
	packet := &c2l.FSocialGuildChangeNotice{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	// 길드 매니저가 요청한 것이 맞는지 확인
	if !guild.IsGuildManager(packet.GuildId, s.UserId()) {
		rtutil.JsonSerr(c, serr.CodeGuildNotMaster)
		return
	}

	if err := wredis.UpdateGuildNotice(packet.GuildId, packet.Notice); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	s.Store().User.UserGuild.GuildId = packet.GuildId

	// resp
	out := &l2c.FSocialGuildChangeNotice{
		Notice: packet.Notice,
	}

	c.JSON(http.StatusOK, out)
}
*/
