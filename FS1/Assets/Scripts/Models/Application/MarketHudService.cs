using System;
using FS1.Core.Navigation;
using FS1.Views.Port;
using VContainer;

namespace FS1.Models.Application
{
    // Single point that mutates MarketHudState AND drives HudManager navigation.
    // Mirrors InnHudService — PortHudView's 교역소 button calls Open(), the
    // TopBar X button reaches us via IHudOverlayState.RequestCloseTop while
    // this service's entry is at the top of the stack.
    public interface IMarketHudService
    {
        void Open();
        void Close();
    }

    public sealed class MarketHudService : IMarketHudService
    {
        // CommonUI table entry shown as the TopBar title while Trade is the
        // top overlay. Owned by this feature (TopBar should never know it).
        private const string TitleTable = "CommonUI";
        private const string TitleKey = "Loc_Trade_Title";

        private readonly IMarketHudState state;
        private readonly IHudOverlayState overlay;
        private readonly HudManager hudManager;

        // Lazy resolve MarketHudView via IObjectResolver — same reason as
        // InnHudService / PortHudService: breaks the apparent View↔Service
        // cycle without requiring a View→Service Bind callback. Eager
        // Container.Resolve happens in ProjectLifetimeScope.OnSceneLoaded so
        // by the time Open() runs the View's Awake/Start have completed and
        // root is cached.
        private readonly IObjectResolver resolver;

        // Live overlay-stack entry while Trade is open; Dispose pops Trade off
        // the shared HudOverlayState. Reassigned to null on Close so repeated
        // Open ↔ Close cycles do not leak entries.
        private IDisposable overlayScope;

        public MarketHudService(
            IMarketHudState state,
            IHudOverlayState overlay,
            HudManager hudManager,
            IObjectResolver resolver)
        {
            this.state = state;
            this.overlay = overlay;
            this.hudManager = hudManager;
            this.resolver = resolver;
        }

        public void Open()
        {
            // Idempotency: a re-Open while already active is a no-op. When
            // dynamic state (item prices from CMS, search query) lands on
            // MarketHudState, refresh those non-navigational fields BEFORE
            // this early-return — mirror PortHudService.Open's
            // state.SetPortName placement so a second click can refresh data
            // without re-pushing onto the stack.
            if (state.IsActive.Value)
            {
                return;
            }

            // state.SetActive precedes overlay.Push + hudManager.NavigateTo so
            // any feature-internal subscribers of IsActive observe the new
            // value first. Synchronous today; ordering preserves the invariant
            // if OnEnterHud ever becomes async (e.g. a fade-in animation).
            state.SetActive(true);

            // Push the localized title + our Close as the on-X-click handler.
            // TopBar reads this via IHudOverlayState and never knows it's Trade.
            // Trade shows gold+gem+storage TopBar pills while open (crew is a
            // base-HUD-only context) and hides all shared chrome
            // (HudChromeSet.None) — matching the pre-refactor behavior where
            // the whole MainView hid behind a focused overlay. Storage is now
            // flag-gated, so it must be named explicitly to stay visible.
            overlayScope = overlay.PushLocalized(
                TitleTable, TitleKey, Close, HudCurrencySet.GoldGemStorage, HudChromeSet.None);

            hudManager.NavigateTo(resolver.Resolve<MarketHudView>());
        }

        public void Close()
        {
            if (!state.IsActive.Value)
            {
                return;
            }

            // Symmetric counterpart of Open — clear IsActive and pop the
            // overlay entry before HudManager.GoBack runs the leaving HUD's
            // OnLeave.
            state.SetActive(false);
            overlayScope?.Dispose();
            overlayScope = null;
            hudManager.GoBack();
        }
    }
}
