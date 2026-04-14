package social

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"errors"
	"fs1/cms"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/social/guild"
	"fs1/lobbyd/social/ranking"
	"fs1/lobbyd/subsys/notifier"
	"fs1/lobbyd/world"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

func handleGuildRename(c *gin.Context) {
	packet := &c2l.FSocialGuildRename{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	if !world.IsValidName(packet.Name) {
		rtutil.JsonSerr(c, serr.CodeInvalidName)
		return
	}

	// 길드 이름이 금지된 이름인지 확인
	if gconf.IsPushdEnabled {
		err := notifier.CheckForbiddenName(packet.Name)
		if errors.Is(err, notifier.GErrForbiddenName) {
			rtutil.JsonSerr(c, serr.CodeNicknameForbidden)
			return
		}
	}

	// 길드 생성
	protoGuild, err := guild.Rename(packet.GuildId, s.UserId(), packet.Name)
	if err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}

	s.Store().User.UserGuild.GuildId = protoGuild.GuildId

	userGuild := guild.NewRankUserGuildWithProto(cms.UserIdInvalid, &protoGuild)
	for _, member := range protoGuild.Members {
		userGuild.UserId = member.UserId
		ranking.UpdateArenaUserGuild(userGuild)
	}

	// resp
	out := &l2c.FSocialGuildRename{
		Name: packet.Name,
	}

	c.JSON(http.StatusOK, out)
}
*/
