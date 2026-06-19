using FS1.Backend;
using FS1.Cms;
using FS1.Models;
using FS1.Network.Core;

namespace FS1.ViewModels.Main
{
    /// <summary>
    /// Builds a fresh <see cref="ProductionPopupViewModel"/> for a given facility.
    /// View construction stays out of VContainer — the factory injects the shared
    /// stores / provider / backend once, and the popup view requests a new VM whenever
    /// it opens or the locale changes.
    /// </summary>
    public sealed class ProductionPopupViewModelFactory
    {
        private readonly IFacilityStore facilityStore;
        private readonly ICmsProvider cms;
        private readonly ICrewStore crewStore;
        private readonly IFacilityBackend facilityBackend;
        private readonly IItemStore itemStore;
        private readonly IFleetStore fleetStore;
        private readonly IGameClock clock;

        public ProductionPopupViewModelFactory(
            IFacilityStore facilityStore,
            ICmsProvider cms,
            ICrewStore crewStore,
            IFacilityBackend facilityBackend,
            IItemStore itemStore,
            IFleetStore fleetStore,
            IGameClock clock)
        {
            this.facilityStore = facilityStore;
            this.cms = cms;
            this.crewStore = crewStore;
            this.facilityBackend = facilityBackend;
            this.itemStore = itemStore;
            this.fleetStore = fleetStore;
            this.clock = clock;
        }

        public ProductionPopupViewModel Create(FacilityId facilityId)
        {
            var vm = new ProductionPopupViewModel();
            vm.Initialize(
                facilityId, facilityStore, cms, crewStore, facilityBackend, itemStore, fleetStore, clock);
            return vm;
        }
    }
}
