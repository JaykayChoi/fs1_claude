using System;
using FS1.Core.Navigation;
using FS1.Views.Mail;
using VContainer;

namespace FS1.Models.Application
{
    // Single point that mutates MailHudState AND drives HudManager navigation.
    // Mirrors PortHudService -- MainViewModel's mail button calls Open(), the
    // TopBar X button reaches us via IHudOverlayState.RequestCloseTop while
    // this service's entry is at the top of the stack.
    public interface IMailHudService
    {
        void Open();
        void Close();
    }

    public sealed class MailHudService : IMailHudService
    {
        // CommonUI table entry shown as the TopBar title while Mail is the
        // top overlay. Owned by this feature (TopBar should never know it).
        private const string TitleTable = "CommonUI";
        private const string TitleKey = "Loc_Mail_Title";

        private readonly IMailHudState state;
        private readonly IHudOverlayState overlay;
        private readonly HudManager hudManager;

        // Lazy resolve MailHudView via IObjectResolver -- same reason as
        // PortHudService: breaks the apparent View-Service cycle without
        // requiring a View-Service Bind callback. Eager Container.Resolve
        // happens in ProjectLifetimeScope.OnSceneLoaded so by the time Open()
        // runs the View's Awake/Start have completed and root is cached.
        private readonly IObjectResolver resolver;

        // Live overlay-stack entry while Mail is open; Dispose pops Mail off
        // the shared HudOverlayState. Reassigned to null on Close so Open /
        // Close can be invoked any number of times without leaking entries.
        private IDisposable overlayScope;

        public MailHudService(
            IMailHudState state,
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
            // Idempotency: a re-Open while already active is a no-op.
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
            // TopBar reads this via IHudOverlayState and never knows it's Mail.
            // Mail shows gold+gem+storage pills while open and hides all shared
            // chrome regions — matching the pre-refactor behavior. The pills and
            // the (absent) chrome regions are one HudChromeSet now: GoldGemStorage
            // names exactly the three pill bits and no region bit.
            overlayScope = overlay.PushLocalized(
                TitleTable, TitleKey, Close, HudChromeSet.GoldGemStorage, showIcon: false);

            hudManager.NavigateTo(resolver.Resolve<MailHudView>());
        }

        public void Close()
        {
            if (!state.IsActive.Value)
            {
                return;
            }

            // Symmetric counterpart of Open -- clear IsActive and pop the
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
