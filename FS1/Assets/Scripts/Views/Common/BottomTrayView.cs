using UnityEngine;
using UnityEngine.Localization;
using UnityEngine.UIElements;
using FS1.Cms;
using FS1.Core.Assets;
using FS1.Models.Application;
using FS1.ViewModels.Main;
using FS1.Views.Main.Sections;
using VContainer;

namespace FS1.Views.Common
{
    // Shared persistent bottom tray. One instance, reused by both gameplay scenes (Build mode on
    // Homestead, PortList mode on Ocean) — the mode is driven by BottomTrayState /
    // IBottomTrayService, not by which scene is active. Hosts the existing BottomTraySection
    // against its own document root. Standalone always-on persistent view (NOT a HudViewBase), like
    // HudChromeView: it lives across scenes and replicates HudViewBase's locale subscription itself.
    //
    // The shortcut save/restore + back handling that MainView delegated to its bottom tray are
    // exposed here as public methods (GetShortcut / RestoreShortcut / OnBackRequested). The
    // HudManager overlay leave/return path forwards GetShortcut/RestoreShortcut; ESC routes here
    // via HudInputDriver's bottom-tray-back fallback (OnBackRequested) — so the single shared tray
    // preserves the exact shortcut + back behavior MainView had, without duplicating tray logic.
    [RequireComponent(typeof(UIDocument))]
    public sealed class BottomTrayView : MonoBehaviour
    {
        [SerializeField]
        private LocalizedString storageLabel;

        private MainViewModel viewModel;
        private IInteractionState interaction;
        private IAssetLoader assetLoader;
        private ICmsProvider cmsProvider;
        private IPortNavigationService portNavigationService;
        private IReadOnlySafeAreaState safeAreaState;
        private IReadOnlyTutorialGuideState tutorialGuideState;

        private VisualElement root;
        private VisualElement slab;
        private BottomTraySection bottomTray;

        [Inject]
        public void Construct(
            MainViewModel viewModel,
            IInteractionState interaction,
            IAssetLoader assetLoader,
            ICmsProvider cmsProvider,
            IPortNavigationService portNavigationService,
            IReadOnlySafeAreaState safeAreaState,
            IReadOnlyTutorialGuideState tutorialGuideState)
        {
            this.viewModel = viewModel;
            this.interaction = interaction;
            this.assetLoader = assetLoader;
            this.cmsProvider = cmsProvider;
            this.portNavigationService = portNavigationService;
            this.safeAreaState = safeAreaState;
            this.tutorialGuideState = tutorialGuideState;
        }

        private void Start()
        {
            if (viewModel == null || assetLoader == null || cmsProvider == null)
            {
                Debug.LogError("[BottomTrayView] Dependencies were not injected. BottomTrayView must be created by VContainer (RegisterComponentInNewPrefab).");
                enabled = false;
                return;
            }

            root = GetComponent<UIDocument>().rootVisualElement;
            slab = root.Q<VisualElement>("main-hud__bottom-tray");

            bottomTray = new BottomTraySection(
                root, viewModel, interaction, assetLoader, storageLabel, cmsProvider,
                portNavigationService, tutorialGuideState);
            bottomTray.Setup();

            // Safe-area: pad the tray slab's CONTENT by the insets while the slab itself stays
            // full-bleed. The slab (main-hud__bottom-tray) is position:absolute pinned left/right/
            // bottom = 0 with a dark background + top border; padding insets its flex children (the
            // back button + the cat/item scroll column) inward WITHOUT shrinking the slab's box, so
            // the dark band still spans edge-to-edge while the interactive content clears a side
            // notch / bottom home-indicator. Fed by the SAME centralized SafeAreaState the chrome
            // frame uses (one inset source, one driver). Subscribe + prime so a rebuilt-while-open
            // tray reflects the current insets on its first frame.
            safeAreaState.Insets.ValueChanged += OnSafeInsetsChanged;
            OnSafeInsetsChanged(safeAreaState.Insets.Value);

            // Standalone persistent view: replicate HudViewBase's locale subscription.
            CmsLocalization.LocaleChanged += OnLocaleChanged;
        }

        private void OnDestroy()
        {
            if (safeAreaState != null)
            {
                safeAreaState.Insets.ValueChanged -= OnSafeInsetsChanged;
            }
            CmsLocalization.LocaleChanged -= OnLocaleChanged;
            bottomTray?.Teardown();
        }

        // Inset ONLY the slab's content via padding (pack convention x=left, y=right, z=top,
        // w=bottom — matching SafeAreaState). topPadding is intentionally NOT applied: the slab is
        // bottom-anchored and the top notch never reaches it, and adding top padding would eat into
        // the fixed 260px slab height. Left/right clear a landscape side-notch; bottom clears the
        // home indicator. ReactiveProperty value-diffs, so this only fires on an actual change.
        private void OnSafeInsetsChanged(Vector4 insets)
        {
            if (slab == null)
            {
                return;
            }

            slab.style.paddingLeft = insets.x;
            slab.style.paddingRight = insets.y;
            slab.style.paddingBottom = insets.w;
        }

        // Shortcut accessors forwarded to the hosted section. The active root HUD calls
        // GetShortcut in OnLeaveHud and RestoreShortcut in OnEnterHud so the tray's open/mode/
        // category selection survives a scene swap exactly as it did under MainView. Null-safe:
        // a HUD may enter before Start has run BottomTraySection.Setup (race between the
        // coordinator's first OnEnter and this view's Start), so guard the section ref.
        public object GetShortcut()
        {
            return bottomTray?.GetShortcut();
        }

        public void RestoreShortcut(object shortcut)
        {
            bottomTray?.RestoreShortcut(shortcut);
        }

        // Facility-edit hide/restore, forwarded to the hosted section. HomesteadHud calls these on the
        // facility-edit IsEditing edge so a placed-facility edit hides the tray and restores it (with
        // scroll/category/tier) on exit. Null-safe (the section may not be built yet — see GetShortcut).
        public void BeginEditHide()
        {
            bottomTray?.BeginEditHide();
        }

        public void EndEditRestore()
        {
            bottomTray?.EndEditRestore();
        }

        public bool OnBackRequested()
        {
            return bottomTray != null && bottomTray.OnBackRequested();
        }

        private void OnLocaleChanged()
        {
            bottomTray?.OnLocaleChanged();
        }
    }
}
