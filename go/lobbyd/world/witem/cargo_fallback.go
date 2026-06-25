package witem

import (
	"fs1/cms"
	"fs1/common/container"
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
// for the four facility consume sites' direct full-amount ConsumeStackItemToDiff loops.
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
// InsufficientItems exactly as ConsumeStackItemToDiff would, so the caller's
// ValidateDiff returns CodeInsufficientItem with NO new error code. When not docked,
// cargo is not counted and the result is byte-identical to the itemstore-only path
// (newCargo == fleet.Cargo, cargoChanged == false).
//
// The inventory part is consumed via ConsumeStackItemToDiff with invPart (NOT the full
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
			ConsumeStackItemToDiff(GetStackable(store.Inven, itemNo), int(invPart), diff)
		}
		if cargoPart > 0 {
			var changed bool
			newCargo, changed = genv.DecrementCargo(newCargo, itemNo, cargoPart)
			cargoChanged = cargoChanged || changed
		}
	}

	return diff, newCargo, cargoChanged
}
