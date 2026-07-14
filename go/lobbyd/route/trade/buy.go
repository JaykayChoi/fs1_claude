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
	"time"

	"github.com/gin-gonic/gin"
)

// nowFn is the trade package's clock seam, mirroring route/fleet.nowFn. The buy
// response embeds a proto fleet (wfleet.ToProtoFleet needs a `now` to compute the
// fleet's expected position / eta), so tests override this to get deterministic
// fleet snapshots. Production uses time.Now.
var nowFn = time.Now

// SetNowFn replaces the clock source. Only for tests — call RestoreNowFn in a
// defer immediately after SetNowFn.
func SetNowFn(fn func() time.Time) { nowFn = fn }

// RestoreNowFn resets the clock to the real time.Now.
func RestoreNowFn() { nowFn = time.Now }

// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalTradeBackend.cs#BuyAsync — change both sides
// SERVER-PARITY (INTENTIONAL DIVERGENCE): localbackend LocalTradeBackend.BuyAsync drops this
// handler's IsFleetDockedAtPort RoughPortDistance <= 4.0 dock-distance clause and uses the strict
// client FleetDockStatus instead — an accepted single-player relaxation within the cheat ceiling.
//
// handleBuy serves POST /secure/trade/buy — a single-transaction purchase that
// debits gold from the vault and credits the bought goods to the player's
// FirstFleet cargo. It follows the canonical write-API flow (mirror of
// route/facility/buy.go): parse → validate → build diffs → ONE-tx save → mirror
// memory → respond.
//
// Validation order is deterministic and every gate returns its OWN specific code
// while mutating NO state (all DB/memory writes happen only after every gate
// passes):
//
//  1. param        — count <= 0 → CodeInvalidParam
//  2. store        — ValidateStoreComplete
//  3. cms lookups  — unknown port / goods → CodeInvalidParam
//  4. fleet        — FirstFleet nil → CodeInvalidState
//  5. distance 3.1 — fleet too far from port → CodePortTooFar
//  6. market 3.2   — goods not sold here / not tradable → CodeInvalidParam
//  7. count 3.3    — buyable-count check: req.count exceeds the per-user restock-window
//                    remaining → CodeTradeNotEnoughStock
//  8. price 3.4    — req.totalPrice != server total → CodeTradePriceChanged
//  9. capacity 3.5 — fleet cargo would overflow → CodeFleetCargoFull
//  10. gold        — insufficient gold → CodeInsufficientItem
//
// CRITICAL: the bought goods go into fleet.Cargo ONLY — never the items RDB /
// itemstore. The gold debit is an item diff against the vault; the cargo credit
// is a JSON column on the fleets row. Both commit in the SAME wdb.SaveTradeCargo
// transaction (GO_RULE single-transaction discipline), then memory is mirrored.
func handleBuy(c *gin.Context) {
	packet := &c2l.FTradeBuy{}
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

	// Single dock gate (stationary + within enter distance), shared with the
	// ArrivePort tracking type via wfleet.IsFleetDockedAtPort. A mid-voyage fleet is
	// not docked: the distance check reads the fleet's stored leg-START position,
	// which equals the live dock position ONLY when stationary — so a moving fleet
	// whose leg merely STARTED near a port would otherwise pass the distance gate
	// from anywhere along that leg. "Stationary" mirrors wfleet.ToProtoFleet:
	// pos == target OR MoveStartTime is zero; /fleet/arrive snaps pos = target on
	// arrival but does NOT clear MoveStartTime, so the pos == target arm marks a
	// just-arrived (docked) fleet as stationary. CodePortTooFar (handle:toast) —
	// semantically "you are not at the port".
	if !wfleet.IsFleetDockedAtPort(fleet, port) {
		rtutil.JsonSerr(c, serr.CodePortTooFar)
		return
	}

	// 3.2 market — the goods must be tradable AND actually sold at THIS port. Buy is
	// port-restricted: membership is the goods' ItemNo being in this port's Market,
	// read from cms.MarketByPortItem (CmsEx ex-map). Absent ⇒ CodeInvalidParam — not
	// reachable from legit UI (which only lists in-market goods), so a tampered
	// request lands here.
	byItem := cms.MarketByPortItem[port.No]
	if !goods.IsTradable || byItem == nil || byItem[goods.ItemNo] == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	// 3.3 stock — the port's per-restock-window buyable count for this goods must cover
	// req.count (구매 가능 수량 / 재입고, phase 3). GetBuyableCount returns the per-user remaining
	// (stock − units already bought this window; 0 when this goods' Market.BaseBuyableAmount
	// is 0 = SOLD OUT). An active phase-5 교역 이벤트 (품귀/과잉) also scales the stock ceiling here —
	// GetBuyableCount issues one extra GetEvent read and applies applyEventBuyableMod (trade_bought.go),
	// so a 품귀 can shrink this remaining (and gate a buy) while active. Read the clock ONCE here and
	// reuse it for the post-commit AddBought so the gate and the record agree on the window. Over-count
	// (incl. any buy of a 0-base goods) ⇒ CodeTradeNotEnoughStock (handle:toast — the player is told the
	// port is out, game runs on).
	buyableNow := nowFn().Unix()
	if packet.Count > genv.TradeWorldStore.GetBuyableCount(c, s.ServerId(), s.UserId(), port.No, packet.GoodsNo, buyableNow) {
		rtutil.JsonSerr(c, serr.CodeTradeNotEnoughStock)
		return
	}

	// 3.4 price — the server's TAX-INCLUDED TOTAL for `count` is authoritative; if the
	// client's displayed total drifted from it, reject so the client can re-fetch and
	// re-show ("가격이 변경되었습니다"). serverTotal is ALREADY the total (count is INSIDE the
	// pre-tax rounding + tax applied once on the total — see genv.GetBuyTotal), so it is
	// charged below AS-IS, never × count again.
	//
	// Read the 시세 percent ONCE here and thread it through both the total gate AND the
	// AverageCost basis below (BuyTotalWithPercent / BuyPriceWithPercent). Reading it
	// twice would let a writer that moves the percent between the two reads make the
	// charged total and the recorded cargo cost disagree (phase-2 review follow-up;
	// latent until a mid-request writer exists — phase 4). The request context `c`
	// threads the request-scoped ctx into the seam's Redis read.
	percent := genv.TradeWorldStore.GetPercent(c, s.ServerId(), port.No, packet.GoodsNo)
	serverTotal := genv.TradeWorldStore.BuyTotalWithPercent(c, s.ServerId(), port.No, packet.GoodsNo, packet.Count, percent)
	if packet.TotalPrice != serverTotal {
		rtutil.JsonSerr(c, serr.CodeTradePriceChanged)
		return
	}

	// 3.5 capacity — total cargo (sum of amounts) must not exceed the fleet's
	// per-fleet cargo capacity (Σ CargoCapacity of its member ships) after this
	// buy. Computed from in-memory fleet.Cargo, which is mirrored after each
	// commit, so back-to-back buys in one session see the running total. A
	// shipless fleet has capacity 0 → any buy is rejected. Ships is loaded here
	// (ValidateStoreComplete ran above, after the fleet/status sweep).
	if genv.CargoTotal(fleet.Cargo)+int64(packet.Count) > s.Store().Fleet.Ships.FleetCargoCapacity(int32(fleet.Idx)) {
		rtutil.JsonSerr(c, serr.CodeFleetCargoFull)
		return
	}

	// gold — debit serverTotal (the full tax-included total for `count`, NOT × count) from
	// the vault gold via the Money-guarded currency door. SpendCurrency asserts ItemNoGold is
	// Money (it can never warehouse-only a Goods material) and marks InsufficientItems when
	// the user holds no gold, so ValidateDiff below yields CodeInsufficientItem uniformly.
	goldCost := int(serverTotal)
	itemDiff := genv.NewItemDiff()
	witem.SpendCurrency(s.Store().Inven, cms.ItemNoGold, goldCost, itemDiff)
	if err := witem.ValidateDiff(c, s, itemDiff); err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}

	// Build the post-purchase cargo off a COPY of the current cargo (no mutation
	// until the tx commits). Merge by item_no: an existing slot's AverageCost is
	// recomputed as the amount-weighted blend (wide int64 math, truncated to the
	// int32 column) so it stays the true acquisition cost basis for future sells.
	// AverageCost is a PER-UNIT basis, so it uses the PRE-TAX unit buy price — NOT
	// serverTotal (a quantity total incl. tax). Uses the SAME percent read above so the
	// cost basis matches the charged total exactly (see the percent note at gate 3.4).
	unitBuyPrice := genv.TradeWorldStore.BuyPriceWithPercent(port.No, packet.GoodsNo, percent)
	newCargo := genv.MergeCargo(fleet.Cargo, goods.ItemNo, int64(packet.Count), unitBuyPrice)

	// trackDiff is built for response symmetry but intentionally NOT accumulated:
	// a port purchase credits fleet.cargo, NOT the inventory, so the GO_RULE GetItem
	// hook (which keys on inventory ItemNo acquisitions) does not apply this pass.
	// HasChange() stays false, so it is omitted from the wire and SaveTradeBuy's
	// saveTrackDiffBatch no-ops.
	trackDiff := genv.NewTrackDiff()

	// Single transaction: vault gold + fleet cargo (+ no-op trackDiff) commit
	// together, so gold and cargo can never diverge on a crash.
	if err := wdb.SaveTradeCargo(s.UserId(), fleet.Idx, newCargo, itemDiff, trackDiff); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeFleetSaveFailed, err)
		return
	}

	// Mirror memory after the commit (GO_RULE — never skip; the next API in this
	// session builds against this state).
	witem.ApplyToInventory(s, itemDiff)
	fleet.Cargo = newCargo

	// Record the purchase against the per-user restock-window allowance (phase 3 buyableCount).
	// AFTER the commit + best-effort, mirroring UWO's post-commit updateBoughtTradeGoods: a
	// failure here only lets the user buy slightly past the cap until the window resets — never
	// a gold/cargo inconsistency (that is the tx above). Uses the SAME clock as gate 3.3 so the
	// restock window is consistent within the request. (A 0-base SOLD-OUT goods never reaches
	// here — gate 3.3 already rejected it.)
	if err := genv.TradeWorldStore.AddBought(c, s.ServerId(), s.UserId(), port.No, goods.ItemNo, packet.Count, buyableNow); err != nil {
		zapper.Error("TradeBuy AddBought failed",
			"UserId", s.NumUserId(),
			"PortNo", int(port.No),
			"ItemNo", int(goods.ItemNo),
			"Count", int(packet.Count),
			"Err", err.Error())
	}

	// Move the (port, goods) 시세 UP by this purchase's volume (거래량 즉시 반영, phase 4),
	// AFTER the commit + BEST-EFFORT — mirror of the AddBought post-commit pattern: a 시세-write
	// failure only skips the price move (the gold/cargo already committed in the tx above), never
	// a data inconsistency. side +1 = buy raises the 시세. Reuses the SAME `percent` read at gate
	// 3.4 (for the edge-damp room) and the live server CCU (server.GetCcu — genv may not import the
	// L5 social layer, so the handler supplies it). The atomic Lua read-add-clamp makes lobbyd a
	// race-safe second writer alongside the realmd mean-reversion cron. computePortGoods below reads
	// the percent FRESH, so the response carries the moved 시세 with no extra plumbing.
	if _, err := genv.TradeWorldStore.ApplyImpact(c, s.ServerId(), port, goods, packet.Count, +1, percent, int32(server.GetCcu(s.ServerId()))); err != nil {
		zapper.Error("TradeBuy ApplyImpact failed",
			"UserId", s.NumUserId(),
			"PortNo", int(port.No),
			"GoodsNo", int(packet.GoodsNo),
			"Count", int(packet.Count),
			"Err", err.Error())
	}

	// port_no + goods mirror handlePortStatus so the client can key the port's
	// 시세 list off this buy response too (computePortGoods is the shared walk).
	out := &l2c.FTradeBuy{
		PortNo:      packet.PortNo,
		Fleet:       wfleet.ToProtoFleet(fleet, s.Store().Fleet.Ships, nowFn()),
		ItemDiff:    witem.ItemDiffToProtoItems(s, itemDiff),
		Goods:       computePortGoods(c, s.ServerId(), s.UserId(), port.No, fleet.Cargo, buyableNow),
		TaxPermille: genv.TradeWorldStore.GetTaxPermille(c, s.ServerId(), port.No),
	}
	if trackDiff.HasChange() {
		out.TrackDiff = genv.ToProtoTrackDiff(trackDiff)
	}
	c.JSON(http.StatusOK, out)
}
