using System;
using UnityEngine;
using UnityEngine.UIElements;
using FS1.Cms;
using FS1.Core.Navigation;
using FS1.Core.UI;
using FS1.Factories;
using FS1.Game.World;
using FS1.Game.World.Homestead;
using FS1.Models.Application;
using FS1.ViewModels.Main;
using FS1.Views.Common;
using VContainer;

namespace FS1.Views.Homestead
{
    // Homestead scene-default HUD. A HudViewBase that owns ONLY its own bottom-right nav medals
    // (harvest-all / construct / ocean). The shared chrome (profile / quest / chat / top-right /
    // settlement) is HudChromeView's; the bottom tray is BottomTrayView's; currencies are
    // TopBarView's. This HUD declares which currencies + chrome it wants by installing a base
    // entry on HudOverlayState in OnEnterHud (PushBase) and disposing it in OnLeaveHud — the
    // per-scene replacement for the old MainView always-on chrome.
    //
    // The coordinator owns root ownership now (this HUD does NOT call hudManager.SetRoot(this) in
    // Start, unlike MainView), and the single ESC/back driver lives in HudInputDriver (no ESC
    // Update loop here).
    [RequireComponent(typeof(UIDocument))]
    public sealed class HomesteadHud : HudViewBase
    {
        private MainViewModel viewModel;
        private IHudOverlayState overlay;
        private IGameSceneService gameScene;
        private ProductionPopupFactory popupFactory;
        private IReadOnlyFacilityEditState facilityEditState;
        private BottomTrayView bottomTray;
        private IInputBoundaryService inputBoundary;

        private HomesteadNavSection navButtons;

        // Whether the active-surface wiring (nav section + facility-click routing) is currently
        // installed. Wired on OnEnterHud, unwired on OnLeaveHud — so the wiring is guaranteed to
        // precede the active state (the coordinator calls OnEnter on the first root in the SAME
        // frame it resolves the prefab, before Start runs) and only the ACTIVE HUD handles facility
        // clicks (the static FacilityClicked event would otherwise fire on both HUDs at once).
        private bool isWired;

        // The base-entry scope installed in OnEnterHud and disposed in OnLeaveHud. Exactly one
        // base entry exists at a time (the coordinator's swap calls OnLeave before OnEnter).
        private IDisposable baseScope;

        // Last safe insets applied to hudRoot (panel units). Guards the relayout loop — see
        // MainView / HudChromeView for the same pattern.
        private Vector4 lastSafeInsets = new Vector4(-1f, -1f, -1f, -1f);

        [Inject]
        public void Construct(
            MainViewModel viewModel,
            IHudOverlayState overlay,
            IGameSceneService gameScene,
            ProductionPopupFactory popupFactory,
            IReadOnlyFacilityEditState facilityEditState,
            BottomTrayView bottomTray,
            IInputBoundaryService inputBoundary)
        {
            this.viewModel = viewModel;
            this.overlay = overlay;
            this.gameScene = gameScene;
            this.popupFactory = popupFactory;
            this.facilityEditState = facilityEditState;
            this.bottomTray = bottomTray;
            this.inputBoundary = inputBoundary;
        }

        protected override void Awake()
        {
            base.Awake();
            // Both scene-default HUDs are resolved together by PersistentHudCoordinator; start
            // hidden so only the coordinator-selected active root is shown (the .screen UXML root
            // is visible by default, so without this the non-active HUD's nav medals would paint
            // over the active scene). Same idiom as the overlay HUDs (e.g. PortHudView.Awake).
            root.style.display = DisplayStyle.None;
        }

        private void OnDestroy()
        {
            Unwire();
            baseScope?.Dispose();
            baseScope = null;
        }

        protected override void OnEnterHud(object shortcut)
        {
            if (viewModel == null || overlay == null || gameScene == null || popupFactory == null)
            {
                Debug.LogError("[HomesteadHud] Dependencies were not injected. HomesteadHud must be created by VContainer (RegisterComponentInNewPrefab).");
                return;
            }

            Wire();

            // Declare this HUD's currency + chrome by installing the base entry. Homestead shows
            // all four pills (Gold/Gem/Crew/Storage) and the profile/quest/top-right chrome. Chat
            // is gated out of the Steam RELEASE build only (FS1_STEAM_RELEASE = LocalBackend &&
            // !editor && !dev) — it stays visible in the editor and Dev/Release builds; only the
            // shipping Steam build hides it. Composed here, not special-cased in any shared class
            // (STEAM_BUILD_MODE hard rule). This compile-out is an ALLOWED client mode-branch
            // (excluded-feature gating) — see .claude/rules/STEAM_BUILD_MODE.md § Client mode-agnosticism.
            HudChromeSet chrome = HudChromeSet.Profile | HudChromeSet.Quest
                | HudChromeSet.TopRightButtons;
#if !FS1_STEAM_RELEASE
            chrome |= HudChromeSet.Chat;
#endif
            baseScope?.Dispose();
            baseScope = overlay.PushBase(
                HudCurrencySet.Gold | HudCurrencySet.Gem | HudCurrencySet.Crew
                    | HudCurrencySet.Storage,
                chrome);

            // Restore the shared bottom tray's open/mode/category. On an overlay-return (via
            // HudManager.GoBack) shortcut carries the tray state; on a scene swap the coordinator
            // passes null (the tray mode is scene-specific), so this is a no-op there.
            bottomTray?.RestoreShortcut(shortcut);
        }

        protected override object OnLeaveHud()
        {
            // Pop this HUD's base entry, capture the tray shortcut (so an overlay-return can
            // restore it), then unwire the active-surface bindings.
            baseScope?.Dispose();
            baseScope = null;
            object shortcut = bottomTray?.GetShortcut();
            Unwire();
            return shortcut;
        }

        // Install the active-surface wiring. Idempotent (the isWired guard). The nav section is
        // constructed lazily here — root is set in HudViewBase.Awake and the injected deps are set
        // by Construct, both of which run before the first OnEnterHud, so this is safe even though
        // OnEnter precedes Start on the first root.
        private void Wire()
        {
            if (isWired)
            {
                return;
            }
            isWired = true;

            if (navButtons == null)
            {
                navButtons = new HomesteadNavSection(root, viewModel, gameScene);
            }

            // Only the active HUD routes facility clicks + registers its UIDocument (the
            // FacilityClicked event is static; registering both HUDs' docs would double-open).
            FacilityClickHandler.FacilityClicked += OnFacilityClicked;
            UIToolkitHitTest.RegisterUIDocument(GetComponent<UIDocument>());
            root.RegisterCallback<GeometryChangedEvent>(OnHudGeometryChanged);
            navButtons.Setup();
        }

        private void Unwire()
        {
            if (!isWired)
            {
                return;
            }
            isWired = false;

            FacilityClickHandler.FacilityClicked -= OnFacilityClicked;
            UIToolkitHitTest.UnregisterUIDocument(GetComponent<UIDocument>());
            root?.UnregisterCallback<GeometryChangedEvent>(OnHudGeometryChanged);
            navButtons?.Teardown();
        }

        public override bool OnBackRequested()
        {
            return bottomTray != null && bottomTray.OnBackRequested();
        }

        // Refresh this HUD's own nav-medal labels on a locale flip (the shared chrome / tray
        // refresh themselves through HudChromeView / BottomTrayView). navButtons is null while
        // the HUD is unwired (not the active root), so the inactive HUD is a no-op here.
        protected override void OnLocaleChanged()
        {
            navButtons?.OnLocaleChanged();
        }

        private void OnFacilityClicked(FacilityId facilityId)
        {
            if (facilityEditState != null && facilityEditState.IsEditing.Value)
            {
                return;
            }
            // Defer the open past this frame's input flush (the facility tap is read by the world
            // pointer poll; opening synchronously lets the SAME tap leak into the freshly-shown
            // popup). See IInputBoundaryService.
            inputBoundary.OpenUiAfterInputFlush(() => popupFactory.Open(facilityId));
        }

        private void OnHudGeometryChanged(GeometryChangedEvent evt)
        {
            if (root == null)
            {
                return;
            }

            if (!SafeArea.GetInsetsInPanelUnits(
                root.panel, out float l, out float r, out float t, out float b))
            {
                return;
            }

            var insets = new Vector4(l, r, t, b);
            if (insets == lastSafeInsets)
            {
                return;
            }
            lastSafeInsets = insets;

            root.style.paddingLeft = l;
            root.style.paddingRight = r;
            root.style.paddingTop = t;
            root.style.paddingBottom = b;
        }
    }
}
