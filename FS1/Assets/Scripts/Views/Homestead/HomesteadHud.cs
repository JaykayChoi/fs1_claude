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

namespace FS1.Views.Homestead
{
    // Homestead scene-default HUD — the scene-root HudViewBase that satisfies the invariant
    // "every gameplay scene has a root HudViewBase" (Port keeps PortHudView; Home/Ocean keep
    // this). It owns NO visible medals: the corner nav medals (harvest-all / construct / ocean)
    // now live in the always-on HudChromeView (HomesteadBottomButtonsSection), shown by the
    // HudChromeSet.HomesteadBottomButtons flag this HUD's base entry declares. This HUD is thin:
    // its whole job is the per-scene NON-VISUAL responsibilities the chrome cannot own — declare
    // the scene's currency + chrome set (PushBase), route world facility taps to the production
    // popup, and restore/capture the shared bottom-tray shortcut across overlay round-trips.
    //
    // The coordinator owns root ownership (this HUD does NOT call hudManager.SetRoot(this) — the
    // coordinator SetRoots it and drives OnEnter/OnLeave), and the single ESC/back driver lives in
    // HudInputDriver (no ESC Update loop here).
    [RequireComponent(typeof(UIDocument))]
    public sealed class HomesteadHud : HudViewBase
    {
        private IHudOverlayState overlay;
        private ProductionPopupFactory popupFactory;
        private GoverPopupFactory goverPopupFactory;
        private StoragePopupFactory storagePopupFactory;
        private ShipyardPopupFactory shipyardPopupFactory;
        private IReadOnlyFacilityEditState facilityEditState;
        private IFacilityEditService facilityEditService;
        private BottomTrayView bottomTray;
        private IInputBoundaryService inputBoundary;
        // Drives the visitor-vs-own chrome branch in OnEnterHud. Project-scoped, so it is safe to
        // read on every OnEnterHud (which re-fires on every scene reload, including the same-root
        // friend-visit enter / go-home reload forced by PersistentHudCoordinator).
        private IReadOnlyFriendVisitState friendVisitState;

        // Whether the active-surface wiring (facility-click routing + UIDocument registration) is
        // currently installed. Wired on OnEnterHud, unwired on OnLeaveHud — so only the ACTIVE HUD
        // handles facility clicks (the static FacilityClicked event would otherwise fire on both
        // HUDs at once) and only the active HUD's UIDocument participates in hit-testing.
        private bool isWired;

        // The base-entry scope installed in OnEnterHud and disposed in OnLeaveHud. Exactly one
        // base entry exists at a time (the coordinator's swap calls OnLeave before OnEnter).
        private IDisposable baseScope;

        // Last safe insets applied to root (panel units). Guards the relayout loop — see
        // HudChromeView for the same pattern.
        private Vector4 lastSafeInsets = new Vector4(-1f, -1f, -1f, -1f);

        [Inject]
        public void Construct(
            IHudOverlayState overlay,
            ProductionPopupFactory popupFactory,
            GoverPopupFactory goverPopupFactory,
            StoragePopupFactory storagePopupFactory,
            ShipyardPopupFactory shipyardPopupFactory,
            IReadOnlyFacilityEditState facilityEditState,
            IFacilityEditService facilityEditService,
            BottomTrayView bottomTray,
            IInputBoundaryService inputBoundary,
            IReadOnlyFriendVisitState friendVisitState)
        {
            this.overlay = overlay;
            this.popupFactory = popupFactory;
            this.goverPopupFactory = goverPopupFactory;
            this.storagePopupFactory = storagePopupFactory;
            this.shipyardPopupFactory = shipyardPopupFactory;
            this.facilityEditState = facilityEditState;
            this.facilityEditService = facilityEditService;
            this.bottomTray = bottomTray;
            this.inputBoundary = inputBoundary;
            this.friendVisitState = friendVisitState;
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
                Debug.LogError("[HomesteadHud] Dependencies were not injected. HomesteadHud must be created by VContainer (RegisterComponentInNewPrefab).");
                return;
            }

            Wire();

            // Declare this HUD's currency + chrome by installing the base entry. The set forks on
            // whether we are visiting a friend's homestead (IReadOnlyFriendVisitState.IsVisiting).
            // OnEnterHud re-fires on every scene reload — including the SAME-ROOT friend-visit enter
            // / go-home reload that PersistentHudCoordinator forces — so reading IsVisiting fresh
            // here is what flips the chrome between own and visitor modes.
            HudChromeSet chrome;
            if (friendVisitState != null && friendVisitState.IsVisiting)
            {
                // Visitor (read-only) chrome. Keep the four currency pills + profile + the QUEST
                // section (the player's own main-quest progress stays visible while visiting) + the
                // top-right cluster (the friend button must stay reachable so the player can re-visit
                // A->B), and show a SINGLE 돌아가기 (go-home) medal via VisitorBottomButtons. OMIT the
                // homestead-specific regions: BOTH scene medal groups (HomesteadBottomButtons — the
                // harvest/construct/ocean medals — and OceanBottomButtons) and the 정착지 medal
                // (HomesteadButton); none apply inside a friend's homestead. Chat is off too:
                // friend-visit is a server-backed feature (the Steam single-player build has no
                // friend to visit), so there is no chat to keep here. The top-right own-player
                // openers stay usable per the "우상단 유지" decision.
                chrome = HudChromeSet.Profile | HudChromeSet.Quest | HudChromeSet.TopRightButtons
                    | HudChromeSet.VisitorBottomButtons
                    | HudChromeSet.Gold | HudChromeSet.Gem | HudChromeSet.Crew
                    | HudChromeSet.Storage;
            }
            else
            {
                // Own homestead. Show all four pills (Gold/Gem/Crew/Storage) plus profile / quest /
                // top-right chrome AND its own bottom-right medal group (HomesteadBottomButtons —
                // harvest-all / construct / ocean), which HudChromeView renders. Chat is gated out
                // of the Steam RELEASE build only (FS1_STEAM_RELEASE = LocalBackend && !editor &&
                // !dev) — it stays visible in the editor and Dev/Release builds; only the shipping
                // Steam build hides it. Composed here, not special-cased in any shared class
                // (STEAM_BUILD_MODE hard rule). This compile-out is an ALLOWED client mode-branch
                // (excluded-feature gating) — see .claude/rules/STEAM_BUILD_MODE.md § Client
                // mode-agnosticism.
                chrome = HudChromeSet.Profile | HudChromeSet.Quest
                    | HudChromeSet.TopRightButtons | HudChromeSet.HomesteadBottomButtons
                    | HudChromeSet.Gold | HudChromeSet.Gem | HudChromeSet.Crew
                    | HudChromeSet.Storage;
#if !FS1_STEAM_RELEASE
                chrome |= HudChromeSet.Chat;
#endif
            }
            baseScope?.Dispose();
            baseScope = overlay.PushBase(chrome);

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

            // If a placed-facility edit is active during a scene swap, exit it FIRST — while still
            // subscribed, so OnEditingChanged restores the hidden tray — before GetShortcut captures
            // it. Otherwise GetShortcut would snapshot the HIDDEN tray and the edit-mode restore would
            // be lost on unload, leaving the tray stuck hidden on return.
            if (facilityEditState != null && facilityEditState.IsEditing.Value
                && facilityEditService != null)
            {
                facilityEditService.Exit();
            }

            object shortcut = bottomTray?.GetShortcut();
            Unwire();
            return shortcut;
        }

        // Install the active-surface wiring. Idempotent (the isWired guard). Only the active HUD
        // routes facility clicks + registers its UIDocument (the FacilityClicked event is static;
        // registering both HUDs' docs would double-open).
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

            // Drive the bottom-tray hide/restore off the facility-edit edge. Only the ACTIVE Homestead
            // HUD subscribes (facility edit is Homestead-only), symmetric with the facility-click
            // routing above. ReactiveProperty does not fire on subscribe, so no spurious initial edge.
            if (facilityEditState != null)
            {
                facilityEditState.IsEditing.ValueChanged += OnEditingChanged;
            }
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

            if (facilityEditState != null)
            {
                facilityEditState.IsEditing.ValueChanged -= OnEditingChanged;
            }
        }

        // Bottom-tray hide/restore keyed off the facility-edit edge. On enter, hide the tray for a
        // placed-facility edit (snapshotting its open/category/scroll/tier); on exit, restore it. The
        // section internally no-ops for an inventory placement (incl. MQ1 guided build) and for the
        // closed-tray case, so this stays a thin pass-through. Restore fires on the IsEditing
        // true→false EDGE only — never on a button click — so an OK that fails its footprint/move
        // pre-check (which does NOT exit edit) correctly keeps the tray hidden for the retry.
        private void OnEditingChanged(bool isEditing)
        {
            if (isEditing)
            {
                bottomTray?.BeginEditHide();
            }
            else
            {
                bottomTray?.EndEditRestore();
            }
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
            // Defer the open past this frame's input flush (the facility tap is read by the world
            // pointer poll; opening synchronously lets the SAME tap leak into the freshly-shown
            // popup). See IInputBoundaryService. Both factories self-gate on the facility's CMS
            // type, so calling both is safe — only the matching type opens.
            inputBoundary.OpenUiAfterInputFlush(() =>
            {
                popupFactory.Open(facilityId);
                goverPopupFactory.Open(facilityId);
                storagePopupFactory.Open(facilityId);
                shipyardPopupFactory.Open(facilityId);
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
