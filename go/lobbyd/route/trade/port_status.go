package trade

import (
	"context"
	"fs1/cms"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/world/wfleet"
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
// goods set from the port's Market rows and reads buy/sell prices + percent
// through the genv.TradeWorldStore seam (Redis-backed 시세 percent, default 100).
//
// Goods resolution walks the CMS link chain: each Market row for the port carries
// an item_no, and one item_no maps to MULTIPLE goods rows (1:N), so we walk
// marketRow.ItemNoRow.GoodsNoRows and emit one port_goods per TRADABLE goods row.
// Membership comes from cms.MarketByPortItem (CmsEx ex-map, no raw scan).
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

	if _, ok := cms.Port[packet.PortNo]; !ok {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	// Include the first fleet's cargo goods in the 시세 list (nil-safe — an unseeded
	// fleet just yields the market goods) so the client can price a SELL of a goods
	// this port does not stock (selling is not port-restricted).
	var cargo []genv.FFleetCargo
	if fleet := wfleet.FirstFleet(s.Store()); fleet != nil {
		cargo = fleet.Cargo
	}

	c.JSON(http.StatusOK, &l2c.FTradePortStatus{
		PortNo:      packet.PortNo,
		Goods:       computePortGoods(c, s.ServerId(), s.UserId(), packet.PortNo, cargo, nowFn().Unix()),
		TaxPermille: genv.TradeWorldStore.GetTaxPermille(c, s.ServerId(), packet.PortNo),
	})
}

// computePortGoods builds the 시세 list for one port — the single source of truth
// shared by handlePortStatus, handleBuy, and handleSell so all three return an
// IDENTICAL goods set for the same (port, cargo) (the client keys port_goods off the
// response, so they must agree).
//
// The list is the UNION (deduped by goods_no) of two sources:
//   (a) the port's MARKET goods — 1:N fan-out: for each of the port's Market rows we
//       walk marketRow.ItemNoRow.GoodsNoRows and emit ONE entry per TRADABLE goods
//       (a market item with multiple tradable goods produces multiple entries).
//       Membership is read from cms.MarketByPortItem (CmsEx ex-map, no raw scan).
//   (b) the player's first-fleet CARGO goods — each cargo slot is keyed by ItemNo
//       (item→goods is 1:N), so we fan out the item's tradable goods. This is what
//       lets the client price a SELL of a goods NOT in this port's market (selling is
//       not port-restricted): the client gets the goods' real 시세 from the response
//       instead of assuming the default — so there is NO percent=100 assumption and a
//       future 시세 mean reversion may move a non-market goods' 시세 freely. (UWO parity: UWO's
//       town status sends both the town's wares and the fleet's cargo 시세.)
//
// RAW INPUTS ONLY (locked design — trade-price-transport-redesign.md): the server no
// longer sends computed prices. It emits the 시세 Percent (the per-(port,goods) raw
// input) and the CLIENT computes the buy/sell prices from CMS + Percent + the
// per-port TaxPermille (set on the enclosing response, not per goods). `ctx` is the
// request-scoped context threaded into the Redis reads; `userId` keys the per-user
// buyableCount (구매 가능 수량); `cargo` is the first fleet's cargo (nil-safe); `nowUnix` is
// the request clock for the buyableCount restock-window check. BuyableCount is the per-user
// remaining buy allowance this restock window (phase 3) — stock − bought, or 0 when
// BaseBuyableAmount is 0 (SOLD OUT — not buyable) or for a goods not stocked here (a
// cargo-only sell goods). A port with no tradable goods and an empty cargo yields an empty
// slice.
func computePortGoods(ctx context.Context, serverId cms.FServerId, userId cms.FUserId, portNo cms.FPortNo, cargo []genv.FFleetCargo, nowUnix int64) []co.FPortGoods {
	goods := make([]co.FPortGoods, 0)
	seen := make(map[cms.FGoodsNo]bool)
	// Load the buyableCount inputs (the port's commerce level + the user's bought tally) ONCE
	// — both are port-constant, so reading them per goods would issue 3 redundant Redis reads
	// per goods. BuyableCountAt then computes each goods' remaining in memory. (Percent stays
	// per-goods — it is genuinely per-(port,goods).)
	buyableSnap := genv.TradeWorldStore.LoadBuyableSnapshot(ctx, serverId, userId, portNo)
	// Load this port's active 교역 이벤트(phase 5) ONCE (one HGETALL) and surface each goods' event
	// type on the wire so the client can show a per-goods indicator. The client does NOT recompute
	// price from it — the moved Percent already reflects the event band; EventType is display-only.
	events := genv.TradeWorldStore.GetPortEvents(ctx, serverId, portNo)
	add := func(goodsRow *cms.FGoodsRow) {
		if goodsRow == nil || !goodsRow.IsTradable || seen[goodsRow.No] {
			return
		}
		seen[goodsRow.No] = true
		goods = append(goods, co.FPortGoods{
			GoodsNo:      goodsRow.No,
			Percent:      genv.TradeWorldStore.GetPercent(ctx, serverId, portNo, goodsRow.No),
			// events[goodsRow.No] (absent ⇒ None) feeds BOTH the wire EventType AND the buyableCount
			// stock modifier (품귀↓ / 과잉↑) — already loaded once via GetPortEvents, so no extra read.
			BuyableCount: genv.TradeWorldStore.BuyableCountAt(buyableSnap, portNo, goodsRow.No, nowUnix, events[goodsRow.No]),
			EventType:    events[goodsRow.No], // absent ⇒ TradeEventTypeNone(0) = no event
		})
	}

	// (a) the port's MARKET goods (buyable here).
	for _, marketRow := range cms.MarketByPortItem[portNo] {
		if marketRow == nil || marketRow.ItemNoRow == nil {
			continue
		}
		for _, goodsRow := range marketRow.ItemNoRow.GoodsNoRows {
			add(goodsRow)
		}
	}

	// (b) the player's first-fleet CARGO goods (sellable here even if not in the
	// market), deduped against (a) via `seen`.
	for _, slot := range cargo {
		item, ok := cms.Item[slot.ItemNo]
		if !ok || item == nil {
			continue
		}
		for _, goodsRow := range item.GoodsNoRows {
			add(goodsRow)
		}
	}
	return goods
}
