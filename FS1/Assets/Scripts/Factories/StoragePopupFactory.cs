using System.Linq;
using FS1.Cms;
using FS1.Models;
using FS1.Network;
using FS1.Views.Storage;

namespace FS1.Factories
{
    /// <summary>
    /// Single gate for "which facilities open the 창고(storage) popup": only a facility whose CMS
    /// row is <see cref="EFacilityType.Storage"/> opens it — clicking any other facility type is a
    /// no-op. Mirrors <see cref="ProductionPopupFactory"/> / <see cref="GoverPopupFactory"/>; all
    /// three self-gate, so a caller (OceanHud / HomesteadHud) can invoke every factory on the same
    /// facility click and only the matching type opens.
    ///
    /// The storage popup itself takes no per-open argument, so this factory does not own the view —
    /// it reuses the existing parameterless <see cref="PopupFactory{StoragePopupView}"/> (the same
    /// open mechanism <c>MainViewModel.OnStorageClicked</c> uses), just adding the type gate for the
    /// world-click entry point.
    /// </summary>
    public sealed class StoragePopupFactory
    {
        private readonly PopupFactory<StoragePopupView> popupFactory;
        private readonly IFacilityStore facilityStore;
        private readonly ICmsProvider cms;

        public StoragePopupFactory(
            PopupFactory<StoragePopupView> popupFactory,
            IFacilityStore facilityStore,
            ICmsProvider cms)
        {
            this.popupFactory = popupFactory;
            this.facilityStore = facilityStore;
            this.cms = cms;
        }

        public void Open(FacilityId facilityId)
        {
            if (!IsStorageFacility(facilityId))
            {
                return;
            }
            popupFactory.Open();
        }

        // True only when the clicked facility exists and its CMS row is a Storage facility. An
        // unknown facility or a missing CMS row resolves to false (no popup) rather than throwing.
        private bool IsStorageFacility(FacilityId facilityId)
        {
            Facility facility = facilityStore.Facilities
                .FirstOrDefault(f => f.Id.Value == facilityId.Value);
            if (facility == null)
            {
                return false;
            }
            CmsFacilityRow row = cms.GetFacility(facility.No);
            return row != null && row.FacilityType == EFacilityType.Storage;
        }
    }
}
