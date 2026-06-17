package trade

import (
	"fs1/cms"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/wfleet"
	"fs1/lobbyd/world/witem"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"
	"slices"
	"time"

	"github.com/gin-gonic/gin"
)

// FLEET_CARGO_MAX is the hard-coded total cargo capacity (sum of all cargo
// amounts) of a fleet for this pass. Once a real per-fleet capacity model (ship
// hold sizes etc.) lands this becomes a fleet-derived value.
const FLEET_CARGO_MAX int64 = 100 // TODO trade: 함대 적재량 구현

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
//  7. count 3.3    — buyable-count check (TODO, no-op this pass)
//  8. price 3.4    — req.price != server price → CodeTradePriceChanged
//  9. capacity 3.5 — fleet cargo would overflow → CodeFleetCargoFull
//  10. gold        — insufficient gold → CodeInsufficientItem
//
// CRITICAL: the bought goods go into fleet.Cargo ONLY — never the items RDB /
// itemstore. The gold debit is an item diff against the vault; the cargo credit
// is a JSON column on the fleets row. Both commit in the SAME wdb.SaveTradeBuy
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

	// A fleet that is mid-voyage is not docked at any port. The distance check
	// below reads the fleet's stored leg-START position, which equals the live
	// dock position ONLY when stationary — so a moving fleet whose leg merely
	// STARTED near a port would otherwise pass the distance gate from anywhere
	// along that leg. Reject a moving fleet outright (you can only trade while
	// docked). "Stationary" mirrors wfleet.ToProtoFleet: pos == target OR
	// MoveStartTime is zero (DB NULL move_start_dt). /fleet/arrive snaps pos =
	// target on arrival but does NOT clear MoveStartTime, so the pos == target
	// arm is what marks a just-arrived (docked) fleet as stationary. Reuses
	// CodePortTooFar (handle:toast) — semantically "you are not at the port".
	isMoving := !fleet.MoveStartTime.IsZero() &&
		(fleet.PosX != fleet.TargetPosX || fleet.PosY != fleet.TargetPosY)
	if isMoving {
		rtutil.JsonSerr(c, serr.CodePortTooFar)
		return
	}

	// 3.1 entry distance — rough wrap-aware Euclidean (tile units) from the fleet's
	// parked position to the port marker. Beyond the flat gate → reject.
	if wfleet.RoughPortDistance(fleet, port) > wfleet.FLEET_PORT_ENTER_MAX_TILES {
		rtutil.JsonSerr(c, serr.CodePortTooFar)
		return
	}

	// 3.2 market — the goods must be tradable AND actually sold at THIS port. Port
	// markets are keyed by item_no, so compare goods.ItemNo against the port's
	// MarketItemNos (a small per-port slice — a row-local membership test, not a
	// CMS-wide scan, so no ex-map needed).
	if !goods.IsTradable || !slices.Contains(port.MarketItemNos, goods.ItemNo) {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	// 3.3 — TODO trade: req.count 만큼 구매 가능한지 검증 (buyableCount). No-op this pass.

	// 3.4 price — the server's price is authoritative; if the client's displayed
	// price drifted from it, reject so the client can re-fetch and re-show ("가격이
	// 변경되었습니다"). The SAME serverPrice is reused for the gold cost below so the
	// charged price can never disagree with the validated price.
	serverPrice := genv.TradeStore.GetPrice(packet.GoodsNo)
	if packet.Price != serverPrice {
		rtutil.JsonSerr(c, serr.CodeTradePriceChanged)
		return
	}

	// 3.5 capacity — total cargo (sum of amounts) must not exceed FLEET_CARGO_MAX
	// after this buy. Computed from in-memory fleet.Cargo, which is mirrored after
	// each commit, so back-to-back buys in one session see the running total.
	if cargoTotal(fleet.Cargo)+int64(packet.Count) > FLEET_CARGO_MAX {
		rtutil.JsonSerr(c, serr.CodeFleetCargoFull)
		return
	}

	// gold — debit serverPrice * count from the vault gold stack via an item diff.
	// GetStackable is table-agnostic (vault vs items resolved inside the save), so
	// gold lands wherever its CMS item type dictates.
	goldCost := int(serverPrice) * int(packet.Count)
	goldStack := witem.GetStackable(s.Store().Inven, cms.ItemNoGold)
	if goldStack == nil {
		rtutil.JsonSerr(c, serr.CodeInsufficientItem)
		return
	}
	itemDiff := genv.NewItemDiff()
	witem.ConsumeStackItemToDiff(goldStack, goldCost, itemDiff)
	if err := witem.ValidateDiff(c, s, itemDiff); err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}

	// Build the post-purchase cargo off a COPY of the current cargo (no mutation
	// until the tx commits). Merge by item_no: an existing slot's AverageCost is
	// recomputed as the amount-weighted blend (wide int64 math, truncated to the
	// int32 column) so it stays the true acquisition cost basis for future sells.
	newCargo := mergeCargo(fleet.Cargo, goods.ItemNo, int64(packet.Count), serverPrice)

	// trackDiff is built for response symmetry but intentionally NOT accumulated:
	// a port purchase credits fleet.cargo, NOT the inventory, so the GO_RULE GetItem
	// hook (which keys on inventory ItemNo acquisitions) does not apply this pass.
	// HasChange() stays false, so it is omitted from the wire and SaveTradeBuy's
	// saveTrackDiffBatch no-ops.
	trackDiff := genv.NewTrackDiff()

	// Single transaction: vault gold + fleet cargo (+ no-op trackDiff) commit
	// together, so gold and cargo can never diverge on a crash.
	if err := wdb.SaveTradeBuy(s.UserId(), fleet.Idx, newCargo, itemDiff, trackDiff); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeFleetSaveFailed, err)
		return
	}

	// Mirror memory after the commit (GO_RULE — never skip; the next API in this
	// session builds against this state).
	witem.ApplyToInventory(s, itemDiff)
	fleet.Cargo = newCargo

	out := &l2c.FTradeBuy{
		Fleet:    wfleet.ToProtoFleet(fleet, nowFn()),
		ItemDiff: witem.ItemDiffToProtoItems(s, itemDiff),
	}
	if trackDiff.HasChange() {
		out.TrackDiff = genv.ToProtoTrackDiff(trackDiff)
	}
	c.JSON(http.StatusOK, out)
}

// cargoTotal sums the amounts across all cargo slots (int64, matching the column).
func cargoTotal(cargo []genv.FFleetCargo) int64 {
	var total int64
	for _, slot := range cargo {
		total += slot.Amount
	}
	return total
}

// mergeCargo returns a NEW cargo slice with `addAmount` units of `itemNo`
// (acquired at `unitPrice`) folded in. An existing slot for the item gets its
// amount increased and its AverageCost re-blended; otherwise a fresh slot is
// appended. The input slice is not mutated.
func mergeCargo(cargo []genv.FFleetCargo, itemNo cms.FItemNo, addAmount int64,
	unitPrice int32) []genv.FFleetCargo {
	out := make([]genv.FFleetCargo, len(cargo))
	copy(out, cargo)

	for i := range out {
		if out[i].ItemNo != itemNo {
			continue
		}
		oldAmount := out[i].Amount
		newAmount := oldAmount + addAmount
		// Amount-weighted average, computed wide then truncated to int32.
		blended := (oldAmount*int64(out[i].AverageCost) + addAmount*int64(unitPrice)) / newAmount
		out[i].Amount = newAmount
		out[i].AverageCost = int32(blended)
		return out
	}

	return append(out, genv.FFleetCargo{
		ItemNo:      itemNo,
		Amount:      addAmount,
		AverageCost: unitPrice,
	})
}
