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
    // Shared persistent bottom tray. One instance, reused by both scene HUDs (Build mode on
    // Homestead, PortList mode on Ocean) — the mode is driven by BottomTrayState /
    // IBottomTrayService, not by which HUD is active. Hosts the existing BottomTraySection
    // against its own document root. Standalone persistent view (NOT a HudViewBase), like
    // TopBarView / HudChromeView: it lives across scenes and replicates HudViewBase's locale
    // subscription itself.
    //
    // The per-HUD shortcut save/restore + back handling that MainView delegated to its bottom
    // tray are exposed here as public methods (GetShortcut / RestoreShortcut / OnBackRequested);
    // HomesteadHud and OceanHud resolve this view through DI and forward their OnEnterHud /
    // OnLeaveHud / OnBackRequested into these — so the single shared tray preserves the exact
    // shortcut behavior MainView had, without duplicating tray logic per HUD.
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

        private VisualElement root;
        private BottomTraySection bottomTray;

        [Inject]
        public void Construct(
            MainViewModel viewModel,
            IInteractionState interaction,
            IAssetLoader assetLoader,
            ICmsProvider cmsProvider,
            IPortNavigationService portNavigationService)
        {
            this.viewModel = viewModel;
            this.interaction = interaction;
            this.assetLoader = assetLoader;
            this.cmsProvider = cmsProvider;
            this.portNavigationService = portNavigationService;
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

            bottomTray = new BottomTraySection(
                root, viewModel, interaction, assetLoader, storageLabel, cmsProvider,
                portNavigationService);
            bottomTray.Setup();

            // Standalone persistent view: replicate HudViewBase's locale subscription.
            CmsLocalization.LocaleChanged += OnLocaleChanged;
        }

        private void OnDestroy()
        {
            CmsLocalization.LocaleChanged -= OnLocaleChanged;
            bottomTray?.Teardown();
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
