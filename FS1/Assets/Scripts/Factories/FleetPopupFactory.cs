using FS1.Cms;
using FS1.ViewModels.Fleet;
using FS1.Views.Fleet;

namespace FS1.Factories
{
    /// <summary>
    /// Opens the 함대 편성(FleetPopup) popup, optionally focused on a specific ship. Mirrors
    /// <see cref="ShipyardPopupFactory"/> but is parameterized: <see cref="Open"/> takes an optional
    /// <see cref="ShipId"/> so a homestead ship click can open the popup already showing that ship's
    /// detail (and its owning tab), while the HUD 함대 button opens it with no focus (the last
    /// selection / a fresh default).
    ///
    /// Like the Shipyard trio there is one FleetPopup per user, so this reuses the parameterless
    /// <see cref="PopupFactory{FleetPopupView}"/> for the instantiate/cache/open, and injects the
    /// singleton <see cref="FleetPopupViewModel"/> only to apply the focus AFTER the popup opens (so
    /// the view's open-time rebuild reflects the focused ship). Registered in ProjectLifetimeScope.
    /// </summary>
    public sealed class FleetPopupFactory
    {
        private readonly PopupFactory<FleetPopupView> popupFactory;
        private readonly FleetPopupViewModel viewModel;

        public FleetPopupFactory(
            PopupFactory<FleetPopupView> popupFactory, FleetPopupViewModel viewModel)
        {
            this.popupFactory = popupFactory;
            this.viewModel = viewModel;
        }

        /// <summary>
        /// Open the popup. When <paramref name="focusShipId"/> is supplied, the popup focuses that
        /// ship (switches to its tab + selects it); otherwise it opens with the current selection.
        /// </summary>
        public void Open(ShipId? focusShipId = null)
        {
            popupFactory.Open();
            if (focusShipId.HasValue)
            {
                viewModel.FocusShip(focusShipId.Value);
            }
        }
    }
}
