package witem

import (
	"fmt"
	"fs1/cms"
	"fs1/common/container"
	"fs1/common/zapper"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/world/wfleet"
	"slices"
)

// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/World/LocalItemWorld.cs#LocalItemWorld — change both sides

// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/World/LocalItemWorld.cs#FoldMaterialNeeds — change both sides
// FoldMaterialNeeds folds parallel (itemNos, amounts) CMS material arrays into a
// per-ItemNo total requirement. A missing amount entry defaults to 1 (mirroring the
// legacy per-material loops in handleBuy / handleLevelUpStorage that defaulted a
// short MaterialItemAmounts entry to 1); duplicate ItemNos sum. Folding up front lets
// the cargo split below see the TRUE per-ItemNo need (cargo holds one slot per ItemNo,
// so a duplicated material must be summed before the itemstore/cargo split).
func FoldMaterialNeeds(itemNos []cms.FItemNo, amounts []int32) map[cms.FItemNo]int64 {
	needByNo := make(map[cms.FItemNo]int64, len(itemNos))
	for i, itemNo := range itemNos {
		amount := int64(1)
		if i < len(amounts) {
			amount = int64(amounts[i])
		}
		needByNo[itemNo] += amount
	}
	return needByNo
}

// splitConsume computes the itemstore-first / cargo-fallback split for ONE item.
//
// `cargoAvail` is the docked cargo amount; the caller passes 0 when the fleet is not
// docked, so cargo is simply not counted (preserving today's itemstore-only behavior).
// ok=false means even itemstore+cargo cannot cover `need`, and the caller drives the
// existing CodeInsufficientItem path. On ok==true the invariant invPart+cargoPart==need
// holds by construction, with invPart == min(need, inv) (itemstore drained first).
func splitConsume(need, inv, cargoAvail int64) (invPart, cargoPart int64, ok bool) {
	if inv+cargoAvail < need {
		return 0, 0, false
	}
	invPart = min(need, inv)
	cargoPart = need - invPart
	return invPart, cargoPart, true
}

// ConsumeWithCargoFallback builds the inventory consume diff for a folded per-ItemNo
// material requirement, drawing the itemstore FIRST and taking any shortfall from the
// FirstFleet's 선창 (cargo) — but ONLY when the fleet is docked at the homestead (CMS
// port No.1, per wfleet.IsFirstFleetDockedAtHomestead). It is the shared replacement
// for the direct full-amount consumeStackItemToDiff loops at the consume sites.
//
// Returns:
//   - diff:         the inventory-part item diff (DecStack of invPart per ItemNo). The
//     caller still runs witem.ValidateDiff on it exactly as before, so the storage gate
//     and insufficiency path are unchanged (regression safety).
//   - newCargo:     fleet.Cargo with the cargo parts removed (AverageCost preserved, a
//     slot dropped at 0); identical to fleet.Cargo when nothing was drawn from cargo.
//   - cargoChanged: true iff any cargo part was drawn — the caller persists fleets and
//     returns the updated Fleet ONLY then.
//
// When itemstore+cargo cannot cover an ItemNo, that ItemNo is marked on the diff's
// InsufficientItems exactly as consumeStackItemToDiff would, so the caller's
// ValidateDiff returns CodeInsufficientItem with NO new error code. When not docked,
// cargo is not counted and the result is byte-identical to the itemstore-only path
// (newCargo == fleet.Cargo, cargoChanged == false).
//
// The inventory part is consumed via consumeStackItemToDiff with invPart (NOT the full
// need), so a material partially covered by inventory never trips its own insufficiency
// check — the combined availability decided sufficiency up front.
// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/World/LocalItemWorld.cs#ConsumeWithCargoFallback — change both sides
func ConsumeWithCargoFallback(store *genv.FStore, needByNo map[cms.FItemNo]int64,
) (*genv.FItemDiff, []genv.FFleetCargo, bool) {
	diff := genv.NewItemDiff()

	fleet := wfleet.FirstFleet(store)
	docked := fleet != nil && wfleet.IsFirstFleetDockedAtHomestead(store)

	var newCargo []genv.FFleetCargo
	if fleet != nil {
		newCargo = fleet.Cargo
	}
	cargoChanged := false

	// Deterministic ItemNo order — keeps the consume diff / InsufficientItems order
	// reproducible (Go map iteration is randomized) and matches the localbackend mirror.
	itemNos := make([]cms.FItemNo, 0, len(needByNo))
	for itemNo := range needByNo {
		itemNos = append(itemNos, itemNo)
	}
	slices.Sort(itemNos)

	for _, itemNo := range itemNos {
		need := needByNo[itemNo]
		if need <= 0 {
			continue
		}

		inv := int64(CountByNo(store.Inven, itemNo))
		cargoAvail := int64(0)
		if docked {
			cargoAvail = genv.CargoAmountByNo(fleet.Cargo, itemNo)
		}

		invPart, cargoPart, ok := splitConsume(need, inv, cargoAvail)
		if !ok {
			diff.InsufficientItems = container.AddUniqueToSlice(diff.InsufficientItems, itemNo)
			continue
		}
		// Invariant guard — the split must conserve the requirement exactly.
		if invPart+cargoPart != need {
			panic("cargo fallback split broke invPart+cargoPart==need")
		}

		if invPart > 0 {
			// inv >= invPart > 0, so the stack is present (GetStackable non-nil).
			consumeStackItemToDiff(GetStackable(store.Inven, itemNo), int(invPart), diff)
		}
		if cargoPart > 0 {
			var changed bool
			newCargo, changed = genv.DecrementCargo(newCargo, itemNo, cargoPart)
			cargoChanged = cargoChanged || changed
		}
	}

	return diff, newCargo, cargoChanged
}

// ConsumeWithCargoFallbackBatch consumes ONE material spend (itemNo × amount) for the
// facility/status batch settlement, itemstore-FIRST then 선창 cargo. It is the cargo-aware
// per-spend split extracted from the facility settle loop; the facility iteration,
// settleFacilityOnce, and the ownedByNo affordability closure STAY in package facility (L6)
// — this op owns ONLY the split, so the settle loop routes every cargo-aware spend through
// the SAME named door as the single-shot ConsumeWithCargoFallback.
//
// This is a legitimate cargo-aware door (itemstore FIRST, cargo covers the shortfall) — NOT
// a warehouse-only Goods consume. The caller's ownedByNo already guaranteed combined
// sufficiency for this spend (invAvail + cargoAvail >= amount), so the cargo part never
// exceeds the remaining cargo.
//
// The two batch-cumulative accumulators are advanced BY REFERENCE so the next (higher
// facility_id) facility in the pass sees BOTH reductions — the invariant that stops an
// intra-batch double-spend:
//   - consumed:      itemstore units drawn so far this batch (per ItemNo)
//   - consumedCargo: 선창 cargo units drawn so far this batch (per ItemNo)
//
// `newCargo` is the running post-consume cargo slice; the updated slice is returned. The
// returned bool reports whether THIS spend drew from cargo — the caller ORs it into its
// running cargoChanged flag. A no-op DecrementCargo (the affordability accounting and the
// live cargo diverged — should be unreachable given ownedByNo) is logged loudly and does
// NOT advance consumedCargo, so a later facility never under-sees the remaining cargo.
// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/World/LocalItemWorld.cs#ConsumeWithCargoFallbackBatch — change both sides
func ConsumeWithCargoFallbackBatch(
	inven *genv.FInven, itemNo cms.FItemNo, amount int32,
	mergedDiff *genv.FItemDiff, newCargo []genv.FFleetCargo,
	consumed, consumedCargo map[cms.FItemNo]int32,
) ([]genv.FFleetCargo, bool) {
	// Live itemstore amount minus what earlier (lower facility_id) facilities already drew
	// this pass = the net-available itemstore for this spend. Clamp at 0 defensively.
	liveInv := int32(0)
	if stackItem := GetStackable(inven, itemNo); stackItem != nil {
		liveInv = int32(stackItem.GetAmount())
	}
	invAvail := liveInv - consumed[itemNo]
	if invAvail < 0 {
		invAvail = 0
	}
	invPart := min(amount, invAvail)
	cargoPart := amount - invPart

	cargoChanged := false
	if invPart > 0 {
		consumeStackItemToDiff(GetStackable(inven, itemNo), int(invPart), mergedDiff)
		consumed[itemNo] += invPart
	}
	if cargoPart > 0 {
		var ch bool
		newCargo, ch = genv.DecrementCargo(newCargo, itemNo, int64(cargoPart))
		if ch {
			cargoChanged = true
			consumedCargo[itemNo] += cargoPart
		} else {
			// ownedByNo guaranteed invAvail + cargoAvail >= amount, so a no-op decrement
			// means the affordability accounting and the live cargo diverged. Never advance
			// consumedCargo off a decrement that did not land — later facilities in this pass
			// would under-see the remaining cargo; log loudly instead.
			zapper.Error("Facility settle cargo decrement no-op — accounting/cargo divergence",
				"ItemNo", int(itemNo), "CargoPart", cargoPart)
		}
	}
	return newCargo, cargoChanged
}

// MoveWarehouseToCargo fuses the two halves of a warehouse→선창 (itemstore→cargo) move into
// ONE op: it debits `count` units of the source stack's Goods itemNo from the itemstore
// (folding a DecStack into `diff`) AND returns the fleet's new cargo slice with those units
// credited (the destination slot's AverageCost blended from the source stack via
// genv.MergeCargo). Used by item/loadCargo.
//
// This is the ONE inherently warehouse-only-Goods need (you cannot load cargo FROM cargo).
// Fusing the dec+inc means NO bare warehouse-only-Goods consume export survives for a future
// site to grab by mistake — the single-door invariant that keeps the cargo-fallback path from
// being silently skipped.
//
// The caller owns ALL the route gates (goods-type, fleet docked/stationary, cargo capacity,
// and the sufficiency precheck). This op assumes `stack` is the already-resolved, sufficient
// source stack (stack != nil, stack.Amount >= count); the consumeStackItemToDiff CanDecAmount
// path still marks InsufficientItems as a defense-in-depth backstop the caller validates.
// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/World/LocalItemWorld.cs#MoveWarehouseToCargo — change both sides
func MoveWarehouseToCargo(stack *genv.FStackItem, count int64,
	cargo []genv.FFleetCargo, diff *genv.FItemDiff) []genv.FFleetCargo {
	itemNo := stack.GetRow().No
	consumeStackItemToDiff(stack, int(count), diff)
	// count > 0 is the caller's guarantee (route param gate), so MergeCargo's divisor is never 0.
	return genv.MergeCargo(cargo, itemNo, count, stack.AverageCost)
}

// SpendCurrency debits `amount` units of a Money currency itemNo from the itemstore into
// `diff`. It is the single named op for currency spends (gold) — the deliberately
// Money-GUARDED sibling of ConsumeWithCargoFallback.
//
// Currency lives only in the vault and is NEVER held in the FirstFleet's 선창 (cargo holds
// Goods only, per the IsGoodsItem gate), so there is intentionally NO cargo fallback here.
// The Money guard is what makes the single-door structure airtight: a Goods material can
// NEVER be warehouse-only-consumed through this door, because a non-Money itemNo panics. A
// Goods material MUST go through ConsumeWithCargoFallback (cargo-aware) instead.
//
// Behaviour:
//   - A non-Money itemNo panics — it is a programmer error (the wrong door for a Goods
//     material), caught loudly at the call site rather than silently skipping cargo.
//   - amount <= 0 is a no-op (a free cost — the caller's row carries no charge).
//   - When the itemstore holds NO stack of the currency at all, the itemNo is marked on the
//     diff's InsufficientItems (exactly as a zero-balance consumeStackItemToDiff would), so
//     the caller's ValidateDiff / ValidateOptionalDiff rejects with CodeInsufficientItem —
//     the caller need not special-case the missing stack.
//
// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/World/LocalItemWorld.cs#SpendCurrency — change both sides
func SpendCurrency(inven *genv.FInven, itemNo cms.FItemNo, amount int, diff *genv.FItemDiff) {
	row, ok := cms.Item[itemNo]
	if !ok || row.ItemType != cms.ItemTypeMoney {
		// Money-guard: the currency door only spends Money. A Goods material reaching here is
		// a routing bug (it belongs on ConsumeWithCargoFallback) — panic so it can never
		// silently become a warehouse-only Goods consume.
		panic(fmt.Sprintf("SpendCurrency called with non-Money itemNo %d (currency door only)", itemNo))
	}

	if amount <= 0 {
		return
	}

	stack := GetStackable(inven, itemNo)
	if stack == nil {
		// No currency stack at all — mark insufficiency so the caller's ValidateDiff rejects
		// with CodeInsufficientItem, mirroring a zero-balance consumeStackItemToDiff.
		diff.InsufficientItems = container.AddUniqueToSlice(diff.InsufficientItems, itemNo)
		return
	}

	consumeStackItemToDiff(stack, amount, diff)
}

// ConsumeWarehouseFor debits `amount` units of a STACKABLE non-Money itemNo from the itemstore
// (warehouse) ONLY — a named door that deliberately does NOT draw a shortfall from the
// FirstFleet's 선창 (cargo). It exists for the auction escrow: a listing removes exactly what
// the player sees in the warehouse, and registering a listing must never mutate fleet cargo as
// a side effect (unlike a facility/build material consume, where the cargo fallback is the
// intended door). A warehouse shortfall is marked InsufficientItems so the caller's
// ValidateDiff rejects with CodeInsufficientItem.
//
// Guards (programmer errors, loud by design — the wrong door must never silently pass):
//   - a Money itemNo panics — currency spends go through SpendCurrency;
//   - a unique-type itemNo panics — unique instances go through ConsumeUniqueItemToDiff.
//
// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/World/LocalItemWorld.cs#ConsumeWarehouseFor — change both sides
func ConsumeWarehouseFor(inven *genv.FInven, itemNo cms.FItemNo, amount int, diff *genv.FItemDiff) {
	row, ok := cms.Item[itemNo]
	if !ok || row.ItemType == cms.ItemTypeMoney || cms.IsUniqueType(row.ItemType) {
		panic(fmt.Sprintf("ConsumeWarehouseFor called with non-stack or Money itemNo %d (wrong door)", itemNo))
	}

	if amount <= 0 {
		return
	}

	stack := GetStackable(inven, itemNo)
	if stack == nil {
		// Nothing of this itemNo in the warehouse — mark insufficiency so the caller's
		// ValidateDiff rejects with CodeInsufficientItem (mirror of SpendCurrency's shape).
		diff.InsufficientItems = container.AddUniqueToSlice(diff.InsufficientItems, itemNo)
		return
	}

	consumeStackItemToDiff(stack, amount, diff)
}
