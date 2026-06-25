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
	"fs1/proto/co"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"
	"slices"

	"github.com/gin-gonic/gin"
)

// handleGetAllProducedItems implements POST /secure/facility/getAllProducedItems
// (the "모두 획득" / harvest-all button). It collects the settled output of EVERY
// eligible placed facility in one round trip — the batch counterpart of the
// single-facility handleGetProducedItems.
//
// It borrows mail_receive_all.go's batch skeleton (load all → filter → accumulate →
// ONE hook → ONE response) but DELIBERATELY deviates from its per-unit independent
// transaction model: receiveAll keeps each mail's grant independent so one
// over-capacity mail cannot block the batch; harvest-all instead WANTS a single
// combined storage clamp across the aggregate (partial fill), so it uses ONE
// combined-clamp tx and does NOT replicate the per-mail loop.
//
// Storage overflow = item-count partial fill realised at FACILITY-CYCLE granularity
// (produced_count is a whole-cycle integer, so a fill cannot land mid-cycle). The
// storage gate is a single net-Goods-total scalar (witem.GoodsHeadroom), so only
// Goods-typed products consume capacity; non-Goods products (Material/Money/Exp) are
// ALWAYS granted in full, mirroring the single-facility path where ValidateOptionalDiff
// passes non-Goods unconditionally. Facilities are walked facility_id ASCENDING: each
// is granted fully if its whole Goods output fits, else it is the frontier facility
// (granted only the whole cycles that fit, produced_count decremented to the exact
// integer leftover). The walk does NOT hard-break at the frontier — a later facility
// producing ONLY non-Goods is still fully collected (non-Goods never consume room).
//
// The request carries no fields (mirror mail_receive_all.go) so there is NO
// ShouldBindJSON. It fires the GetItem accumulation hook ONCE over the aggregated
// granted items (GO_RULE.md §GetItem Accumulation Hook).
//
// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalFacilityBackend.cs#GetAllProducedItemsAsync — change both sides
// SERVER-PARITY (INTENTIONAL DIVERGENCE): batch harvest-all does NOT ride witem.ValidateOptionalDiff
// (all-or-nothing) — it headroom-clamps a partial fill at facility-cycle granularity instead. The
// localbackend twin (GetAllProducedItemsAsync) mirrors this: it skips the per-no CheckCanInc cap.
func handleGetAllProducedItems(c *gin.Context) {
	s := session.Default(c)

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	facility := s.Store().Facility

	// facility_id ascending — deterministic frontier order, identical to the localbackend
	// LocalFacilityBackend authority and matching LoadFacility's ORDER BY facility_id.
	ids := make([]cms.FFacilityId, 0, len(facility.MapByFacilityId))
	for id := range facility.MapByFacilityId {
		ids = append(ids, id)
	}
	slices.Sort(ids)

	// eligible holds one harvestable facility plus the per-facility values resolved
	// once in the filter pass: the sticky recipe, the PRE-mutation produced_count
	// (load-bearing — see the snapshot note below), and goodsPerCycle (sum of this
	// recipe's Goods product amounts, the per-cycle capacity cost).
	type eligible struct {
		f                   *genv.FFacilityItem
		prod                *cms.FProductionRow
		producedCountBefore int32
		goodsPerCycle       int
	}

	var elig []eligible
	for _, id := range ids {
		f := facility.MapByFacilityId[id]
		// Same gate as handleGetProducedItems: placed, has output, valid sticky recipe.
		// An ineligible facility is silently skipped and never aborts the batch.
		if f.State != cms.FacilityStatePlaced {
			continue
		}
		if f.ProducedCount <= 0 {
			continue
		}
		if f.ProducedProductionNo == 0 {
			continue
		}
		prod, ok := cms.Production[f.ProducedProductionNo]
		if !ok {
			continue
		}

		// goodsPerCycle: capacity cost of one production cycle. Non-Goods products
		// add nothing (they are ungated). A short/missing ProductAmounts defaults to 1
		// (PINNED to get_produced_items.go:100 and the localbackend mirror).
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

		elig = append(elig, eligible{
			f:                   f,
			prod:                prod,
			producedCountBefore: f.ProducedCount, // snapshot BEFORE any mutation (see below).
			goodsPerCycle:       goodsPerCycle,
		})
	}

	// AC-9: nothing collectable across all facilities → toast, no popup.
	if len(elig) == 0 {
		rtutil.JsonSerr(c, serr.CodeFacilityNothingToCollect)
		return
	}

	// CRITICAL (same reason as get_produced_items.go:73): producedCountBefore was
	// captured BEFORE the save/memory-mirror below decrements produced_count, and the
	// GetItem hook silently SKIPS items with Amount<=0. Both the grant diff and the
	// hook key on the snapshot, never on the post-decrement value.

	// Goods headroom is a single scalar (the gate has no per-item notion). We spend it
	// greedily in facility_id order: earlier facilities fill first, the frontier
	// facility takes whole cycles that fit, later facilities get only what room remains
	// (and pure-non-Goods facilities always fully collect).
	remainingGoodsRoom := witem.GoodsHeadroom(s.Store(), s.Store().Inven)

	itemDiff := genv.NewItemDiff()         // aggregated grant applied to inventory.
	trackDiff := genv.NewTrackDiff()       // aggregated GetItem accumulation, riding the same tx.
	saveRows := make([]wdb.FFacilityGetAllRow, 0, len(elig))
	touched := make([]*genv.FFacilityItem, 0, len(elig))

	for _, e := range elig {
		// cyclesToGrant: how many of this facility's producedCountBefore cycles fit.
		var cyclesToGrant int32
		if e.goodsPerCycle == 0 {
			// Pure non-Goods output: never gated, always fully collected. goodsPerCycle
			// is 0 here so the frontier division below is never reached (no div-by-zero).
			cyclesToGrant = e.producedCountBefore
		} else {
			fullGoods := int64(e.goodsPerCycle) * int64(e.producedCountBefore)
			if fullGoods <= remainingGoodsRoom {
				// Whole output fits.
				cyclesToGrant = e.producedCountBefore
				remainingGoodsRoom -= fullGoods
			} else {
				// Frontier facility: grant only the whole cycles that fit (integer
				// division → exact whole-cycle remainder). Do NOT break — a later
				// pure-non-Goods facility must still collect.
				cycles := remainingGoodsRoom / int64(e.goodsPerCycle)
				cyclesToGrant = int32(cycles)
				remainingGoodsRoom -= cycles * int64(e.goodsPerCycle)
			}
		}

		// Zero cycles fit (Goods didn't fit and there is no non-Goods output): leave the
		// facility entirely untouched, keep its produced_count for a later collect.
		if cyclesToGrant <= 0 {
			continue
		}

		// Build this facility's grant for cyclesToGrant cycles. Each product (Goods or
		// non-Goods) grants amount*cyclesToGrant; default-to-1 PINNED to the single
		// handler + the localbackend mirror.
		for i, productRow := range e.prod.ProductItemNosRows {
			if productRow == nil {
				continue
			}
			amount := 1
			if i < len(e.prod.ProductAmounts) {
				amount = int(e.prod.ProductAmounts[i])
			}
			grantAmount := amount * int(cyclesToGrant)
			if grantAmount <= 0 {
				continue
			}
			witem.IncItemGroupToDiff(s, &genv.FItem{Row: productRow, Amount: grantAmount}, itemDiff)
			// Aggregate the GetItem accumulation into the one trackDiff (keyed on the
			// granted product ItemNo with the actually-granted amount) — committed in the
			// SAME tx as the grant below, not a separate post-commit hook.
			wtrack.AccumulateToDiff(s, cms.TrackingTypeGetItem, grantAmount, int(productRow.No), 0, trackDiff)
		}

		// produced_count remainder + produced_production_no resync (mirrors the single
		// handler): fully collected → 0 + resync to active recipe; partially collected
		// (frontier) → integer leftover + keep the sticky recipe (still has output).
		newProducedCount := e.producedCountBefore - cyclesToGrant
		newProducedProductionNo := e.f.ProducedProductionNo
		if newProducedCount == 0 {
			newProducedProductionNo = e.f.ProductionNo
		}

		saveRows = append(saveRows, wdb.FFacilityGetAllRow{
			FacilityId:              e.f.Id,
			NewProducedCount:        newProducedCount,
			NewProducedProductionNo: newProducedProductionNo,
		})
		touched = append(touched, e.f)
	}

	// AC-10: storage was too full to admit even one whole Goods cycle and no facility
	// produced pure non-Goods → nothing granted → storage-cap toast, no popup, no save.
	if len(saveRows) == 0 {
		rtutil.JsonSerr(c, serr.CodeStorageCapacityExceeded)
		return
	}

	// ONE combined batch save (items before facilities — lock order). The headroom
	// clamp above guarantees the granted Goods total never pushes used over capacity,
	// so we do NOT separately ride witem.ValidateOptionalDiff (which is all-or-nothing
	// and would defeat the partial fill); the gate's invariant is honored by construction.
	if err := wdb.SaveFacilityGetAllProducedItems(s.UserId(), saveRows, itemDiff, trackDiff); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeFacilitySaveFailed, err)
		return
	}

	// Apply the aggregated grant to the in-memory inventory.
	witem.ApplyToInventory(s, itemDiff)

	// Memory mirror (GO_RULE step 5): each harvested facility's produced_count +
	// produced_production_no, matching what the batch save wrote.
	for _, r := range saveRows {
		if f, ok := facility.MapByFacilityId[r.FacilityId]; ok {
			f.ProducedCount = r.NewProducedCount
			f.ProducedProductionNo = r.NewProducedProductionNo
		}
	}

	// Track accumulation (aggregated over all harvested products) applied to memory only
	// after tx success — it was committed in the same batch above.
	wtrack.ApplyTrackDiff(s, trackDiff)

	facilitiesOut := make([]co.FFacility, 0, len(touched))
	for _, f := range touched {
		facilitiesOut = append(facilitiesOut, wfacility.ToProtoFacility(f))
	}

	out := &l2c.FFacilityGetAllProducedItems{
		Facilities: facilitiesOut,
		ItemDiff:   witem.ItemDiffToProtoItems(s, itemDiff),
	}
	// 변경분이 있을 때만 동봉 — 변경 없으면 비워 두어 클라가 스킵한다.
	if trackDiff.HasChange() {
		out.TrackDiff = genv.ToProtoTrackDiff(trackDiff)
	}

	c.JSON(http.StatusOK, out)
}
