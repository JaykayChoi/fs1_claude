package player

/*
import (
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/social/guild"
	"fs1/lobbyd/subsys/notifier"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

func handleRegisterChat(c *gin.Context) {
	packet := &c2l.FRegisterChat{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)

	if len(s.Store().UserProfile.Name) == 0 {
		rtutil.JsonSerr(c, serr.CodeInvalidNickname)
		return
	}

	guildId := guild.GetGuildIdByUser(s.UserId())
	s.Store().Hero.UserGuild.GuildId = guildId

	if gconf.IsPushdEnabled {
		if err := notifier.RegisterUser(s.UserId(), s.Nickname(), s.ChatProfileImageNo(), s.NumId(),
			&s.Store().Hero.RegServer, guildId); err != nil {
			rtutil.JsonSerrWithError(c, serr.CodePushdError, err)
			return
		}
	}

	out := &l2c.FRegisterChat{}

	c.JSON(http.StatusOK, out)
}
*/
