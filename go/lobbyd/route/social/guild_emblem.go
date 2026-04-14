package social

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fs1/cms"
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

func handleGuildChangeEmblem(c *gin.Context) {
	packet := &c2l.FSocialGuildChangeEmblem{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	emblemRow := cms.GuildEmblem[packet.EmblemNo]
	if emblemRow == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidParamIgnored)
		return
	}

	// 길드 생성
	protoGuild, err := guild.ChangeEmblem(packet.GuildId, s.UserId(), packet.EmblemNo)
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
	out := &l2c.FSocialGuildChangeEmblem{
		EmblemNo: packet.EmblemNo,
	}

	c.JSON(http.StatusOK, out)
}
*/
