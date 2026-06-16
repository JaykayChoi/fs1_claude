using System;
using FS1.Cms;
using FS1.Core.Navigation;
using FS1.Views.Port;
using VContainer;

namespace FS1.Models.Application
{
    public sealed class PortHudService : IPortHudService
    {
        private readonly IPortHudState state;
        private readonly IHudOverlayState overlay;
        private readonly HudManager hudManager;

        // Resolve PortHudView lazily via IObjectResolver. This breaks the
        // apparent View↔Service cycle without requiring a View→Service Bind
        // callback (see plan R3 / R7). Eager Container.Resolve<PortHudView>()
        // happens in ProjectLifetimeScope.OnSceneLoaded, so by the time Open()
        // calls resolver.Resolve<PortHudView>() the View's Awake/Start have
        // already run and `root` is cached.
        //
        // (We use IObjectResolver rather than Func<PortHudView> because this
        // VContainer version does not auto-generate an implicit Func<T> factory
        // for arbitrary registered types — see VContainerException
        // "No such registration of type: System.Func`1[FS1.Views.Port.PortHudView]".)
        private readonly IObjectResolver resolver;

        // Live overlay-stack entry while Port is open; Dispose pops Port off
        // the shared HudOverlayState. Reassigned to null on Close so Open ↔
        // Close pairs can repeat without leaking entries.
        private IDisposable overlayScope;

        public PortHudService(
            IPortHudState state,
            IHudOverlayState overlay,
            HudManager hudManager,
            IObjectResolver resolver)
        {
            this.state = state;
            this.overlay = overlay;
            this.hudManager = hudManager;
            this.resolver = resolver;
        }

        public void Open(CmsPortRow port)
        {
            if (port == null)
            {
                return;
            }

            // Double-open idempotency: if PortHud is already active, only
            // refresh the port name (the overlay's title source is PortName,
            // so updating it is enough — re-pushing would corrupt the back
            // stack so that one Close() leaves it visible).
            state.SetCurrentPort(port);
            state.SetPortName(port.Name);
            if (state.IsActive.Value)
            {
                return;
            }

            // state.SetActive precedes overlay.Push + hudManager.NavigateTo so
            // subscribers of IsActive observe the new value before any
            // OnEnter/OnLeave navigation work runs. Synchronous today but the
            // ordering preserves the invariant if OnEnterHud ever becomes
            // async (e.g. a fade-in animation).
            state.SetActive(true);

            // Push PortName (a live ReactiveProperty) as the title source —
            // future port-name changes flow through HudOverlayState into
            // TopBar without TopBar knowing this came from Port. Close is
            // wired as the on-X-click callback. Port shows gold+gem+storage
            // pills (crew is a base-HUD concern) and hides all shared chrome
            // (HudChromeSet.None) while it is the top entry. Storage is now
            // flag-gated, so it must be named explicitly to stay visible.
            overlayScope = overlay.Push(
                state.PortName, Close, HudCurrencySet.GoldGemStorage, HudChromeSet.None);

            hudManager.NavigateTo(resolver.Resolve<PortHudView>());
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
            state.SetCurrentPort(null);
            overlayScope?.Dispose();
            overlayScope = null;
            hudManager.GoBack();
        }
    }
}
