using System.Linq;
using FS1.Cms;
using FS1.Models;
using FS1.Network;
using FS1.Views.Shipyard;

namespace FS1.Factories
{
    /// <summary>
    /// Single gate for "which facilities open the 조선소(shipyard) popup": only a facility whose CMS
    /// row is <see cref="EFacilityType.Shipyard"/> opens it — clicking any other facility type is a
    /// no-op. Mirrors <see cref="StoragePopupFactory"/> / <see cref="ProductionPopupFactory"/> /
    /// <see cref="GoverPopupFactory"/>; all self-gate, so a caller (HomesteadHud) can invoke every
    /// factory on the same facility click and only the matching type opens.
    ///
    /// The shipyard popup takes no per-open argument (there is one shipyard per user — the shipyard
    /// snapshot rides FleetStatus, not a facility instance), so this factory does not own the view —
    /// it reuses the parameterless <see cref="PopupFactory{ShipyardPopupView}"/>, just adding the
    /// type gate for the world-click entry point. The clicked FacilityId is discarded after the gate.
    /// </summary>
    public sealed class ShipyardPopupFactory
    {
        private readonly PopupFactory<ShipyardPopupView> popupFactory;
        private readonly IFacilityStore facilityStore;
        private readonly ICmsProvider cms;

        public ShipyardPopupFactory(
            PopupFactory<ShipyardPopupView> popupFactory,
            IFacilityStore facilityStore,
            ICmsProvider cms)
        {
            this.popupFactory = popupFactory;
            this.facilityStore = facilityStore;
            this.cms = cms;
        }

        public void Open(FacilityId facilityId)
        {
            if (!IsShipyardFacility(facilityId))
            {
                return;
            }
            popupFactory.Open();
        }

        // True only when the clicked facility exists and its CMS row is a Shipyard facility. An
        // unknown facility or a missing CMS row resolves to false (no popup) rather than throwing.
        private bool IsShipyardFacility(FacilityId facilityId)
        {
            Facility facility = facilityStore.Facilities
                .FirstOrDefault(f => f.Id.Value == facilityId.Value);
            if (facility == null)
            {
                return false;
            }
            CmsFacilityRow row = cms.GetFacility(facility.No);
            return row != null && row.FacilityType == EFacilityType.Shipyard;
        }
    }
}
