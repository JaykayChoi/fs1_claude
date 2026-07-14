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
// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalCargoBackend.cs#UnloadCargoAsync — change both sides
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
		Fleet:    wfleet.ToProtoFleet(fleet, s.Store().Fleet.Ships, nowFn()),
		ItemDiff: witem.ItemDiffToProtoItems(s, itemDiff),
	}
	if trackDiff.HasChange() {
		out.TrackDiff = genv.ToProtoTrackDiff(trackDiff)
	}
	c.JSON(http.StatusOK, out)
}

// handleUnloadAllCargo serves POST /secure/item/unloadAllCargo — moves the FirstFleet
// cargo back into the itemstore in ONE atomic transaction (the "전량 하역" button), filling
// the warehouse up to its remaining capacity rather than rejecting the whole batch when it
// would overflow. This is a PARTIAL FILL clamped to witem.GoodsHeadroom (the same
// storage-gate slack get_all_produced_items.go's harvest-all spends): e.g. warehouse 84/100
// with 58 in cargo moves only 16 and leaves 42 in the hold, instead of erroring with
// CodeStorageCapacityExceeded.
//
// Cargo is goods-only, so capacity is a single total-Goods scalar (GoodsHeadroom). We spend
// it greedily in cargo-slot order: each goods slot moves min(slot.Amount, remaining room),
// the slot's leftover stays in the hold (the slot is dropped only when fully moved), and once
// the room is exhausted the remaining slots stay in cargo untouched. Each moved chunk grants
// with its slot's OWN IncomingCost (its AverageCost) so per-item blends stay correct, and
// accumulates a PRE-mutation per-slot GetItem track into one merged trackDiff committed in the
// single tx. An already-empty cargo is an idempotent no-op success; a full warehouse that can
// admit nothing (room <= 0, so nothing moves) rejects CodeStorageCapacityExceeded with no write.
// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalCargoBackend.cs#UnloadAllCargoAsync — change both sides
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
			Fleet:    wfleet.ToProtoFleet(fleet, s.Store().Fleet.Ships, nowFn()),
			ItemDiff: witem.ItemDiffToProtoItems(s, genv.NewItemDiff()),
		})
		return
	}

	// Remaining placed-storage capacity in Goods units — the scalar we spend greedily across
	// cargo slots. Reuses the EXACT two terms the storage gate compares, so the partial fill
	// can never drift from CheckStorageCapacity's "<=" boundary.
	room := witem.GoodsHeadroom(s.Store(), s.Store().Inven)

	// Build the merged grant diff + merged trackDiff over each cargo slot AND the new cargo
	// manifest (the leftovers) in one pass. Each goods slot moves only what room remains; its
	// unmoved remainder stays in the hold. Non-goods cargo (defensive — a fleet should only
	// ever hold goods) is never gated and is kept in the hold as-is rather than dropped/granted.
	itemDiff := genv.NewItemDiff()
	trackDiff := genv.NewTrackDiff()
	var newCargo []genv.FFleetCargo
	for _, slot := range fleet.Cargo {
		row := cms.Item[slot.ItemNo]
		if !isGoodsItem(row) {
			newCargo = append(newCargo, slot) // keep unexpected non-goods untouched
			continue
		}

		// How much of this slot fits in the remaining room (whole units; cargo amounts are
		// integral). Zero once the warehouse is full — the rest of the hold stays loaded.
		move := min(slot.Amount, room)

		if move > 0 {
			witem.IncItemGroupToDiff(s, &genv.FItem{
				Row:          row,
				Amount:       int(move),
				IncomingCost: slot.AverageCost,
			}, itemDiff)
			// PRE-mutation per-slot GetItem accumulation, keyed on this slot's itemNo, sized to
			// the amount actually moved (not the full slot).
			wtrack.AccumulateToDiff(s, cms.TrackingTypeGetItem, int(move), int(slot.ItemNo), 0, trackDiff)
			room -= move
		}

		// The unmoved remainder stays in the hold; a fully-moved slot is dropped (so an empty
		// fleet marshals to SQL NULL).
		if leftover := slot.Amount - move; leftover > 0 {
			kept := slot
			kept.Amount = leftover
			newCargo = append(newCargo, kept)
		}
	}

	// Nothing fit (warehouse already full) → storage-cap toast, no write. Mirrors the
	// harvest-all AC-10 path: a partial fill that admits zero units rejects rather than
	// committing an empty move.
	if len(itemDiff.Actions) == 0 {
		rtutil.JsonSerr(c, serr.CodeStorageCapacityExceeded)
		return
	}

	// No separate ValidateDiff: the GoodsHeadroom clamp above guarantees the granted Goods
	// total never pushes used over capacity, so the gate's invariant is honored by
	// construction (ValidateDiff is all-or-nothing and would defeat the partial fill —
	// same reasoning as get_all_produced_items.go).
	//
	// Per-item MaxAmount backstop (same reasoning as the facility collect handlers): the
	// clamp covers only the storage total; a per-item cap overflow kills that slot's grant
	// action inside the pipeline (OverflowItems) and the save/apply loops skip it — without
	// this check the cargo manifest below would still drop the slot while the grant silently
	// vanishes. Reject, moving nothing.
	if len(itemDiff.OverflowItems) > 0 {
		rtutil.JsonSerr(c, serr.CodeItemLimitExceeded)
		return
	}

	if err := wdb.SaveItemCargoMove(s.UserId(), fleet.Idx, newCargo, itemDiff, trackDiff); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeFleetSaveFailed, err)
		return
	}

	witem.ApplyToInventory(s, itemDiff)
	fleet.Cargo = newCargo
	wtrack.ApplyTrackDiff(s, trackDiff)

	out := &l2c.FItemUnloadAllCargo{
		Fleet:    wfleet.ToProtoFleet(fleet, s.Store().Fleet.Ships, nowFn()),
		ItemDiff: witem.ItemDiffToProtoItems(s, itemDiff),
	}
	if trackDiff.HasChange() {
		out.TrackDiff = genv.ToProtoTrackDiff(trackDiff)
	}
	c.JSON(http.StatusOK, out)
}
