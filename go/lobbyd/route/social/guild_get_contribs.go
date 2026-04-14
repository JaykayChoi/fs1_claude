package social

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fs1/cms"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/social/guild"
	"fs1/lobbyd/world"
	"fs1/lobbyd/wredis"
	"fs1/proto/c2l"
	"fs1/proto/co"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

func handleGuildGetContribs(c *gin.Context) {
	packet := &c2l.FSocialGuildGetContribs{}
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

	total, weekly, err := wredis.GetGuildContribs(packet.GuildId,
		world.ResetCounter(cms.ResetContentGuildContribWeekly))
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	// resp
	contribs := make([]co.FGuildMemberContrib, 0, len(total))
	for userId, totalContrib := range total {
		weeklyContrib, ok := weekly[userId]
		if !ok {
			weeklyContrib = 0
		}
		contribs = append(contribs, co.FGuildMemberContrib{
			UserId: userId,
			Total:  int32(totalContrib),
			Weekly: int32(weeklyContrib),
		})
	}

	out := &l2c.FSocialGuildGetContribs{
		Contribs: contribs,
	}

	c.JSON(http.StatusOK, out)
}
*/
