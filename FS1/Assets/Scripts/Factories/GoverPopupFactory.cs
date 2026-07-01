using System.Linq;
using FS1.Cms;
using FS1.Models;
using FS1.Network;
using FS1.Views.Homestead;
using VContainer;
using VContainer.Unity;

namespace FS1.Factories
{
    /// <summary>
    /// Owns the lazily-instantiated GoverPopupView prefab and is the single gate for "which
    /// facilities open the 공관 tile-expansion popup": only a facility whose CMS row is
    /// <see cref="EFacilityType.Gover"/> opens it — clicking any other facility type is a no-op.
    /// Mirrors <see cref="ProductionPopupFactory"/>; both factories self-gate, so a caller can
    /// safely invoke both on the same facility click and only the matching type opens.
    /// </summary>
    public sealed class GoverPopupFactory
    {
        private readonly IObjectResolver resolver;
        private readonly GoverPopupView prefab;
        private readonly IFacilityStore facilityStore;
        private readonly ICmsProvider cms;
        private GoverPopupView cachedView;

        public GoverPopupFactory(
            IObjectResolver resolver,
            GoverPopupView prefab,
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
            if (!IsGoverFacility(facilityId))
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

        // True only when the clicked facility exists and its CMS row is a Gover facility. An
        // unknown facility or a missing CMS row resolves to false (no popup) rather than throwing.
        private bool IsGoverFacility(FacilityId facilityId)
        {
            Facility facility = facilityStore.Facilities
                .FirstOrDefault(f => f.Id.Value == facilityId.Value);
            if (facility == null)
            {
                return false;
            }
            CmsFacilityRow row = cms.GetFacility(facility.No);
            return row != null && row.FacilityType == EFacilityType.Gover;
        }
    }
}
