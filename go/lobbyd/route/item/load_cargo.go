package item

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
	"time"

	"github.com/gin-gonic/gin"
)

// nowFn is the item package's clock seam (mirror of route/trade.nowFn). The cargo
// responses embed a proto fleet (wfleet.ToProtoFleet needs a `now` to derive the
// fleet's expected position / eta), so tests override this for deterministic
// snapshots. Production uses time.Now. Shared by load/unload/unloadAll handlers.
var nowFn = time.Now

// SetNowFn replaces the clock source. Tests only — defer RestoreNowFn right after.
func SetNowFn(fn func() time.Time) { nowFn = fn }

// RestoreNowFn resets the clock to the real time.Now.
func RestoreNowFn() { nowFn = time.Now }

// isFleetMoving reports whether a fleet is mid-voyage (not docked). "Stationary"
// mirrors wfleet.ToProtoFleet: pos == target OR MoveStartTime is zero. Only docked
// (stationary) fleets may load/unload cargo — a moving fleet is rejected with
// CodePortTooFar (handle:toast, semantically "you are not docked"). Mirrors the
// trade/buy moving gate (buy.go).
func isFleetMoving(fleet *genv.FFleetItem) bool {
	return !fleet.MoveStartTime.IsZero() &&
		(fleet.PosX != fleet.TargetPosX || fleet.PosY != fleet.TargetPosY)
}

// isGoodsItem reports whether an item type may be loaded into cargo. Only the goods
// category is allowed; facility / unique / other types are rejected (CodeInvalidParam).
func isGoodsItem(row *cms.FItemRow) bool {
	return row != nil && row.ItemType == cms.ItemTypeGoods
}

// handleLoadCargo serves POST /secure/item/loadCargo — moves goods from the player's
// itemstore (창고) into the FirstFleet's cargo (선창) in ONE transaction. It mirrors
// trade/buy's write-API flow: parse → validate → build diff → one-tx save → mirror
// memory → respond.
//
// Validation order (each gate returns its OWN code, NO state mutated until all pass):
//  1. param        — count <= 0 → CodeInvalidParam
//  2. store        — ValidateStoreComplete
//  3. goods        — unknown item / non-goods → CodeInvalidParam
//  4. fleet        — FirstFleet nil → CodeInvalidState
//  5. docked       — moving fleet → CodePortTooFar
//  6. capacity     — cargo would overflow the fleet's cargo capacity → CodeFleetCargoFull
//  7. sufficiency  — itemstore stack missing / too small → CodeInsufficientItem
//
// load credits fleet.Cargo (a JSON column), NOT the itemstore, so — like trade/buy —
// it does NOT accumulate GetItem quest tracking (the cargo row is not an inventory
// acquisition). The consumed itemstore stack's remaining average_cost is unchanged;
// the destination cargo slot's AverageCost is blended from the source stack's
// average_cost via genv.MergeCargo (count>0 above guards its divisor).
// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalCargoBackend.cs#LoadCargoAsync — change both sides
func handleLoadCargo(c *gin.Context) {
	packet := &c2l.FItemLoadCargo{}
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

	row := cms.Item[packet.ItemNo]
	if !isGoodsItem(row) {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	fleet := wfleet.FirstFleet(s.Store())
	if fleet == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidState)
		return
	}

	if isFleetMoving(fleet) {
		rtutil.JsonSerr(c, serr.CodePortTooFar)
		return
	}

	// capacity — total cargo (sum of amounts) must not exceed the fleet's
	// per-fleet cargo capacity (Σ CargoCapacity of its member ships) after load.
	// A shipless fleet has capacity 0, so any load is rejected. Ships is loaded
	// here (ValidateStoreComplete gate above ran after the fleet/status sweep).
	if genv.CargoTotal(fleet.Cargo)+int64(packet.Count) > s.Store().Fleet.Ships.FleetCargoCapacity(int32(fleet.Idx)) {
		rtutil.JsonSerr(c, serr.CodeFleetCargoFull)
		return
	}

	// sufficiency — the itemstore must hold enough of the goods to move.
	stack := witem.GetStackable(s.Store().Inven, packet.ItemNo)
	if stack == nil || stack.Amount < int(packet.Count) {
		rtutil.JsonSerr(c, serr.CodeInsufficientItem)
		return
	}

	// Fuse the warehouse→선창 move: MoveWarehouseToCargo debits the itemstore (into itemDiff)
	// AND returns the post-load cargo off a COPY (destination slot AverageCost blended from
	// the SOURCE stack's average_cost) in ONE op — the single fused door so no bare
	// warehouse-only-Goods consume export survives. Validate the consume diff (defense-in-
	// depth; the explicit sufficiency check above gives the precise CodeInsufficientItem first).
	itemDiff := genv.NewItemDiff()
	newCargo := witem.MoveWarehouseToCargo(stack, int64(packet.Count), fleet.Cargo, itemDiff)
	if err := witem.ValidateDiff(c, s, itemDiff); err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}

	// Single transaction: itemstore consume + fleet cargo commit together (no trackDiff
	// — cargo is not an inventory acquisition).
	if err := wdb.SaveItemCargoMove(s.UserId(), fleet.Idx, newCargo, itemDiff, nil); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeFleetSaveFailed, err)
		return
	}

	// Mirror memory after the commit (GO_RULE — the next API builds against this state).
	witem.ApplyToInventory(s, itemDiff)
	fleet.Cargo = newCargo

	c.JSON(http.StatusOK, &l2c.FItemLoadCargo{
		Fleet:    wfleet.ToProtoFleet(fleet, s.Store().Fleet.Ships, nowFn()),
		ItemDiff: witem.ItemDiffToProtoItems(s, itemDiff),
	})
}
