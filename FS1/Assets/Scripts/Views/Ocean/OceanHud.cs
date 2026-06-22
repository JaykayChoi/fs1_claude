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

namespace FS1.Views.Ocean
{
    // Ocean scene-default HUD. A HudViewBase that owns ONLY its own bottom-right nav medals
    // (cur-pos / port-list). The shared chrome (profile / quest / chat / top-right / settlement)
    // is HudChromeView's; the bottom tray is BottomTrayView's; currencies are TopBarView's. This
    // HUD declares its currencies + chrome by installing a base entry on HudOverlayState in
    // OnEnterHud (PushBase) and disposing it in OnLeaveHud.
    //
    // Like HomesteadHud: the coordinator owns root ownership (no hudManager.SetRoot(this) in
    // Start), and the single ESC/back driver lives in HudInputDriver (no ESC Update loop here).
    [RequireComponent(typeof(UIDocument))]
    public sealed class OceanHud : HudViewBase
    {
        private MainViewModel viewModel;
        private IHudOverlayState overlay;
        private IBottomTrayService bottomTrayService;
        private ICameraFollowService cameraFollowService;
        private ProductionPopupFactory popupFactory;
        private IReadOnlyFacilityEditState facilityEditState;
        private BottomTrayView bottomTray;
        private ConfirmPopupFactory confirmPopupFactory;
        private IPortNavigationService portNavigationService;
        private IInputBoundaryService inputBoundary;

        private OceanNavSection navButtons;

        // Whether the active-surface wiring (nav section + facility-click routing) is installed.
        // Wired on OnEnterHud, unwired on OnLeaveHud — so the wiring precedes the active state
        // (the coordinator OnEnters the first root in the same frame it resolves the prefab,
        // before Start) and only the ACTIVE HUD handles the static FacilityClicked event.
        private bool isWired;

        // The base-entry scope installed in OnEnterHud and disposed in OnLeaveHud. Exactly one
        // base entry exists at a time (the coordinator's swap calls OnLeave before OnEnter).
        private IDisposable baseScope;

        // Last safe insets applied to root (panel units). Guards the relayout loop.
        private Vector4 lastSafeInsets = new Vector4(-1f, -1f, -1f, -1f);

        [Inject]
        public void Construct(
            MainViewModel viewModel,
            IHudOverlayState overlay,
            IBottomTrayService bottomTrayService,
            ICameraFollowService cameraFollowService,
            ProductionPopupFactory popupFactory,
            IReadOnlyFacilityEditState facilityEditState,
            BottomTrayView bottomTray,
            ConfirmPopupFactory confirmPopupFactory,
            IPortNavigationService portNavigationService,
            IInputBoundaryService inputBoundary)
        {
            this.viewModel = viewModel;
            this.overlay = overlay;
            this.bottomTrayService = bottomTrayService;
            this.cameraFollowService = cameraFollowService;
            this.popupFactory = popupFactory;
            this.facilityEditState = facilityEditState;
            this.bottomTray = bottomTray;
            this.confirmPopupFactory = confirmPopupFactory;
            this.portNavigationService = portNavigationService;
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
            if (viewModel == null || overlay == null || bottomTrayService == null
                || popupFactory == null)
            {
                Debug.LogError("[OceanHud] Dependencies were not injected. OceanHud must be created by VContainer (RegisterComponentInNewPrefab).");
                return;
            }

            Wire();

            // Ocean shows two pills (Gold/Gem) and the profile/quest/top-right chrome PLUS the
            // settlement (go-home) medal. Chat is gated out of the Steam RELEASE build only
            // (FS1_STEAM_RELEASE = LocalBackend && !editor && !dev) — it stays visible in the
            // editor and Dev/Release builds; only the shipping Steam build hides it. Composed
            // here, not special-cased in any shared class (STEAM_BUILD_MODE hard rule). This
            // compile-out is an ALLOWED client mode-branch (excluded-feature gating) — see
            // .claude/rules/STEAM_BUILD_MODE.md § Client mode-agnosticism.
            HudChromeSet chrome = HudChromeSet.Profile | HudChromeSet.Quest
                | HudChromeSet.TopRightButtons | HudChromeSet.HomesteadButton;
#if !FS1_STEAM_RELEASE
            chrome |= HudChromeSet.Chat;
#endif
            baseScope?.Dispose();
            baseScope = overlay.PushBase(
                HudCurrencySet.Gold | HudCurrencySet.Gem, chrome);

            bottomTray?.RestoreShortcut(shortcut);
        }

        protected override object OnLeaveHud()
        {
            baseScope?.Dispose();
            baseScope = null;
            object shortcut = bottomTray?.GetShortcut();
            Unwire();
            return shortcut;
        }

        // Install the active-surface wiring. Idempotent. The nav section is constructed lazily
        // here — root (HudViewBase.Awake) and the injected deps (Construct) are both set before the
        // first OnEnterHud, so this is safe even though OnEnter precedes Start on the first root.
        private void Wire()
        {
            if (isWired)
            {
                return;
            }
            isWired = true;

            if (navButtons == null)
            {
                navButtons = new OceanNavSection(
                    root, viewModel, bottomTrayService, cameraFollowService,
                    confirmPopupFactory, portNavigationService);
            }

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
            // Defer past this frame's input flush so the world tap can't leak into the popup
            // (see IInputBoundaryService).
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
