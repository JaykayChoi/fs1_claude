using FS1.Core.Navigation;
using FS1.Core.UI;
using FS1.Models.Application;
using FS1.ViewModels.Port;
using UnityEngine;
using UnityEngine.UIElements;
using VContainer;

namespace FS1.Views.Port
{
    // Full-screen Trade HUD opened from PortHudView's 교역소 building tile.
    // Layout mirrors reference/claude_design/market.html (BUY + SELL split
    // panels with item rows) via market-hud-view.uss. Item rows, prices,
    // trend deltas, and event tags are hardcoded placeholders until the real
    // CMS price feed + ItemStore-driven binding lands.
    //
    // Navigation: HudManager pushes this on top of PortHudView via
    // MarketHudService.Open(); TopBar's X button calls MarketHudService.Close()
    // through IHudOverlayState.RequestCloseTop, which GoBacks to PortHudView.
    [RequireComponent(typeof(UIDocument))]
    public sealed class MarketHudView : HudViewBase
    {
        private MarketHudViewModel viewModel;
        private IMarketHudService marketHudService;

        [Inject]
        public void Construct(MarketHudViewModel viewModel, IMarketHudService marketHudService)
        {
            this.viewModel = viewModel;
            this.marketHudService = marketHudService;
        }

        // Hide the root in Awake (before UIDocument's first frame paint) to
        // avoid a one-frame flash at default display:Flex on the initial
        // gameplay-scene load.
        protected override void Awake()
        {
            base.Awake();
            root.style.display = DisplayStyle.None;
        }

        private void Start()
        {
            // BUY + SELL ScrollViews — UI Toolkit does NOT mouse-drag-to-scroll
            // natively; the project's ScrollViewDragScroll helper installs the
            // pointer-capture + threshold + clamping handlers per UI_TOOLKIT.md
            // §3. Without this, only mouse wheel and scrollbar drag work — a
            // regression vs the rest of the HUD ScrollViews (rank list, build
            // catalog, production recipes).
            var buyList = root.Q<ScrollView>("market-hud__buy-list");
            if (buyList != null)
            {
                ScrollViewDragScroll.Enable(buyList, ScrollAxis.Vertical);
            }
            var sellList = root.Q<ScrollView>("market-hud__sell-list");
            if (sellList != null)
            {
                ScrollViewDragScroll.Enable(sellList, ScrollAxis.Vertical);
            }
        }

        protected override void OnEnterHud(object shortcut)
        {
            // No internal state to restore.
        }

        protected override object OnLeaveHud()
        {
            return null;
        }

        // ESC / system back routes through HudManager.HandleBackButton, which
        // calls OnBackRequested before falling through to GoBack. Closing
        // through MarketHudService keeps marketHudState.IsActive AND the
        // HudOverlayState stack in sync with the navigation stack — without
        // this override, GoBack would hide the View but leave IsActive=true,
        // corrupting the overlay-stack contract.
        public override bool OnBackRequested()
        {
            marketHudService.Close();
            return true;
        }
    }
}
