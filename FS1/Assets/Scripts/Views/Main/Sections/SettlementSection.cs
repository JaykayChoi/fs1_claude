using Cysharp.Threading.Tasks;
using UnityEngine.Localization.Settings;
using UnityEngine.UIElements;
using FS1.Core.Navigation;
using FS1.Core.UI;
using FS1.ViewModels.Main;

namespace FS1.Views.Main.Sections
{
    // The settlement (정착지) medal — the Ocean→Homestead "go home" button. Lives in the
    // shared chrome layer (HudChromeView), not in either per-scene HUD, because it is a
    // chrome region toggled by HudChromeSet.HomesteadButton (Ocean shows it, Homestead hides
    // it). Extracted verbatim from NavButtonsSection's homestead branch: the same
    // gameScene.LoadHomesteadFromGameAsync click, the same Loc_Nav_Homestead label, and the
    // same locale refresh. The per-scene .hidden toggling that NavButtonsSection used to do
    // is gone — HudChromeView toggles the column root by the HomesteadButton flag instead.
    public sealed class SettlementSection : MainViewSection
    {
        private const string LocTable = "CommonUI";

        private readonly IGameSceneService gameScene;

        // Tray-open hide uses a class DISTINCT from `.hidden` because HudChromeView already
        // toggles `.hidden` on this same column by the HudChromeSet.HomesteadButton flag — a
        // second `.hidden` writer would race the flag on scene swaps. The column hides if either
        // class is present (both are display:none).
        private const string TrayHiddenClass = "main-hud__medal-col--tray-hidden";

        private Button homesteadButton;
        private StrokeFillLabel homesteadLabel;
        private VisualElement homesteadCol;

        public SettlementSection(VisualElement root, MainViewModel viewModel, IGameSceneService gameScene)
            : base(root, viewModel)
        {
            this.gameScene = gameScene;
        }

        public override void Setup()
        {
            QueryElements();
            BindEvents();
            RefreshLabels();
            RefreshTrayHide();
        }

        public override void Teardown()
        {
            UnbindEvents();
        }

        public override void OnLocaleChanged()
        {
            RefreshLabels();
        }

        private void QueryElements()
        {
            homesteadButton = root.Q<Button>("main-hud__homestead-button");
            homesteadLabel = root.Q<StrokeFillLabel>("main-hud__homestead-label");
            homesteadCol = root.Q<VisualElement>("main-hud__homestead-col");
        }

        private void BindEvents()
        {
            if (homesteadButton != null)
            {
                homesteadButton.clicked += OnHomesteadButtonClicked;
            }
            // Hide the 정착지 medal while the bottom tray (PortList in Ocean) is open — the tray
            // covers the bottom-right medal row, and chrome now renders ABOVE the tray
            // (sortingOrder 1) so the medal is no longer hidden by z-order coverage. Mirrors
            // OceanBottomButtonsSection's tray-open hide of its own cols.
            viewModel.IsBottomTrayOpen.ValueChanged += OnBottomTrayOpenChanged;
        }

        private void UnbindEvents()
        {
            if (homesteadButton != null)
            {
                homesteadButton.clicked -= OnHomesteadButtonClicked;
            }
            viewModel.IsBottomTrayOpen.ValueChanged -= OnBottomTrayOpenChanged;
        }

        private void OnBottomTrayOpenChanged(bool _)
        {
            RefreshTrayHide();
        }

        private void RefreshTrayHide()
        {
            bool trayOpen = viewModel != null && viewModel.IsBottomTrayOpen.Value;
            homesteadCol?.EnableInClassList(TrayHiddenClass, trayOpen);
        }

        // Manual Ocean→Home nav. StayAndToast — a failure keeps the player on OceanScene
        // with an error toast and a clean re-tap. Fire-and-forget the gated async transition;
        // the click handler stays sync per the UniTask convention.
        private void OnHomesteadButtonClicked() =>
            gameScene.LoadHomesteadFromGameAsync(TransitionFailureMode.StayAndToast).Forget();

        private void RefreshLabels()
        {
            if (homesteadLabel == null)
            {
                return;
            }
            homesteadLabel.text =
                LocalizationSettings.StringDatabase.GetLocalizedString(LocTable, "Loc_Nav_Homestead");
        }
    }
}
