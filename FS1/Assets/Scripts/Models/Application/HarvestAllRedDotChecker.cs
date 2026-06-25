using System;
using System.Collections.Generic;
using FS1.Cms;
using FS1.Core.Base;
using FS1.Network;
using VContainer.Unity;

namespace FS1.Models.Application
{
    /// <summary>
    /// Read surface for the harvest-all ("모두 획득") button RedDot badge: true while pressing
    /// 모두 획득 would actually collect at least one item. Display-only derived state; nothing
    /// mutates it from outside.
    /// </summary>
    public interface IHarvestAllRedDotChecker
    {
        IReadOnlyReactiveProperty<bool> IsRedDotVisible { get; }
    }

    /// <summary>
    /// Derived display-state computer for the harvest-all RedDot. Parallel to
    /// HomesteadOceanButtonRedDotChecker (its sibling medal on the homestead nav row): a small
    /// entry-point singleton (Initialize-subscribe, IDisposable) that reacts to FacilityStore /
    /// ItemStore events and recomputes a single bool. The badge derivation needs to iterate the
    /// facility cache, which the layer-placement decision keeps out of MainViewModel — the
    /// ViewModel just delegates the read member; HomesteadBottomButtonsSection toggles a class.
    ///
    /// "Harvestable" mirrors what getAllProducedItems (harvest-all) actually collects: a facility
    /// that is placed (State >= Placed), has accrued output (ProducedCount > 0), and whose accrued
    /// output belongs to a real recipe (ProducedProductionNo != 0). The go server/localbackend authority
    /// already settled elapsed time into ProducedCount — and FacilityProductionTicker fires that
    /// settle ~every second while in the homestead scene, each settle raising FacilityUpdated — so
    /// the cached count IS the collectable amount and this event-driven recompute stays fresh with
    /// no clock math or timer of its own.
    ///
    /// Storage-full suppression — mirrors harvest-all's AC-10. getAllProducedItems is a partial
    /// fill (claim-what-fits): it greedily spends the placed storage's Goods headroom in
    /// facility_id order and grants only the whole cycles that fit, but ONLY rejects with
    /// StorageCapacityExceeded when it could grant NOTHING at all (route/facility/get_all_produced_items.go
    /// AC-10 / localbackend GetAllProducedItemsAsync). So the badge must reflect "would this press
    /// collect anything?", not merely "is output waiting?": when the warehouse is full enough that
    /// no facility's Goods output fits AND no facility produces pure non-Goods output, pressing
    /// 모두 획득 would only toast the storage-full error, so the RedDot is suppressed.
    ///
    /// Existence test (NOT a full fill simulation): a facility whose Goods output cannot fit even
    /// one cycle consumes ZERO headroom on the server's frontier path (integer division floors to
    /// 0, remainingGoodsRoom unchanged) and does not break the walk, so headroom is preserved for
    /// later facilities. Therefore "the aggregate grant is > 0" is exactly "∃ eligible facility
    /// whose output would grant ≥ 1 cycle when tested against the INITIAL headroom" — facility
    /// order is irrelevant to that existence, so each facility is tested independently here:
    ///   - pure non-Goods output (goodsPerCycle == 0) → always grants (never gated) → visible;
    ///   - else goodsPerCycle <= headroom → at least one whole cycle fits → visible.
    /// Headroom = max(0, placed storage Capacity − held Goods total), the same two terms the
    /// authority's GoodsHeadroom compares (ProductionPopupViewModel.GetCollectBlockKey mirrors the
    /// single-facility cap the same way). ItemsChanged is subscribed alongside the facility events
    /// because the held-Goods total (and thus headroom) shifts as the warehouse fills/drains.
    /// </summary>
    public sealed class HarvestAllRedDotChecker
        : IHarvestAllRedDotChecker, IInitializable, IDisposable
    {
        private readonly IFacilityStore facilityStore;
        private readonly IItemStore itemStore;
        private readonly ICmsProvider cms;

        private readonly ReactiveProperty<bool> isRedDotVisible = new ReactiveProperty<bool>();

        public IReadOnlyReactiveProperty<bool> IsRedDotVisible => isRedDotVisible;

        public HarvestAllRedDotChecker(
            IFacilityStore facilityStore, IItemStore itemStore, ICmsProvider cms)
        {
            this.facilityStore = facilityStore;
            this.itemStore = itemStore;
            this.cms = cms;
        }

        // DI_GUIDE Rule 3/4: event subscription is a side effect, so it lives in
        // IInitializable.Initialize (RegisterEntryPoint calls this right after container build),
        // not in the constructor. Three events: Loaded fires on the full FacilityStatus reload
        // (login), FacilityUpdated on every subsequent facility mutation (incl. the ticker's
        // per-cycle settle, the harvest-all batch drain, and storage placement/level-up which
        // changes Capacity), and ItemsChanged when the held-Goods total moves (which shifts the
        // storage headroom the badge now depends on).
        public void Initialize()
        {
            facilityStore.Loaded += Reevaluate;
            facilityStore.FacilityUpdated += Reevaluate;
            itemStore.ItemsChanged += Reevaluate;
            Reevaluate();
        }

        public void Dispose()
        {
            facilityStore.Loaded -= Reevaluate;
            facilityStore.FacilityUpdated -= Reevaluate;
            itemStore.ItemsChanged -= Reevaluate;
            isRedDotVisible.Dispose();
        }

        private void Reevaluate()
        {
            // Goods headroom = max(0, placed storage Capacity − held Goods), the GoodsHeadroom
            // term the harvest-all clamp spends. 0 when no storage is placed (or its level row is
            // missing) — the same source ProductionPopupViewModel.GetCollectBlockKey reads.
            long headroom = 0;
            int? level = facilityStore.PlacedStorageLevel;
            if (level != null)
            {
                CmsStorageLevelRow storageRow = cms.GetStorageLevel(level.Value);
                if (storageRow != null)
                {
                    headroom = storageRow.Capacity - itemStore.GoodsAmountSum;
                }
            }
            if (headroom < 0)
            {
                headroom = 0;
            }

            bool hasAny = false;
            IReadOnlyList<Facility> facilities = facilityStore.Facilities;
            for (int i = 0; i < facilities.Count; i++)
            {
                Facility facility = facilities[i];
                if (facility.State < EFacilityState.Placed
                    || facility.ProducedCount <= 0
                    || facility.ProducedProductionNo.Value == 0)
                {
                    continue;
                }
                if (WouldGrantSomething(facility, headroom))
                {
                    hasAny = true;
                    break;
                }
            }
            isRedDotVisible.Value = hasAny;
        }

        // True when collecting this facility's settled output would grant at least one cycle's
        // worth, tested against `headroom` (the INITIAL Goods headroom — see the class comment for
        // why per-facility independence against the initial value is exact). Pure non-Goods output
        // (goodsPerCycle == 0) is never gated by storage and always grants. Otherwise its Goods
        // cost per cycle must fit the headroom for at least one whole cycle. Mirrors the harvest-all
        // handler's per-facility cyclesToGrant decision (default-to-1 for a missing ProductAmount,
        // pinned to get_all_produced_items.go).
        private bool WouldGrantSomething(Facility facility, long headroom)
        {
            CmsProductionRow production = cms.GetProduction(facility.ProducedProductionNo);
            if (production == null)
            {
                return false;
            }
            List<CmsItemRow> rows = production.ProductItemNosRows;
            if (rows == null)
            {
                return false;
            }

            int amountCount = production.ProductAmounts?.Count ?? 0;
            long goodsPerCycle = 0;
            bool hasNonGoods = false;
            for (int i = 0; i < rows.Count; i++)
            {
                CmsItemRow row = rows[i];
                if (row == null)
                {
                    continue;
                }
                int amount = i < amountCount ? production.ProductAmounts[i] : 1;
                if (row.ItemType == EItemType.Goods)
                {
                    goodsPerCycle += amount;
                }
                else
                {
                    hasNonGoods = true;
                }
            }

            // Pure non-Goods output never consumes storage → always collectable.
            if (goodsPerCycle == 0)
            {
                return hasNonGoods;
            }
            // A Goods cycle fits iff its per-cycle cost is within the headroom.
            return goodsPerCycle <= headroom;
        }
    }
}
