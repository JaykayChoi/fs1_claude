package pvp_arena

import (
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/world/witem"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

func handleLose(c *gin.Context) {
	packet := &c2l.FPvpArenaLose{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	yard := handleCombat(c, packet.ArenaPackNo, packet.UserId, false)
	if yard == nil {
		return
	}

	logArenaCombat(c, yard)

	out := &l2c.FPvpArenaLose{
		ArenaPackNo:  packet.ArenaPackNo,
		UserId:       packet.UserId,
		MyScoreDiff:  yard.MyArenaRecord().MyScoreDiff,
		OppScoreDiff: yard.OppArenaRecord().MyScoreDiff,
	}

	if yard.ItemDiff() != nil {
		out.ItemStatus = witem.DiffToProtoStatus(
			yard.Session(), yard.ItemDiff(), yard.Session().Store().Inven,
		)
	}

	c.JSON(http.StatusOK, out)
}
