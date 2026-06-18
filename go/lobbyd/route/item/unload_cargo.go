package item

import (
	"fs1/cms"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/wfleet"
	"fs1/lobbyd/world/witem"
	"fs1/lobbyd/world/wtrack"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

// decrementCargoSlot returns a NEW cargo slice with `amount` units of `itemNo`
// removed from its slot. A slot that reaches zero is dropped entirely (so an empty
// fleet marshals to SQL NULL). The input slice is not mutated. Callers MUST have
// already validated that the slot exists with at least `amount` (this helper does
// not re-check; a missing/short slot leaves the slice unchanged).
func decrementCargoSlot(cargo []genv.FFleetCargo, itemNo cms.FItemNo, amount int64) []genv.FFleetCargo {
	out := make([]genv.FFleetCargo, 0, len(cargo))
	for _, slot := range cargo {
		if slot.ItemNo == itemNo {
			slot.Amount -= amount
			if slot.Amount <= 0 {
				continue // drop emptied slot
			}
		}
		out = append(out, slot)
	}
	return out
}

// findCargoSlot returns the cargo slot for itemNo, or nil if the fleet holds none.
func findCargoSlot(cargo []genv.FFleetCargo, itemNo cms.FItemNo) *genv.FFleetCargo {
	for i := range cargo {
		if cargo[i].ItemNo == itemNo {
			return &cargo[i]
		}
	}
	return nil
}

// handleUnloadCargo serves POST /secure/item/unloadCargo — moves a single goods type
// from the FirstFleet's cargo (선창) back into the itemstore (창고) in ONE transaction.
//
// Validation order (each gate returns its OWN code, NO state mutated until all pass):
//  1. param        — count <= 0 → CodeInvalidParam
//  2. store        — ValidateStoreComplete
//  3. goods        — unknown item / non-goods → CodeInvalidParam
//  4. fleet        — FirstFleet nil → CodeInvalidState
//  5. docked       — moving fleet → CodePortTooFar
//  6. cargo        — slot missing / amount < count → CodeInsufficientItem
//  7. storage      — warehouse overflow → CodeStorageCapacityExceeded (auto via ValidateDiff)
//
// Unlike load, unload IS an itemstore acquisition, so it accumulates GetItem quest
// tracking: AccumulateToDiff(..., TrackingTypeGetItem, count, int(itemNo), 0, ...) keyed
// on the unloaded itemNo, snapshotted PRE-mutation (before ApplyToInventory/ApplyTrackDiff)
// and committed in the SAME tx via saveTrackDiffBatch. The grant carries IncomingCost =
// the cargo slot's AverageCost so finalizeItemActionInc blends it into the itemstore stack.
func handleUnloadCargo(c *gin.Context) {
	packet := &c2l.FItemUnloadCargo{}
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

	// cargo sufficiency — the slot must exist and hold at least count.
	slot := findCargoSlot(fleet.Cargo, packet.ItemNo)
	if slot == nil || slot.Amount < int64(packet.Count) {
		rtutil.JsonSerr(c, serr.CodeInsufficientItem)
		return
	}

	// Build the itemstore grant carrying the cargo slot's AverageCost as IncomingCost,
	// then run it through the storage-capacity gate (auto via ValidateDiff).
	itemDiff := genv.NewItemDiff()
	witem.IncItemGroupToDiff(s, &genv.FItem{
		Row:          row,
		Amount:       int(packet.Count),
		IncomingCost: slot.AverageCost,
	}, itemDiff)
	if err := witem.ValidateDiff(c, s, itemDiff); err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}

	// GetItem quest tracking — keyed on the unloaded itemNo, snapshotted PRE-mutation,
	// committed in the single tx. Included in the response only when HasChange().
	trackDiff := genv.NewTrackDiff()
	wtrack.AccumulateToDiff(s, cms.TrackingTypeGetItem, int(packet.Count), int(packet.ItemNo), 0, trackDiff)

	newCargo := decrementCargoSlot(fleet.Cargo, packet.ItemNo, int64(packet.Count))

	if err := wdb.SaveItemCargoMove(s.UserId(), fleet.Idx, newCargo, itemDiff, trackDiff); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeFleetSaveFailed, err)
		return
	}

	// Mirror memory after the commit (itemstore grant + cargo + track).
	witem.ApplyToInventory(s, itemDiff)
	fleet.Cargo = newCargo
	wtrack.ApplyTrackDiff(s, trackDiff)

	out := &l2c.FItemUnloadCargo{
		Fleet:    wfleet.ToProtoFleet(fleet, nowFn()),
		ItemDiff: witem.ItemDiffToProtoItems(s, itemDiff),
	}
	if trackDiff.HasChange() {
		out.TrackDiff = genv.ToProtoTrackDiff(trackDiff)
	}
	c.JSON(http.StatusOK, out)
}

// handleUnloadAllCargo serves POST /secure/item/unloadAllCargo — moves the ENTIRE
// FirstFleet cargo back into the itemstore in ONE atomic transaction (the "모두 하역"
// button). Unlike a client loop, this builds ONE merged itemDiff over all slots and runs
// a SINGLE storage-capacity validation over the whole net increase, so the batch is
// all-or-nothing and the capacity gate sees the full increase.
//
// Each slot grants with its OWN IncomingCost (its AverageCost) so per-item blends stay
// correct. GetItem tracking accumulates once per slot (per-itemNo, PRE-mutation) into one
// merged trackDiff committed in the single tx. An already-empty cargo is an idempotent
// no-op success (current snapshot, no write).
func handleUnloadAllCargo(c *gin.Context) {
	packet := &c2l.FItemUnloadAllCargo{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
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

	// Already empty → idempotent no-op success (no tx, current fleet snapshot).
	if len(fleet.Cargo) == 0 {
		c.JSON(http.StatusOK, &l2c.FItemUnloadAllCargo{
			Fleet:    wfleet.ToProtoFleet(fleet, nowFn()),
			ItemDiff: witem.ItemDiffToProtoItems(s, genv.NewItemDiff()),
		})
		return
	}

	// Build ONE merged grant diff + ONE merged trackDiff over every cargo slot. Each
	// slot carries its own AverageCost as IncomingCost; non-goods cargo (defensive — a
	// fleet should only ever hold goods) is skipped rather than corrupting the grant.
	itemDiff := genv.NewItemDiff()
	trackDiff := genv.NewTrackDiff()
	for _, slot := range fleet.Cargo {
		row := cms.Item[slot.ItemNo]
		if !isGoodsItem(row) {
			continue
		}
		witem.IncItemGroupToDiff(s, &genv.FItem{
			Row:          row,
			Amount:       int(slot.Amount),
			IncomingCost: slot.AverageCost,
		}, itemDiff)
		// PRE-mutation per-slot GetItem accumulation, keyed on this slot's itemNo.
		wtrack.AccumulateToDiff(s, cms.TrackingTypeGetItem, int(slot.Amount), int(slot.ItemNo), 0, trackDiff)
	}

	// Single storage-capacity validation over the WHOLE merged net increase.
	if err := witem.ValidateDiff(c, s, itemDiff); err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}

	// Empty the cargo entirely (nil marshals to SQL NULL).
	var newCargo []genv.FFleetCargo

	if err := wdb.SaveItemCargoMove(s.UserId(), fleet.Idx, newCargo, itemDiff, trackDiff); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeFleetSaveFailed, err)
		return
	}

	witem.ApplyToInventory(s, itemDiff)
	fleet.Cargo = newCargo
	wtrack.ApplyTrackDiff(s, trackDiff)

	out := &l2c.FItemUnloadAllCargo{
		Fleet:    wfleet.ToProtoFleet(fleet, nowFn()),
		ItemDiff: witem.ItemDiffToProtoItems(s, itemDiff),
	}
	if trackDiff.HasChange() {
		out.TrackDiff = genv.ToProtoTrackDiff(trackDiff)
	}
	c.JSON(http.StatusOK, out)
}
