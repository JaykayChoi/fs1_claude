using System;
using FS1.Core.Navigation;
using FS1.Views.Auction;
using VContainer;

namespace FS1.Models.Application
{
    // Single point that mutates AuctionHudState AND drives HudManager navigation — the
    // MailHudService twin (the auction HUD is the second focused-overlay user of the shared
    // chrome title/close after Mail). The top-right 거래소 button calls Open(); the chrome
    // X reaches us via IHudOverlayState.RequestCloseTop while our entry tops the stack.
    public interface IAuctionHudService
    {
        void Open();
        void Close();
    }

    public sealed class AuctionHudService : IAuctionHudService
    {
        // CommonUI table entry shown as the chrome title while the auction HUD is the top
        // overlay. Owned by this feature (the chrome never knows it).
        private const string TitleTable = "CommonUI";
        private const string TitleKey = "Loc_Auction_Title";

        private readonly IAuctionHudState state;
        private readonly IHudOverlayState overlay;
        private readonly HudManager hudManager;

        // Lazy resolve AuctionHudView via IObjectResolver — breaks the View↔Service cycle;
        // the eager Container.Resolve happens in ProjectLifetimeScope.OnSceneLoaded, so by
        // the time Open() runs the View's Awake/Start have completed and root is cached
        // (the MailHudService rationale, verbatim).
        private readonly IObjectResolver resolver;

        // Live overlay-stack entry while the HUD is open; Dispose pops it. Nulled on Close
        // so Open/Close can repeat without leaking entries.
        private IDisposable overlayScope;

        public AuctionHudService(
            IAuctionHudState state,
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
            if (state.IsActive.Value)
            {
                return;
            }

            state.SetActive(true);

            // The marketplace trades in Gold only, so the overlay keeps just the Gold pill
            // (the user-specified chrome contract: gold + centered title + close X); every
            // shared chrome region hides while the HUD is open.
            overlayScope = overlay.PushLocalized(
                TitleTable, TitleKey, Close, HudChromeSet.Gold, showIcon: false);

            hudManager.NavigateTo(resolver.Resolve<AuctionHudView>());
        }

        public void Close()
        {
            if (!state.IsActive.Value)
            {
                return;
            }

            state.SetActive(false);
            overlayScope?.Dispose();
            overlayScope = null;
            hudManager.GoBack();
        }
    }
}
