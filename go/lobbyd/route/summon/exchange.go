package summon

/*
import (
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/world"
	"fs1/lobbyd/world/witem"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

func handleWasExchange(c *gin.Context) {
	packet := &c2l.FSummonWasExchange{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := validateExchangePacket(c, packet)
	if s == nil {
		return
	}

	rtutil.Log(c, zapper.Int("BtnNo", int(packet.BtnNo)),
		zapper.Int("FromItemNo", int(packet.From.No)),
		zapper.Int("FromItemAmount", int(packet.From.Amount)),
		zapper.Int("ToItemNo", int(packet.To.No)),
		zapper.Int("ToItemAmount", int(packet.To.Amount)))

	itemDiff := genv.NewItemDiff()

	if !world.ExchangeStackItemWithNo(c, s, packet.From.No, int(packet.From.Amount),
		packet.To.No, int(packet.To.Amount), itemDiff) {
		return
	}

	out := l2c.FSummonWasExchange{
		No:       packet.No,
		BtnNo:    packet.BtnNo,
		ItemDiff: witem.ItemDiffToProtoItems(s, itemDiff),
	}

	c.JSON(http.StatusOK, out)
}

func validateExchangePacket(c *gin.Context, packet *c2l.FSummonWasExchange) *session.FSession {
	vYard := validateWasPacket(c, packet.No, packet.BtnNo, int(packet.ResetCounter))
	if vYard == nil {
		return nil
	}

	if !validateExchangeCost(vYard.costRow, packet) {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return nil
	}

	return vYard.s
}

func validateExchangeCost(costRow *cms.FSummonCostRow, packet *c2l.FSummonWasExchange) bool {
	if costRow.Amount == 0 || costRow.Amount2 == 0 || costRow.ExchangeRate == 0 {
		return false
	}

	if packet.From.No != costRow.Item2No {
		return false
	}

	if packet.To.No != costRow.ItemNo {
		return false
	}

	if packet.From.Amount <= 0 || packet.From.Amount%cms.FI64Id(costRow.ExchangeRate) != 0 {
		return false
	}

	if packet.To.Amount != packet.From.Amount/cms.FI64Id(costRow.ExchangeRate) {
		return false
	}

	return true
}
*/
