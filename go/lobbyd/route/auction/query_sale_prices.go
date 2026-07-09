package auction

import (
	"fs1/cms"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/world/wauction"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

// handleQuerySalePrices implements POST /auction/querySalePrices: the trailing
// wauction.SalePricesChartMaxDisplayDays(+today) window of PER-UNIT transaction price stats
// for one product — daily-average series plus overall min/avg/max (uwo
// AUCTION_QUERY_SALE_PRICES). Read-only and boardless like queryProducts: it feeds the buy
// popup and the sell panel's 시세 box, both reachable without a seller board.
//
// The category is validated as an enum only — the goods-only LISTABLE gate is deliberately
// NOT applied here: stats for any valid category are harmless reads, and the gate may widen
// later without touching this route.
//
// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalAuctionBackend.cs#QuerySalePricesAsync — change both sides
func handleQuerySalePrices(c *gin.Context) {
	packet := &c2l.FAuctionQuerySalePrices{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	if !cms.IsValidAuctionCategory(int32(packet.Category)) || cms.Item[packet.ProductNo] == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	stats, err := wauction.QuerySalePrices(c, s.ServerId(), packet.Category, packet.ProductNo, nowFn())
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeAuctionLoadFailed, err)
		return
	}

	out := &l2c.FAuctionQuerySalePrices{
		DailyAvgs: make([]cms.FI64Id, 0, len(stats.DailyAvgs)),
		Min:       cms.FI64Id(stats.Min),
		Avg:       cms.FI64Id(stats.Avg),
		Max:       cms.FI64Id(stats.Max),
		Count:     stats.Count,
	}
	for _, avg := range stats.DailyAvgs {
		out.DailyAvgs = append(out.DailyAvgs, cms.FI64Id(avg))
	}
	c.JSON(http.StatusOK, out)
}
