using FS1.Cms;
using FS1.Models;

namespace FS1.ViewModels.Main
{
    /// <summary>
    /// Builds a fresh <see cref="ProductionPopupViewModel"/> for a given facility.
    /// View construction stays out of VContainer — the factory injects the
    /// shared store/provider once, and the popup view requests a new VM
    /// whenever it opens or the locale changes.
    /// </summary>
    public sealed class ProductionPopupViewModelFactory
    {
        private readonly IFacilityStore facilityStore;
        private readonly ICmsProvider cms;

        public ProductionPopupViewModelFactory(IFacilityStore facilityStore, ICmsProvider cms)
        {
            this.facilityStore = facilityStore;
            this.cms = cms;
        }

        public ProductionPopupViewModel Create(FacilityId facilityId)
        {
            var vm = new ProductionPopupViewModel();
            vm.Initialize(facilityId, facilityStore, cms);
            return vm;
        }
    }
}
