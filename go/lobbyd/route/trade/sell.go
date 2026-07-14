package trade

import (
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/social/server"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/wfleet"
	"fs1/lobbyd/world/witem"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalTradeBackend.cs#SellAsync — change both sides
// SERVER-PARITY (INTENTIONAL DIVERGENCE): localbackend LocalTradeBackend.SellAsync drops this
// handler's RoughPortDistance > FLEET_PORT_ENTER_MAX_TILES (>4.0) dock-distance clause and uses the
// strict client FleetDockStatus instead — an accepted single-player relaxation within the cheat ceiling.
//
// handleSell serves POST /secure/trade/sell — the structural INVERSE of handleBuy:
// a single-transaction sale that decrements goods from the player's FirstFleet
// cargo and credits the gold proceeds to the vault. It follows the same canonical
// write-API flow (parse → validate → build diffs → ONE-tx save → mirror memory →
// respond) and reuses every buy gate; only the cargo algebra (decrement, not merge)
// and the gold sign (credit, not debit) diverge.
//
// Validation order is deterministic and every gate returns its OWN specific code
// while mutating NO state (all DB/memory writes happen only after every gate
// passes):
//
//  1. param        — count <= 0 → CodeInvalidParam
//  2. store        — ValidateStoreComplete
//  3. cms lookups  — unknown port / goods → CodeInvalidParam
//  4. fleet        — FirstFleet nil → CodeInvalidState
//  5. moving/dist  — fleet not docked at the port → CodePortTooFar
//  6. market       — goods not tradable → CodeInvalidParam (sell is NOT port-restricted)
//  7. cargo        — fleet lacks the goods/count to sell → CodeTradeNoCargo (toast)
//  8. price        — req.totalPrice != server total → CodeTradePriceChanged
//
// CRITICAL: the sold goods leave fleet.Cargo ONLY (never the items RDB), and the
// gold credit is an item diff against the vault. Both commit in the SAME
// wdb.SaveTradeCargo transaction (shared with buy — gold sign lives in the caller-
// built itemDiff), then memory is mirrored. AverageCost on a partially-sold slot is
// PRESERVED (genv.DecrementCargo never reblends) so future profit/cost-basis logic
// keeps the true acquisition basis; a fully-sold slot is dropped entirely.
func handleSell(c *gin.Context) {
	packet := &c2l.FTradeSell{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}
	if packet.Count <= 0 {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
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
	goods, ok := cms.Goods[packet.GoodsNo]
	if !ok {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	// FirstFleet is the only trading fleet this pass; nil means the user's fleet
	// store is unseeded (an invalid state the client must recover from).
	fleet := wfleet.FirstFleet(s.Store())
	if fleet == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidState)
		return
	}

	// A moving fleet is not docked — reject outright (you can only trade while
	// docked). Mirrors handleBuy exactly: "stationary" == pos == target OR
	// MoveStartTime zero; /fleet/arrive snaps pos = target without clearing
	// MoveStartTime, so the pos == target arm marks a just-arrived (docked) fleet.
	isMoving := !fleet.MoveStartTime.IsZero() &&
		(fleet.PosX != fleet.TargetPosX || fleet.PosY != fleet.TargetPosY)
	if isMoving {
		rtutil.JsonSerr(c, serr.CodePortTooFar)
		return
	}

	// entry distance — same strict-`>` predicate as handleBuy so the boundary
	// behaviour is identical between buy and sell.
	if wfleet.RoughPortDistance(fleet, port) > wfleet.FLEET_PORT_ENTER_MAX_TILES {
		rtutil.JsonSerr(c, serr.CodePortTooFar)
		return
	}

	// market — the goods must be tradable, but selling is deliberately NOT
	// port-restricted: a fleet may sell ANY tradable cargo at ANY port it is docked
	// at, regardless of whether this port's market buys that goods. (Buy stays
	// port-restricted — handleBuy gates on cms.MarketByPortItem membership — because
	// you can only purchase what a port stocks; selling has no such constraint. The
	// sell-side home-port buyback is applied inside the seam, not gated here.) `port`
	// is still resolved above for the distance gate.
	if !goods.IsTradable {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	// cargo — the first fleet must actually hold `count` of this goods' backing
	// item to sell. Cargo holds at most one slot per ItemNo (MergeCargo dedups), so
	// CargoAmountByNo is a single-slot lookup, not a sum. Absent or short → a
	// SPECIFIC toast (NOT CodeInvalidState): a routine, recoverable mis-tap the
	// player can act on, so the game keeps running (GO_RULE error convention).
	if genv.CargoAmountByNo(fleet.Cargo, goods.ItemNo) < int64(packet.Count) {
		rtutil.JsonSerr(c, serr.CodeTradeNoCargo)
		return
	}

	// price — the server's TAX-INCLUDED TOTAL for `count` is authoritative; a drifted
	// client total is rejected so the client re-fetches and re-shows ("가격이 변경되었습니다").
	// serverTotal is ALREADY the total (count INSIDE the pre-tax floor, buyback when
	// home, customs tax applied once on the total — see genv.GetSellTotal), so it is
	// credited below AS-IS, never × count again. The request context `c` threads the
	// request-scoped ctx into the Redis read.
	serverTotal := genv.TradeWorldStore.GetSellTotal(c, s.ServerId(), port.No, packet.GoodsNo, packet.Count)
	if packet.TotalPrice != serverTotal {
		rtutil.JsonSerr(c, serr.CodeTradePriceChanged)
		return
	}

	// gold — credit serverTotal (the full tax-included total for `count`, NOT × count)
	// to the vault gold stack via an item diff. A player holding sellable cargo always
	// has a gold vault stack (handleBuy requires one to spend gold, and the row persists
	// after the spend), so a nil here is an unseeded-inventory invalid state, not a
	// routine rejection.
	goldStack := witem.GetStackable(s.Store().Inven, cms.ItemNoGold)
	if goldStack == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidState)
		return
	}
	// TODO trade: 이익만큼 경험치 지급 (AverageCost 대비 판매가 차익을 EXP 로 환산 — 시세/원가 확정 후)
	goldCredit := int(serverTotal)
	itemDiff := genv.NewItemDiff()
	witem.AddStackItemToDiff(s, goldStack, goldCredit, itemDiff)
	if err := witem.ValidateDiff(c, s, itemDiff); err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}

	// Build the post-sale cargo off a COPY of the current cargo (no mutation until
	// the tx commits). DecrementCargo preserves AverageCost on the remaining units
	// and drops a slot reduced to exactly 0. The `ok` is defensive — the cargo gate
	// above already guarantees sufficiency — but a false here means "nothing was
	// removed", so we must NOT credit gold for a no-op sale.
	newCargo, ok := genv.DecrementCargo(fleet.Cargo, goods.ItemNo, int64(packet.Count))
	if !ok {
		rtutil.JsonSerr(c, serr.CodeTradeNoCargo)
		return
	}

	// trackDiff is built for response symmetry with buy but intentionally NOT
	// accumulated: a cargo sale does not credit the inventory GetItem hook. It stays
	// HasChange()==false, so it is omitted from the wire and saveTrackDiffBatch
	// no-ops.
	trackDiff := genv.NewTrackDiff()

	// Single transaction: vault gold credit + fleet cargo (+ no-op trackDiff) commit
	// together via the shared trade TX, so gold and cargo can never diverge.
	if err := wdb.SaveTradeCargo(s.UserId(), fleet.Idx, newCargo, itemDiff, trackDiff); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeFleetSaveFailed, err)
		return
	}

	// Mirror memory after the commit (GO_RULE — never skip; the next API in this
	// session builds against this state).
	witem.ApplyToInventory(s, itemDiff)
	fleet.Cargo = newCargo

	// Move the (port, goods) 시세 DOWN by this sale's volume (거래량 즉시 반영, phase 4), AFTER the
	// commit + BEST-EFFORT (mirror of buy.go's post-commit ApplyImpact): a 시세-write failure only
	// skips the price move, never a gold/cargo inconsistency. side -1 = sell lowers the 시세. Sell
	// keeps no `percent` local (no AverageCost reblend), so read the current percent fresh for the
	// edge-damp room; the live server CCU comes from server.GetCcu. The atomic Lua read-add-clamp
	// makes lobbyd a race-safe second writer alongside the realmd mean-reversion cron.
	// computePortGoods below reads the percent FRESH, so the response carries the moved 시세.
	sellPercent := genv.TradeWorldStore.GetPercent(c, s.ServerId(), port.No, packet.GoodsNo)
	if _, err := genv.TradeWorldStore.ApplyImpact(c, s.ServerId(), port, goods, packet.Count, -1, sellPercent, int32(server.GetCcu(s.ServerId()))); err != nil {
		zapper.Error("TradeSell ApplyImpact failed",
			"UserId", s.NumUserId(),
			"PortNo", int(port.No),
			"GoodsNo", int(packet.GoodsNo),
			"Count", int(packet.Count),
			"Err", err.Error())
	}

	// port_no + goods mirror handlePortStatus/handleBuy so the client keys the
	// port's 시세 list off this sell response too. Sample the clock ONCE for both the fleet
	// ETA and the buyableCount restock-window check (consistent with buy.go/port_status.go's
	// single-read practice; sell has no stock gate so no same-window invariant, but one read
	// avoids any drift between the two).
	now := nowFn()
	out := &l2c.FTradeSell{
		PortNo:      packet.PortNo,
		Fleet:       wfleet.ToProtoFleet(fleet, s.Store().Fleet.Ships, now),
		ItemDiff:    witem.ItemDiffToProtoItems(s, itemDiff),
		Goods:       computePortGoods(c, s.ServerId(), s.UserId(), port.No, fleet.Cargo, now.Unix()),
		TaxPermille: genv.TradeWorldStore.GetTaxPermille(c, s.ServerId(), port.No),
	}
	if trackDiff.HasChange() {
		out.TrackDiff = genv.ToProtoTrackDiff(trackDiff)
	}
	c.JSON(http.StatusOK, out)
}
