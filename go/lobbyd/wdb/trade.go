package wdb

import (
	"fs1/cms"
	"fs1/common/timeop"
	"fs1/lobbyd/genv"
)

// SaveTradeBuy atomically commits a trade purchase in ONE transaction: the gold
// deduction (an item diff against vaults/items) and the fleet's new cargo, plus
// an optional trackDiff. It mirrors SaveFacilityBuy's single-TX discipline.
//
// DB lock order: vaults/items (via saveInventoryBatch) → fleets → main_quests
// (via saveTrackDiffBatch). fleets is lock rank 11, between items (8) and
// main_quests (14) — already in the canonical order, so no new ordering concern.
// There is NO new table: cargo is the `cargo` JSON column on the EXISTING
// (user_id, fleet_idx) fleets row, so no schema change and no cleanup-helper
// update are needed.
//
// The fleets write is a single-row UPDATE of just the cargo column keyed on
// (user_id, fleet_idx) — pos/target/move_start are untouched (a buy does not move
// the fleet). newCargo is the fully-merged post-purchase cargo slice built by the
// caller; an empty slice marshals to SQL NULL (cargo cleared), matching the
// column default. trackDiff is nil-safe (a cargo buy does not accumulate GetItem
// this pass, so callers pass a never-accumulated diff or nil — saveTrackDiffBatch
// no-ops either way).
func SaveTradeBuy(userId cms.FUserId, fleetIdx cms.FDefaultFleetNo,
	newCargo []genv.FFleetCargo, itemDiff *genv.FItemDiff, trackDiff *genv.FTrackDiff) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	// vaults/items first (lock order) — the gold deduction. saveInventoryBatch
	// resolves vault-vs-items per stack via cms.IsVaultType internally.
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

	// main_quests last (lock order). Nil-safe no-op for non-acquisition callers.
	saveTrackDiffBatch(userId, trackDiff, batch)

	return batch.End()
}
