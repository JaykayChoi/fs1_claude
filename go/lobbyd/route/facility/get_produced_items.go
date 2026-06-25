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
// accumulated produced_count belongs to, which survives production_no → 0): for each
// product item it grants product_amounts[i] * produced_count, then zeroes
// produced_count and resyncs produced_production_no to the active production_no
// (keeping it when production still runs, clearing to 0 when stopped). production_no
// and the clock are left untouched (AC-GP3) so a still-crewed facility keeps producing.
//
// It DOES fire the GetItem accumulation hook (this is the acquisition point —
// plan AC-GP4, GO_RULE.md §GetItem Accumulation Hook). The grant rides
// witem.ValidateOptionalDiff so the storage-capacity gate blocks an overflowing
// collect (AC-GP2) with no state change.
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

	// Build the grant diff: product_amounts[i] * producedCountBefore of each
	// product item. IncItemGroupToDiff signature is (s, src *genv.FItem, diff) —
	// the amount goes in FItem.Amount, the item identity in FItem.Row.
	itemDiff := genv.NewItemDiff()
	for i, productRow := range prod.ProductItemNosRows {
		// A short/missing ProductAmounts defaults this product's amount to 1 (matching the
		// material-side default-to-1 convention). PINNED: the localbackend
		// (LocalFacilityBackend.GetProducedItemsAsync) MUST default to 1 too — a 0 default
		// on either side grants nothing for the same short-ProductAmounts recipe and
		// diverges the two authorities. Keep both at 1.
		amount := 1
		if i < len(prod.ProductAmounts) {
			amount = int(prod.ProductAmounts[i])
		}
		grantAmount := amount * int(producedCountBefore)
		if grantAmount <= 0 {
			continue
		}
		witem.IncItemGroupToDiff(s, &genv.FItem{
			Row:    productRow,
			Amount: grantAmount,
		}, itemDiff)
	}

	// Storage-capacity gate (AC-GP2): an overflowing collect is rejected here with
	// CodeItemLimitExceeded and NO state change. Never discard this return value
	// (GO_RULE.md §Storage Capacity Gate). Optional variant: an all-zero grant (no
	// product rows) is tolerated rather than failing as "empty".
	if err := witem.ValidateOptionalDiff(c, s, itemDiff); err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}

	// Resync produced_production_no to the active recipe (production_no): it keeps
	// pointing at the running recipe when production is still going, and clears to 0
	// once production has stopped (production_no == 0 after a material-exhaust). The
	// produced_count just collected is the only output it was tracking, so re-anchoring
	// it now is safe.
	resyncProducedProductionNo := f.ProductionNo

	// GetItem 적립 (AC-GP4 / GO_RULE.md). Keyed on the GRANTED product ItemNos with the
	// PRE-ZERO count. Single transaction: build trackDiff over all granted products and
	// pass it into SaveFacilityGetProducedItems so the main_quests write rides the SAME
	// tx as the grant (the old post-commit wtrack.AccumulateGetItems second tx is gone);
	// memory is applied only after tx success.
	trackDiff := genv.NewTrackDiff()
	for i, productRow := range prod.ProductItemNosRows {
		amount := 1
		if i < len(prod.ProductAmounts) {
			amount = int(prod.ProductAmounts[i])
		}
		grantAmount := amount * int(producedCountBefore)
		if grantAmount <= 0 || productRow == nil {
			continue
		}
		wtrack.AccumulateToDiff(s, cms.TrackingTypeGetItem, grantAmount, int(productRow.No), 0, trackDiff)
	}

	if err := wdb.SaveFacilityGetProducedItems(s.UserId(), packet.FacilityId, resyncProducedProductionNo, itemDiff, trackDiff); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeFacilitySaveFailed, err)
		return
	}

	// Apply the grant to the in-memory inventory.
	witem.ApplyToInventory(s, itemDiff)

	// Memory mirror: produced_count cleared, produced_production_no resynced to the
	// active recipe; production_no + clock preserved (matches
	// SaveFacilityGetProducedItems, AC-GP3).
	f.ProducedCount = 0
	f.ProducedProductionNo = resyncProducedProductionNo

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
