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

        // Show the Port HUD as the PortScene ROOT (the scene's default HUD). Called by
        // PersistentHudCoordinator when PortScene becomes active. The Port HUD here is the scene
        // root, not a focused overlay: it installs a BASE entry (currency + chrome advertisement,
        // no overlay title / close-X — return navigation out of PortScene is a separate deferred
        // concern) and becomes the HudManager root via SetRoot. (Home/Ocean install their own base
        // entry from their thin scene-default HUD's OnEnter — HomesteadHud / OceanHud; Port's base
        // is installed here instead because its IsActive lifecycle differs.) PortHudState.IsActive
        // is the authority flag
        // UiViewVisibilityState -> TrackStore reads, so it is set here and stays true for the whole
        // PortScene visit — Inn / Market overlays opened on top navigate via HudManager but never
        // touch this flag (PortHudView's OnEnterHud/OnLeaveHud are empty).
        public void Open(CmsPortRow port)
        {
            if (port == null)
            {
                return;
            }

            // The Port HUD's own city card binds its name from PortName, so seed it here exactly
            // as before. Double-open idempotency: if already the active root, the name refresh
            // above is enough — re-pushing the base / re-rooting would corrupt state.
            state.SetCurrentPort(port);
            state.SetPortName(port.Name);
            if (state.IsActive.Value)
            {
                return;
            }

            // SetActive precedes the overlay + nav work so IsActive subscribers
            // (UiViewVisibilityState -> TrackStore) observe the new value first.
            state.SetActive(true);

            // Base entry (NOT Push): advertise Gold/Gem pills + the shared chrome the Port HUD
            // shows — profile / quest / top-right buttons / 정착지 (settlement) button, plus chat
            // except in the Steam RELEASE build (FS1_STEAM_RELEASE = LocalBackend && !editor &&
            // !dev) — chat stays visible in the editor and Dev/Release builds, matching
            // Homestead/Ocean; only the shipping Steam build hides it. (This #if is an ALLOWED
            // client mode-branch — excluded-feature gating — see .claude/rules/STEAM_BUILD_MODE.md
            // § Client mode-agnosticism.) This is the same chrome set OceanHud's base entry
            // installs. No overlay title or close-X. The bottom-of-stack base is restored
            // automatically when a feature overlay (Inn / Market) pushed on top is popped — the same
            // RefreshTop machinery every base entry relies on. Stored so a PortScene-exit
            // (출항소 → Ocean) can dispose it via Close().
            HudChromeSet chrome = HudChromeSet.Profile | HudChromeSet.Quest
                | HudChromeSet.TopRightButtons | HudChromeSet.HomesteadButton
                | HudChromeSet.GoldAndGem;
#if !FS1_STEAM_RELEASE
            chrome |= HudChromeSet.Chat;
#endif
            overlayScope = overlay.PushBase(chrome);

            // Make the Port HUD the HudManager root. No history push — PortScene is UI-only, there
            // is no underlying gameplay scene to GoBack to. SetRoot does not show the view, so
            // OnEnter it explicitly (display:Flex + its empty OnEnterHud).
            PortHudView view = resolver.Resolve<PortHudView>();
            hudManager.SetRoot(view);
            view.OnEnter(null);
        }

        // Tear down the PortScene-root Port HUD: clear IsActive and pop the base overlay entry.
        // In scope this is unused — PortScene has no return-nav affordance (ESC is inert, there is
        // no close-X or settlement button). It exists for the deferred C4 PortScene-exit path,
        // which MUST route through here so IsActive is cleared and the base entry disposed, rather
        // than stranded by a bare HudManager.ForceCloseAll (see that method's caveat comment).
        public void Close()
        {
            if (!state.IsActive.Value)
            {
                return;
            }

            state.SetActive(false);
            state.SetCurrentPort(null);
            overlayScope?.Dispose();
            overlayScope = null;
            hudManager.GoBack();
        }
    }
}
