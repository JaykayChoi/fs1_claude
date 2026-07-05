// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalFacilityBackend.cs#LocalFacilityBackend — change both sides
package facility

import (
	"fs1/cms"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/wfacility"
	"fs1/lobbyd/world/witem"
	"fs1/lobbyd/world/wtrack"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

// handleGetProducedItems implements POST /secure/facility/getProducedItems
// {facility_id}.
//
// It collects the settled output from produced_production_no (the sticky recipe the
// accumulated produced_count belongs to, which survives production_no → 0). The collect
// is a storage-clamped PARTIAL FILL at whole-cycle granularity (mirroring
// handleGetAllProducedItems): it grants the whole cycles that fit the Goods headroom —
// the entire output when it fits, else the integer whole-cycle leftover — granting
// product_amounts[i] * cyclesToGrant per product. produced_count is decremented to the
// leftover (0 when fully collected) and produced_production_no resyncs to the active
// production_no only when fully collected (kept sticky while a leftover remains).
// production_no and the clock are left untouched (AC-GP3) so a still-crewed facility
// keeps producing. Only a storage too full for even ONE whole Goods cycle rejects
// (CodeStorageCapacityExceeded, no state change).
//
// It DOES fire the GetItem accumulation hook (this is the acquisition point —
// plan AC-GP4, GO_RULE.md §GetItem Accumulation Hook), keyed on the actually-granted
// amount. Non-Goods products (Material/Money/Exp) are ungated and always granted in full.
//
// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalFacilityBackend.cs#GetProducedItemsAsync — change both sides
func handleGetProducedItems(c *gin.Context) {
	packet := &c2l.FFacilityGetProducedItems{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	facility := s.Store().Facility

	f, ok := facility.MapByFacilityId[packet.FacilityId]
	if !ok {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	if f.State != cms.FacilityStatePlaced {
		rtutil.JsonSerr(c, serr.CodeFacilityNotPlaced)
		return
	}

	// AC-GP1: nothing collectable.
	if f.ProducedCount <= 0 {
		rtutil.JsonSerr(c, serr.CodeFacilityNothingToCollect)
		return
	}

	// CRITICAL (plan Changelog #1 / AC-GP4): capture produced_count BEFORE any
	// mutation. The save + memory-mirror below zero f.ProducedCount, and the
	// GetItem hook (wtrack.AccumulateGetItems) silently SKIPS any item with
	// Amount <= 0 (track.go:82). Reading f.ProducedCount at the grant/hook sites
	// after it is zeroed would grant nothing AND accumulate nothing — silently
	// killing quest progress. Both the grant diff and the hook key on this snapshot.
	producedCountBefore := f.ProducedCount

	// Grant from produced_production_no (NOT production_no): the accumulated
	// produced_count belongs to the recipe captured when it was produced, which is
	// sticky and survives production_no → 0 (material-exhaust stop / unassign). It
	// must be a valid, resolvable recipe; 0 or a missing CMS row means there is
	// nothing coherent to grant.
	if f.ProducedProductionNo == 0 {
		rtutil.JsonSerr(c, serr.CodeFacilityNothingToCollect)
		return
	}
	prod, ok := cms.Production[f.ProducedProductionNo]
	if !ok {
		rtutil.JsonSerr(c, serr.CodeFacilityNothingToCollect)
		return
	}

	// Storage-clamped PARTIAL FILL (mirrors handleGetAllProducedItems' per-facility
	// cyclesToGrant). produced_count is a whole-cycle integer, so a fill lands on a
	// whole-cycle boundary. goodsPerCycle = the Goods capacity cost of one cycle; non-Goods
	// products are ungated (always granted). A short/missing ProductAmounts defaults to 1 —
	// PINNED to the localbackend mirror (LocalFacilityBackend.GetProducedItemsAsync) and the
	// material-side convention; a 0 default would grant nothing for the same recipe and
	// diverge the two authorities.
	goodsPerCycle := 0
	for i, productRow := range prod.ProductItemNosRows {
		if productRow == nil || productRow.ItemType != cms.ItemTypeGoods {
			continue
		}
		amount := 1
		if i < len(prod.ProductAmounts) {
			amount = int(prod.ProductAmounts[i])
		}
		goodsPerCycle += amount
	}

	// cyclesToGrant: the whole cycles that fit the Goods headroom. Pure non-Goods output
	// (goodsPerCycle == 0) is never gated → collect all. Otherwise grant the whole output
	// if it fits, else the integer whole-cycle count the headroom admits.
	var cyclesToGrant int32
	if goodsPerCycle == 0 {
		cyclesToGrant = producedCountBefore
	} else {
		headroom := witem.GoodsHeadroom(s.Store(), s.Store().Inven)
		fullGoods := int64(goodsPerCycle) * int64(producedCountBefore)
		if fullGoods <= headroom {
			cyclesToGrant = producedCountBefore
		} else {
			cyclesToGrant = int32(headroom / int64(goodsPerCycle))
		}
	}

	// Storage too full to admit even one whole Goods cycle → reject, no state change (the
	// client mirrors this gate to avoid a doomed request). This is now the ONLY all-or-
	// nothing case; one cycle fitting yields a partial grant instead of a whole rejection.
	if cyclesToGrant <= 0 {
		rtutil.JsonSerr(c, serr.CodeStorageCapacityExceeded)
		return
	}

	// Build the grant diff + the GetItem accumulation over the SAME cyclesToGrant cycles.
	// IncItemGroupToDiff puts the amount in FItem.Amount, the identity in FItem.Row. The
	// trackDiff rides the same tx as the grant (GO_RULE.md §GetItem Accumulation), keyed on
	// the GRANTED product ItemNos with the actually-granted amount (the PRE-mutation
	// snapshot: producedCountBefore drives cyclesToGrant, never the post-decrement count).
	itemDiff := genv.NewItemDiff()
	trackDiff := genv.NewTrackDiff()
	for i, productRow := range prod.ProductItemNosRows {
		if productRow == nil {
			continue
		}
		amount := 1
		if i < len(prod.ProductAmounts) {
			amount = int(prod.ProductAmounts[i])
		}
		grantAmount := amount * int(cyclesToGrant)
		if grantAmount <= 0 {
			continue
		}
		witem.IncItemGroupToDiff(s, &genv.FItem{
			Row:    productRow,
			Amount: grantAmount,
		}, itemDiff)
		wtrack.AccumulateToDiff(s, cms.TrackingTypeGetItem, grantAmount, int(productRow.No), 0, trackDiff)
	}

	// User-exp fold (xp-level plan Step 2a / AC-A2/A4/A5/A7/A8). Exp is granted as the single
	// ExpItemNo vault item via the SAME item-grant pipeline the products ride (witem.IncItemGroupToDiff
	// into the SAME itemDiff), so it persists, applies to memory, and reaches the L2C ItemDiff for free.
	// It uses the SAME storage-clamped cyclesToGrant the products use (zero cycles → zero exp), and is
	// non-Goods so it never feeds goodsPerCycle / the clamp. It is DELIBERATELY excluded from
	// wtrack.AccumulateToDiff (exp is not a GetItem-tracked acquisition — AC-A5). No exp item defined
	// (ExpItemNo invalid) grants nothing and does not error (AC-A8).
	if !cms.ExpItemNo.IsInvalid() {
		expAmount := facilityExpPerCycle(prod.DurationSec) * int64(cyclesToGrant)
		if expAmount > 0 {
			if expRow, ok := cms.Item[cms.ExpItemNo]; ok && expRow != nil {
				witem.IncItemGroupToDiff(s, &genv.FItem{
					Row: expRow,
					// int(expAmount): int64→int downcast — safe, int is 64-bit on the amd64 server.
					Amount: int(expAmount),
				}, itemDiff)
			}
		}
	}

	// produced_count remainder + produced_production_no resync (mirrors
	// handleGetAllProducedItems): fully collected → 0 + resync to the active recipe
	// (production_no, 0 when stopped); partially collected → integer leftover + KEEP the
	// sticky produced_production_no (it still has output of that recipe).
	newProducedCount := producedCountBefore - cyclesToGrant
	newProducedProductionNo := f.ProducedProductionNo
	if newProducedCount == 0 {
		newProducedProductionNo = f.ProductionNo
	}

	// NOTE: no witem.ValidateOptionalDiff here — the headroom clamp above guarantees the
	// granted Goods total never pushes used over capacity (the partial-fill invariant the
	// batch handler also relies on), so riding the all-or-nothing gate would defeat it.
	//
	// Per-item MaxAmount backstop: the headroom clamp reasons only about the STORAGE total —
	// the per-item cap is enforced inside the grant pipeline (finalizeItemActionInc), which
	// on overflow kills that item's action and records it in OverflowItems. The save/apply
	// loops SKIP a dead action, so without this check the produced_count decrement below
	// would still commit while the killed grant silently vanishes — permanent output loss.
	// Reject with the same code ValidateDiff maps OverflowItems to, decrementing nothing.
	if len(itemDiff.OverflowItems) > 0 {
		rtutil.JsonSerr(c, serr.CodeItemLimitExceeded)
		return
	}

	// Part D (users.level shadow) — detect a level change from the Exp fold BEFORE
	// ApplyToInventory (the detector reads the OLD Exp total from memory) and thread the
	// result into the tx-owning Save so it commits in the same tx as the grant.
	var userLevel *int32
	if lv, changed := witem.UserLevelDeltaFromDiff(s.Store().Inven, itemDiff); changed {
		userLevel = &lv
	}

	if err := wdb.SaveFacilityGetProducedItems(s.UserId(), packet.FacilityId, newProducedCount, newProducedProductionNo, itemDiff, trackDiff, userLevel); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeFacilitySaveFailed, err)
		return
	}

	// Apply the grant to the in-memory inventory.
	witem.ApplyToInventory(s, itemDiff)

	// Memory mirror: produced_count remainder, produced_production_no resynced/kept;
	// production_no + clock preserved (matches SaveFacilityGetProducedItems, AC-GP3).
	f.ProducedCount = newProducedCount
	f.ProducedProductionNo = newProducedProductionNo

	// Track accumulation applied to memory only after tx success.
	wtrack.ApplyTrackDiff(s, trackDiff)

	out := &l2c.FFacilityGetProducedItems{
		Facility: wfacility.ToProtoFacility(f),
		ItemDiff: witem.ItemDiffToProtoItems(s, itemDiff),
	}
	// 변경분이 있을 때만 동봉 — 변경 없으면 비워 두어 클라가 스킵한다.
	if trackDiff.HasChange() {
		out.TrackDiff = genv.ToProtoTrackDiff(trackDiff)
	}

	c.JSON(http.StatusOK, out)
}
