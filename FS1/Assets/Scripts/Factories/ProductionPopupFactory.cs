using System.Linq;
using FS1.Cms;
using FS1.Models;
using FS1.Network;
using FS1.Views.Main;
using VContainer;
using VContainer.Unity;

namespace FS1.Factories
{
    /// <summary>
    /// Owns the lazily-instantiated ProductionPopupView prefab. Callers (e.g.
    /// MainView) request `Open(facilityId)` and never touch Container/prefab
    /// directly. The view is cached and reused across calls.
    ///
    /// This factory is also the single gate for "which facilities show the production
    /// popup": only facilities whose CMS row is <see cref="EFacilityType.Production"/>
    /// open it — clicking any other facility type is a no-op. Centralizing the gate here
    /// means every caller of <see cref="Open"/> inherits the rule.
    /// </summary>
    public sealed class ProductionPopupFactory
    {
        private readonly IObjectResolver resolver;
        private readonly ProductionPopupView prefab;
        private readonly IFacilityStore facilityStore;
        private readonly ICmsProvider cms;
        private ProductionPopupView cachedView;

        public ProductionPopupFactory(
            IObjectResolver resolver,
            ProductionPopupView prefab,
            IFacilityStore facilityStore,
            ICmsProvider cms)
        {
            this.resolver = resolver;
            this.prefab = prefab;
            this.facilityStore = facilityStore;
            this.cms = cms;
        }

        public void Open(FacilityId facilityId)
        {
            if (!IsProductionFacility(facilityId))
            {
                return;
            }

            if (cachedView == null)
            {
                cachedView = resolver.Instantiate(prefab);
                UnityEngine.Object.DontDestroyOnLoad(cachedView.gameObject);
            }
            cachedView.OpenPopup(facilityId);
        }

        // True only when the clicked facility exists and its CMS row is a Production
        // facility. An unknown facility or a missing CMS row resolves to false (no popup)
        // rather than throwing.
        private bool IsProductionFacility(FacilityId facilityId)
        {
            Facility facility = facilityStore.Facilities
                .FirstOrDefault(f => f.Id.Value == facilityId.Value);
            if (facility == null)
            {
                return false;
            }
            CmsFacilityRow row = cms.GetFacility(facility.No);
            return row != null && row.FacilityType == EFacilityType.Production;
        }
    }
}
