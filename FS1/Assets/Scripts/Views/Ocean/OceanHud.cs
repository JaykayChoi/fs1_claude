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
using FS1.Views.Common;
using VContainer;

namespace FS1.Views.Ocean
{
    // Ocean scene-default HUD — the scene-root HudViewBase that satisfies the invariant
    // "every gameplay scene has a root HudViewBase" (Port keeps PortHudView; Home/Ocean keep
    // this). It owns NO visible medals: the corner nav medals (return-home / cur-pos / port-list)
    // now live in the always-on HudChromeView (OceanBottomButtonsSection), shown by the
    // HudChromeSet.OceanBottomButtons flag this HUD's base entry declares. This HUD is thin: its
    // whole job is the per-scene NON-VISUAL responsibilities the chrome cannot own — declare the
    // scene's currency + chrome set (PushBase), route world facility taps to the production popup,
    // and restore/capture the shared bottom-tray shortcut across overlay round-trips.
    //
    // Like HomesteadHud: the coordinator owns root ownership (no hudManager.SetRoot(this) — the
    // coordinator drives OnEnter/OnLeave), and the single ESC/back driver lives in HudInputDriver
    // (no ESC Update loop here).
    [RequireComponent(typeof(UIDocument))]
    public sealed class OceanHud : HudViewBase
    {
        private IHudOverlayState overlay;
        private ProductionPopupFactory popupFactory;
        private GoverPopupFactory goverPopupFactory;
        private StoragePopupFactory storagePopupFactory;
        private IReadOnlyFacilityEditState facilityEditState;
        private BottomTrayView bottomTray;
        private IInputBoundaryService inputBoundary;

        // Whether the active-surface wiring (facility-click routing + UIDocument registration) is
        // installed. Wired on OnEnterHud, unwired on OnLeaveHud — so only the ACTIVE HUD handles
        // the static FacilityClicked event and only the active HUD's UIDocument hit-tests.
        private bool isWired;

        // The base-entry scope installed in OnEnterHud and disposed in OnLeaveHud. Exactly one
        // base entry exists at a time (the coordinator's swap calls OnLeave before OnEnter).
        private IDisposable baseScope;

        // Last safe insets applied to root (panel units). Guards the relayout loop.
        private Vector4 lastSafeInsets = new Vector4(-1f, -1f, -1f, -1f);

        [Inject]
        public void Construct(
            IHudOverlayState overlay,
            ProductionPopupFactory popupFactory,
            GoverPopupFactory goverPopupFactory,
            StoragePopupFactory storagePopupFactory,
            IReadOnlyFacilityEditState facilityEditState,
            BottomTrayView bottomTray,
            IInputBoundaryService inputBoundary)
        {
            this.overlay = overlay;
            this.popupFactory = popupFactory;
            this.goverPopupFactory = goverPopupFactory;
            this.storagePopupFactory = storagePopupFactory;
            this.facilityEditState = facilityEditState;
            this.bottomTray = bottomTray;
            this.inputBoundary = inputBoundary;
        }

        protected override void Awake()
        {
            base.Awake();
            // Both scene-default HUDs are resolved together by PersistentHudCoordinator; start
            // hidden so only the coordinator-selected active root is shown (the .screen UXML root
            // is visible by default). Same idiom as the overlay HUDs (e.g. PortHudView.Awake).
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
            if (overlay == null || popupFactory == null)
            {
                Debug.LogError("[OceanHud] Dependencies were not injected. OceanHud must be created by VContainer (RegisterComponentInNewPrefab).");
                return;
            }

            Wire();

            // Ocean shows two pills (Gold/Gem) and profile / quest / top-right chrome PLUS the
            // 정착지 (go-home) medal AND its own bottom-right medal group (OceanBottomButtons —
            // return-home / cur-pos / port-list), which HudChromeView renders. Chat is gated out of
            // the Steam RELEASE build only (FS1_STEAM_RELEASE = LocalBackend && !editor && !dev) —
            // it stays visible in the editor and Dev/Release builds; only the shipping Steam build
            // hides it. Composed here, not special-cased in any shared class (STEAM_BUILD_MODE hard
            // rule). This compile-out is an ALLOWED client mode-branch (excluded-feature gating) —
            // see .claude/rules/STEAM_BUILD_MODE.md § Client mode-agnosticism.
            HudChromeSet chrome = HudChromeSet.Profile | HudChromeSet.Quest
                | HudChromeSet.TopRightButtons | HudChromeSet.HomesteadButton
                | HudChromeSet.OceanBottomButtons
                | HudChromeSet.Gold | HudChromeSet.Gem;
#if !FS1_STEAM_RELEASE
            chrome |= HudChromeSet.Chat;
#endif
            baseScope?.Dispose();
            baseScope = overlay.PushBase(chrome);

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

        // Install the active-surface wiring. Idempotent. Only the active HUD routes facility clicks
        // + registers its UIDocument (the FacilityClicked event is static; registering both HUDs'
        // docs would double-open).
        private void Wire()
        {
            if (isWired)
            {
                return;
            }
            isWired = true;

            FacilityClickHandler.FacilityClicked += OnFacilityClicked;
            UIToolkitHitTest.RegisterUIDocument(GetComponent<UIDocument>());
            root.RegisterCallback<GeometryChangedEvent>(OnHudGeometryChanged);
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
        }

        public override bool OnBackRequested()
        {
            return bottomTray != null && bottomTray.OnBackRequested();
        }

        private void OnFacilityClicked(FacilityId facilityId)
        {
            if (facilityEditState != null && facilityEditState.IsEditing.Value)
            {
                return;
            }
            // Defer past this frame's input flush so the world tap can't leak into the popup
            // (see IInputBoundaryService). Both factories self-gate on the facility's CMS type,
            // so calling both is safe — only the matching type opens.
            inputBoundary.OpenUiAfterInputFlush(() =>
            {
                popupFactory.Open(facilityId);
                goverPopupFactory.Open(facilityId);
                storagePopupFactory.Open(facilityId);
            });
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
