using System;
using System.Collections.Generic;
using FS1.Cms;
using FS1.Core.Base;
using FS1.Network;
using VContainer.Unity;

namespace FS1.Models.Application
{
    /// <summary>
    /// Read surface for the harvest-all ("모두 획득") button RedDot badge: true while at least one
    /// placed facility has settled, collectable production output waiting. Display-only derived
    /// state; nothing mutates it from outside.
    /// </summary>
    public interface IHarvestAllRedDotChecker
    {
        IReadOnlyReactiveProperty<bool> IsRedDotVisible { get; }
    }

    /// <summary>
    /// Derived display-state computer for the harvest-all RedDot. Parallel to
    /// HomesteadOceanButtonRedDotChecker (its sibling medal on the homestead nav row): a small
    /// entry-point singleton (Initialize-subscribe, IDisposable) that reacts to FacilityStore
    /// events and recomputes a single bool. The badge derivation needs to iterate the facility
    /// cache, which the layer-placement decision keeps out of MainViewModel — the ViewModel just
    /// delegates the read member; HomesteadBottomButtonsSection toggles a class.
    ///
    /// "Harvestable" mirrors what getAllProducedItems (harvest-all) actually collects: a facility
    /// that is placed (State >= Placed), has accrued output (ProducedCount > 0), and whose accrued
    /// output belongs to a real recipe (ProducedProductionNo != 0). The go server/localbackend authority
    /// already settled elapsed time into ProducedCount — and FacilityProductionTicker fires that
    /// settle ~every second while in the homestead scene, each settle raising FacilityUpdated — so
    /// the cached count IS the collectable amount and this event-driven recompute stays fresh with
    /// no clock math or timer of its own.
    /// </summary>
    public sealed class HarvestAllRedDotChecker
        : IHarvestAllRedDotChecker, IInitializable, IDisposable
    {
        private readonly IFacilityStore facilityStore;

        private readonly ReactiveProperty<bool> isRedDotVisible = new ReactiveProperty<bool>();

        public IReadOnlyReactiveProperty<bool> IsRedDotVisible => isRedDotVisible;

        public HarvestAllRedDotChecker(IFacilityStore facilityStore)
        {
            this.facilityStore = facilityStore;
        }

        // DI_GUIDE Rule 3/4: event subscription is a side effect, so it lives in
        // IInitializable.Initialize (RegisterEntryPoint calls this right after container build),
        // not in the constructor. Both events are needed: Loaded fires on the full FacilityStatus
        // reload (login) and FacilityUpdated on every subsequent mutation (incl. the ticker's
        // per-cycle settle and the harvest-all batch drain).
        public void Initialize()
        {
            facilityStore.Loaded += Reevaluate;
            facilityStore.FacilityUpdated += Reevaluate;
            Reevaluate();
        }

        public void Dispose()
        {
            facilityStore.Loaded -= Reevaluate;
            facilityStore.FacilityUpdated -= Reevaluate;
            isRedDotVisible.Dispose();
        }

        private void Reevaluate()
        {
            bool hasAny = false;
            IReadOnlyList<Facility> facilities = facilityStore.Facilities;
            for (int i = 0; i < facilities.Count; i++)
            {
                Facility facility = facilities[i];
                if (facility.State >= EFacilityState.Placed
                    && facility.ProducedCount > 0
                    && facility.ProducedProductionNo.Value != 0)
                {
                    hasAny = true;
                    break;
                }
            }
            isRedDotVisible.Value = hasAny;
        }
    }
}
