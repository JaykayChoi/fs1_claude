package witem

import (
	"fs1/cms"
	"fs1/lobbyd/genv"
	"fs1/serr"
)

// storage.go — Phase 3 storage capacity gate.
//
// The "storage" facility caps how many Goods-type items a user may hold. A
// placed storage facility has a level (parsed from its Opt JSON into
// FFacilityItem.storageLevel); cms.StorageLevel[level].Capacity is the max
// total Goods amount allowed. The gate is enforced at item-grant time inside
// witem.ValidateOptionalDiff via CheckStorageCapacity below.
//
// Design invariants (do not weaken without revisiting the 43-caller audit):
//   - Only NET Goods INCREASES are gated. A net<=0 diff (pure consume, balanced
//     exchange, or no Goods at all) always passes — this grandfathers any user
//     already over capacity: they can still spend/trade goods, just not gain more.
//   - The boundary is inclusive: used+net == capacity PASSES (it is "<=", an
//     over-by-one is the first failure).
//   - Vault items (Money/Exp) are never counted: they are ItemType Money/Exp,
//     not Goods, so the ItemType==Goods filter excludes them by construction.
//   - CheckStorageCapacity is PURE (no session, no logging): it is the
//     composable core unit-tested directly. The ValidateOptionalDiff hook is a
//     thin wrapper that adds the loadedness guard (nil store/inven/facility →
//     skip) so the gate never fires on a path where the facility store is not
//     yet loaded (e.g. account creation, before facility/status).
//
// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/World/LocalItemWorld.cs#LocalItemWorld — change both sides
// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalStorageGuard.cs#LocalStorageGuard — change both sides

// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalStorageGuard.cs#UsedGoods — change both sides
// UsedCapacity returns the total amount of Goods-type items currently held in
// the inventory. Only stack items whose CMS row ItemType == Goods are counted;
// every other item type (vaults, facilities, crew, unique items, etc.) is
// ignored. Used capacity is measured in raw item amount (sum of stack amounts).
func UsedCapacity(inven *genv.FInven) int64 {
	if inven == nil {
		return 0
	}

	var used int64
	for itemNo, group := range inven.MapByItemNo {
		row := cms.Item[itemNo]
		if row == nil {
			continue
		}
		if row.ItemType != cms.ItemTypeGoods {
			continue
		}
		used += int64(group.GetAmount())
	}
	return used
}

// StorageCapacity returns the Goods capacity granted by the user's placed
// storage facility, or 0 if there is none.
//
// It scans the facility store for an item that is (a) a storage-typed facility
// (resolved via cms.Facility[item.No].FacilityType == FacilityTypeStorage) and
// (b) at or beyond the Placed state — design rule: any state >= Placed means
// the storage stands on the map and its capacity is valid (only Inventory,
// i.e. kept off-map, grants none); a future on-map state added after Placed
// (e.g. upgrading) keeps capacity without touching this code. Matches the
// client display (FacilityStore.PlacedStorageLevel) and the localbackend authority.
// The capacity is cms.StorageLevel[level].Capacity for that facility's current
// level. Returns 0 when: store is nil, no storage is placed, or the level row
// is missing (e.g. level 0 or a level beyond the table).
//
// Only the FIRST matching placed storage facility is used. The current design
// allows a single placeable storage; if multiple placed storages ever become
// possible the selection rule must be made deterministic (map iteration order
// is not) and defined by design.
// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/World/LocalItemWorld.cs#StorageCapacity — change both sides
func StorageCapacity(store *genv.FStore) int64 {
	if store == nil || store.Facility == nil {
		return 0
	}

	for _, item := range store.Facility.MapByFacilityId {
		if item.State < cms.FacilityStatePlaced {
			continue
		}

		facRow := cms.Facility[item.No]
		if facRow == nil || facRow.FacilityType != cms.FacilityTypeStorage {
			continue
		}

		// storageLevel is 0 for a blank/malformed Opt; cms.StorageLevel rows are
		// 1..N, so a 0 (or out-of-range) level resolves to a missing row → 0.
		levelRow := cms.StorageLevel[cms.FStorageLevelNo(item.StorageLevel())]
		if levelRow == nil {
			return 0
		}
		return int64(levelRow.Capacity)
	}

	return 0
}

// GoodsNetIncreaseOf returns the NET change in Goods-type item amount described
// by the diff: (sum of Goods increments) − (sum of Goods decrements). Only
// actions that will actually be applied are counted (errored actions are
// skipped, matching ApplyToInventory), and only Goods-typed stack actions
// contribute — vault Inc/Dec and unique items never leak in.
//
// A balanced exchange (e.g. −10 wood goods / +10 iron goods) nets to 0. A pure
// consume nets negative. The result is the delta added to UsedCapacity to test
// against StorageCapacity.
// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/World/LocalItemWorld.cs#GoodsNetIncreaseOf — change both sides
func GoodsNetIncreaseOf(diff *genv.FItemDiff) int64 {
	if diff == nil {
		return 0
	}

	var net int64
	for _, action := range diff.Actions {
		if action.Err() != nil {
			continue
		}

		row := action.Row()
		if row == nil || row.ItemType != cms.ItemTypeGoods {
			continue
		}

		switch action.Type() {
		case genv.ItemActionTypeIncStack:
			net += int64(action.(*genv.FItemActionIncStack).Amount)
		case genv.ItemActionTypeDecStack:
			net -= int64(action.(*genv.FItemActionDecStack).Amount)
		}
	}
	return net
}

// GoodsHeadroom returns the remaining placed-storage capacity in Goods units:
// StorageCapacity(store) minus the Goods amount already held (UsedCapacity), clamped
// at 0. It reuses the EXACT two terms CheckStorageCapacity compares, so it can never
// drift from the gate — it is just the gate's "<=" slack expressed as a number.
//
// This is the scalar the batch harvest-all handler (route/facility/get_all_produced_items.go)
// consumes to decide how many whole production cycles of Goods output fit. The gate has
// NO per-item notion of "how many of item X fit" — only this single total-Goods slack —
// so the per-facility fill/attribution that spends this headroom is economy logic and
// lives in the handler, NOT here. Non-Goods products never consume this room
// (GoodsNetIncreaseOf counts only Goods), so the handler always grants them in full.
//
// The localbackend authority (LocalFacilityBackend) mirrors this as
// PlacedStorageCapacity − LocalStorageGuard.UsedGoods, clamped at 0 — the same two
// already-mirrored quantities, so parity is structural.
// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/World/LocalItemWorld.cs#GoodsHeadroom — change both sides
func GoodsHeadroom(store *genv.FStore, inven *genv.FInven) int64 {
	return max(0, StorageCapacity(store)-UsedCapacity(inven))
}

// CheckStorageCapacity is the pure storage-gate predicate. It returns a
// CodeStorageCapacityExceeded error iff the diff would push total Goods over the
// placed storage facility's capacity:
//
//	net := GoodsNetIncreaseOf(diff)
//	fail iff net > 0 AND UsedCapacity(inven) + net > StorageCapacity(store)
//
// net <= 0 always passes (grandfathering — see file header). The boundary is
// inclusive: used+net == capacity passes. No session / logging dependency, so
// this is the unit-tested core; the ValidateOptionalDiff hook layers the
// loadedness guard on top.
// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/World/LocalItemWorld.cs#CheckStorageCapacity — change both sides
func CheckStorageCapacity(inven *genv.FInven, store *genv.FStore, diff *genv.FItemDiff) *serr.FError {
	net := GoodsNetIncreaseOf(diff)
	if net <= 0 {
		return nil
	}

	if UsedCapacity(inven)+net > StorageCapacity(store) {
		return serr.New(serr.CodeStorageCapacityExceeded, nil)
	}

	return nil
}
