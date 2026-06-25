package trade

import (
	"fs1/cms"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/proto/c2l"
	"fs1/proto/co"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalTradeBackend.cs#GetPortStatusAsync — change both sides
// handlePortStatus serves POST /secure/trade/port_status — a READ-ONLY 시세 list
// for one port. It performs no DB write and no memory mutation; it derives the
// goods set straight from CMS and reads price/percent/buyableCount through the
// genv.TradeStore seam (so the placeholder values become a one-line swap).
//
// Goods resolution walks the existing CMS link chain — port.MarketItemNos are
// item_no values, and one item_no maps to MULTIPLE goods rows (1:N), so we walk
// port.MarketItemNosRows[].GoodsNoRows and emit one port_goods per TRADABLE goods
// row. No new ex-map and no raw CMS array scan (the chain already exists), which
// satisfies the CmsEx no-raw-scan rule directly.
//
// Empty market (port sells nothing tradable) → empty goods list, HTTP 200 — not
// an error. Unknown port_no → CodeInvalidParam.
func handlePortStatus(c *gin.Context) {
	packet := &c2l.FTradePortStatus{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	port, ok := cms.Port[packet.PortNo]
	if !ok {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	c.JSON(http.StatusOK, &l2c.FTradePortStatus{
		PortNo: packet.PortNo,
		Goods:  computePortGoods(s, port),
	})
}

// computePortGoods builds the 시세 list for one port — the single source of truth
// shared by handlePortStatus, handleBuy, and handleSell so all three return an
// IDENTICAL goods set for the same port (the client keys port_goods off the
// response, so they must agree).
//
// It walks the existing CMS link chain — port.MarketItemNos are item_no values,
// and one item_no maps to MULTIPLE goods rows (1:N), so we walk
// port.MarketItemNosRows[].GoodsNoRows and emit one port_goods per TRADABLE goods
// row. No new ex-map and no raw CMS array scan (the chain already exists), which
// satisfies the CmsEx no-raw-scan rule directly. Price/percent/buyableCount read
// through the genv.TradeStore seam (placeholder values today; a one-line swap when
// dynamic pricing lands). A port with no tradable goods yields an empty slice.
func computePortGoods(s *session.FSession, port *cms.FPortRow) []co.FPortGoods {
	goods := make([]co.FPortGoods, 0)
	for _, itemRow := range port.MarketItemNosRows {
		if itemRow == nil {
			continue
		}
		for _, goodsRow := range itemRow.GoodsNoRows {
			if goodsRow == nil || !goodsRow.IsTradable {
				continue
			}
			goods = append(goods, co.FPortGoods{
				GoodsNo:      goodsRow.No,
				Price:        genv.TradeStore.GetPrice(goodsRow.No),
				Percent:      genv.TradeStore.GetPercent(goodsRow.No),
				BuyableCount: genv.TradeStore.GetBuyableCount(s.UserId(), goodsRow.No),
			})
		}
	}
	return goods
}
