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

func handleGuildReject(c *gin.Context) {
	packet := &c2l.FSocialGuildReject{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	guildId, err := guild.Reject(packet.GuildId, s.UserId(), packet.UserId)
	if err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}

	// 레디스에서 신청자 제거는 실패해도 큰 상관 없음
	if err := wredis.RemoveGuildApplicant(packet.GuildId, packet.UserId); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
	}

	s.Store().User.UserGuild.GuildId = guildId

	// resp
	out := &l2c.FSocialGuildReject{
		UserId: packet.UserId,
	}

	c.JSON(http.StatusOK, out)
}
*/
