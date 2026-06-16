using System;
using FS1.Core.Navigation;
using FS1.Views.Port;
using VContainer;

namespace FS1.Models.Application
{
    // Single point that mutates InnHudState AND drives HudManager navigation.
    // Mirrors PortHudService — PortHudView's 여관 button calls Open(), the
    // TopBar X button reaches us via IHudOverlayState.RequestCloseTop while
    // this service's entry is at the top of the stack.
    public interface IInnHudService
    {
        void Open();
        void Close();
    }

    public sealed class InnHudService : IInnHudService
    {
        // CommonUI table entry shown as the TopBar title while Inn is the
        // top overlay. Owned by this feature (TopBar should never know it).
        private const string TitleTable = "CommonUI";
        private const string TitleKey = "Loc_Inn_Title";

        private readonly IInnHudState state;
        private readonly IHudOverlayState overlay;
        private readonly HudManager hudManager;

        // Lazy resolve InnHudView via IObjectResolver — same reason as
        // PortHudService: breaks the apparent View↔Service cycle without
        // requiring a View→Service Bind callback. Eager Container.Resolve
        // happens in ProjectLifetimeScope.OnSceneLoaded so by the time Open()
        // runs the View's Awake/Start have completed and root is cached.
        private readonly IObjectResolver resolver;

        // Live overlay-stack entry while Inn is open; Dispose pops Inn off the
        // shared HudOverlayState. Reassigned to null on Close so Open ↔ Close
        // can be invoked any number of times without leaking entries.
        private IDisposable overlayScope;

        public InnHudService(
            IInnHudState state,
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
            // per-companion state (intimacy, gold price) lands on InnHudState,
            // refresh those non-navigational fields BEFORE this early-return —
            // mirror PortHudService.Open's state.SetPortName placement so a
            // second click can refresh data without re-pushing onto the stack.
            if (state.IsActive.Value)
            {
                return;
            }

            // state.SetActive precedes overlay.Push + hudManager.NavigateTo so
            // any feature-internal subscribers of IsActive observe the new
            // value first. The three calls are synchronous so no frame is
            // rendered between them today; ordering preserves the invariant
            // if OnEnterHud ever becomes async (e.g. a fade-in).
            state.SetActive(true);

            // Push the localized title + our Close as the on-X-click handler.
            // TopBar reads this via IHudOverlayState and never knows it's Inn.
            // Inn shows gold+gem+storage TopBar pills while open (crew is a
            // base-HUD-only context) and hides all shared chrome
            // (HudChromeSet.None) — matching the pre-refactor behavior where
            // the whole MainView hid behind a focused overlay. Storage is now
            // flag-gated, so it must be named explicitly to stay visible.
            overlayScope = overlay.PushLocalized(
                TitleTable, TitleKey, Close, HudCurrencySet.GoldGemStorage, HudChromeSet.None);

            hudManager.NavigateTo(resolver.Resolve<InnHudView>());
        }

        public void Close()
        {
            if (!state.IsActive.Value)
            {
                return;
            }

            // Symmetric counterpart of Open — clear IsActive and pop the
            // overlay entry before HudManager.GoBack runs the leaving HUD's
            // OnLeave (synchronous today, ordering preserves the invariant if
            // OnLeave ever becomes async via a fade-out).
            state.SetActive(false);
            overlayScope?.Dispose();
            overlayScope = null;
            hudManager.GoBack();
        }
    }
}
