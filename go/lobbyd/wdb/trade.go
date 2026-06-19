package wdb

import (
	"fs1/cms"
	"fs1/common/timeop"
	"fs1/lobbyd/genv"
)

// SaveTradeCargo atomically commits a trade cargo mutation in ONE transaction: a
// gold item diff against vaults/items, the fleet's new cargo, plus an optional
// trackDiff. It is shared by BOTH trade flows — buy (gold DEBIT + cargo merged up)
// and sell (gold CREDIT + cargo decremented down) — because the transaction body
// is direction-agnostic: the gold sign lives entirely in the caller-built itemDiff
// and the post-mutation cargo slice is the caller-computed newCargo. It mirrors
// SaveFacilityBuy's single-TX discipline.
//
// DB lock order: vaults/items (via saveInventoryBatch) → fleets → main_quests
// (via saveTrackDiffBatch). fleets is lock rank 14, between ships (13) and
// main_quests (15) — already in the canonical order (GO_RULE.md), so no new
// ordering concern. This buy skips facilities entirely, so its item→fleets→
// main_quests order is a valid subsequence of the facility-consume-from-cargo
// saves' items→facilities→fleets→main_quests order — both are deadlock-free.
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
func SaveTradeCargo(userId cms.FUserId, fleetIdx cms.FDefaultFleetNo,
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
