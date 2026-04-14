package social

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fs1/cms"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/witem"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

func handleGuildBulkGetCashback(c *gin.Context) {
	packet := &c2l.FSocialGuildBulkGetCashback{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	if !gconf.IsToggleContentOn(cms.ToggleContentGuildBulk) {
		rtutil.JsonSerr(c, serr.CodeUnavailable)
		return
	}

	amt := s.Store().User.UserGuild.GuildBulkCashback
	if amt <= 0 {
		rtutil.JsonSerr(c, serr.CodeNoRewardToGet)
		return
	}

	// build changes
	itemDiff := genv.NewItemDiff()

	witem.IncItemGroupToDiff(s, &genv.FItem{
		Row:    cms.Item[cms.ItemNoCrystal],
		Amount: int(amt),
	}, itemDiff)

	if err := witem.ValidateDiff(c, s, itemDiff); err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}

	// update db
	if err := wdb.SaveGuildCashback(s.UserId(), itemDiff); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	// update memory
	witem.ApplyToInventory(s, itemDiff)
	s.Store().User.UserGuild.GuildBulkCashback = 0

	// resp
	out := &l2c.FSocialGuildBulkGetCashback{
		ItemDiff: witem.ItemDiffToProtoItems(s, itemDiff),
	}

	c.JSON(http.StatusOK, out)
}
*/
