package wdb

import (
	"fs1/cms"
	"fs1/common/timeop"
	"fs1/lobbyd/genv"
)

// SaveItemCargoMove atomically commits a cargo load/unload in ONE transaction: the
// itemstore change (an item diff — a consume for load, a grant for unload) and the
// fleet's new cargo column, plus an optional trackDiff (GetItem accumulation, unload
// only). It is the cargo-move sibling of SaveTradeBuy and shares its exact shape: the
// load, unload, and unloadAll handlers all funnel through here because at the DB layer
// they differ only in the itemDiff/trackDiff/newCargo the caller builds.
//
// DB lock order: items (via saveInventoryBatch) → fleets → main_quests (via
// saveTrackDiffBatch) — identical to SaveTradeBuy, deadlock-free.
//
// average_cost is persisted as an ABSOLUTE value inside saveItemsBatch (a standalone
// UPDATE per granted item_id, decoupled from the delta-accumulating IncStack builder),
// so this function needs no extra average_cost handling — it only carries the diff.
//
// The fleets write is a single-row UPDATE of just the cargo column keyed on
// (user_id, fleet_idx); pos/target/move_start are untouched (a cargo move does not move
// the fleet). newCargo is the fully-built post-move cargo slice; an empty slice marshals
// to SQL NULL (cargo cleared). trackDiff is nil-safe (load passes nil; unload passes a
// GetItem-accumulated diff — saveTrackDiffBatch no-ops on a non-accumulated/nil diff).
func SaveItemCargoMove(userId cms.FUserId, fleetIdx cms.FDefaultFleetNo,
	newCargo []genv.FFleetCargo, itemDiff *genv.FItemDiff, trackDiff *genv.FTrackDiff) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	// items first (lock order) — the consume (load) or grant (unload). The absolute
	// average_cost write rides inside saveItemsBatch, after its INSERT...ON DUPLICATE.
	saveInventoryBatch(userId, itemDiff, batch)

	// then fleets — update only this fleet row's cargo column.
	cargoVal, err := genv.MarshalCargo(newCargo)
	if err != nil {
		return err
	}
	batch.ModifySingle(
		`UPDATE fleets SET cargo = ?, updated_dt = ? WHERE user_id = ? AND fleet_idx = ?`,
		cargoVal, timeop.UnixSecNow(), userId, fleetIdx,
	)

	// main_quests last (lock order). Nil-safe no-op for load (no GetItem accumulation).
	saveTrackDiffBatch(userId, trackDiff, batch)

	return batch.End()
}
