using Cysharp.Threading.Tasks;
using UnityEngine.Localization.Settings;
using UnityEngine.UIElements;
using FS1.Cms;
using FS1.Core.Navigation;
using FS1.Core.Toast;
using FS1.Core.UI;
using FS1.ViewModels.Main;
using FS1.Views.Common;
using FS1.Views.Main.Sections;

namespace FS1.Views.Homestead
{
    // Homestead bottom-right buttons (medals): harvest-all / construct / ocean(sail). Hosted by
    // HudChromeView inside the single consolidated main-hud__nav-btns row; the whole group's
    // per-scene visibility is HudChromeView's (the HudChromeSet.HomesteadBottomButtons flag on its
    // container), so this section's only internal visibility term is the bottom-tray-open hide (the
    // tray covers the medals). The ocean red-dot badge keeps its MainViewModel binding. Built as a
    // MainViewSection so it shares the slim-orchestrator + section lifecycle (Setup / Teardown /
    // OnLocaleChanged).
    public sealed class HomesteadBottomButtonsSection : MainViewSection
    {
        private const string LocTable = "CommonUI";

        private readonly IGameSceneService gameScene;

        private Button harvestAllButton;
        private VisualElement harvestAllRedDot;
        private Button constructButton;
        private Button oceanButton;
        private VisualElement oceanRedDot;
        private VisualElement harvestAllCol;
        private VisualElement constructCol;
        private VisualElement oceanCol;
        private StrokeFillLabel harvestAllLabel;
        private StrokeFillLabel constructLabel;
        private StrokeFillLabel oceanLabel;

        // Unlock binders: each owns its button's click (routed through the unlock toast gate) and
        // is the single writer of its column's hidden class — folding the unlock term with the
        // bottom-tray-open hide so the two never fight.
        private UnlockBinder harvestAllBinder;
        private UnlockBinder constructBinder;
        private UnlockBinder oceanBinder;

        public HomesteadBottomButtonsSection(VisualElement root, MainViewModel viewModel, IGameSceneService gameScene)
            : base(root, viewModel)
        {
            this.gameScene = gameScene;
        }

        public override void Setup()
        {
            QueryElements();
            BindEvents();
            RefreshLabels();
            RefreshNavigationButtonVisibility();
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
            harvestAllButton = root.Q<Button>("main-hud__harvest-all-button");
            harvestAllRedDot = root.Q<VisualElement>("main-hud__harvest-all-red-dot");
            constructButton = root.Q<Button>("main-hud__construct-button");
            oceanButton = root.Q<Button>("main-hud__ocean-button");
            oceanRedDot = root.Q<VisualElement>("main-hud__ocean-red-dot");
            harvestAllCol = root.Q<VisualElement>("main-hud__harvest-all-col");
            constructCol = root.Q<VisualElement>("main-hud__construct-col");
            oceanCol = root.Q<VisualElement>("main-hud__ocean-col");
            harvestAllLabel = root.Q<StrokeFillLabel>("main-hud__harvest-all-label");
            constructLabel = root.Q<StrokeFillLabel>("main-hud__construct-label");
            oceanLabel = root.Q<StrokeFillLabel>("main-hud__ocean-label");
        }

        private void BindEvents()
        {
            // Unlock binders own each button's click (the old direct `.clicked +=` is gone so a
            // locked tap can't double-fire) and the column's visibility. extraHidden folds the
            // bottom-tray-open hide (the tray covers the medals) into the binder's single write.
            harvestAllBinder = UnlockBinder.Bind(
                harvestAllButton, harvestAllCol, UnlockNoHarvestAllButton.Value, viewModel,
                OnHarvestAllButtonClicked, () => viewModel.IsBottomTrayOpen.Value);
            constructBinder = UnlockBinder.Bind(
                constructButton, constructCol, UnlockNoConstructButton.Value, viewModel,
                viewModel.OnConstructClicked, () => viewModel.IsBottomTrayOpen.Value);
            oceanBinder = UnlockBinder.Bind(
                oceanButton, oceanCol, UnlockNoOceanButton.Value, viewModel,
                OnOceanButtonClicked, () => viewModel.IsBottomTrayOpen.Value);

            viewModel.IsBottomTrayOpen.ValueChanged += OnBottomTrayOpenChanged;
            viewModel.IsOceanRedDotVisible.ValueChanged += OnOceanRedDotChanged;
            viewModel.IsHarvestRedDotVisible.ValueChanged += OnHarvestRedDotChanged;
            // Initial state — the checkers may have evaluated before this section was set up
            // (entry-point singleton vs lazy HUD spawn).
            OnOceanRedDotChanged(viewModel.IsOceanRedDotVisible.Value);
            OnHarvestRedDotChanged(viewModel.IsHarvestRedDotVisible.Value);
        }

        private void UnbindEvents()
        {
            harvestAllBinder?.Dispose();
            constructBinder?.Dispose();
            oceanBinder?.Dispose();
            harvestAllBinder = null;
            constructBinder = null;
            oceanBinder = null;

            viewModel.IsBottomTrayOpen.ValueChanged -= OnBottomTrayOpenChanged;
            viewModel.IsOceanRedDotVisible.ValueChanged -= OnOceanRedDotChanged;
            viewModel.IsHarvestRedDotVisible.ValueChanged -= OnHarvestRedDotChanged;
        }

        // RedDot badge on the ocean button (fleet parked at an enterable non-homestead port).
        // Pure class toggle — derivation lives in HomesteadOceanButtonRedDotChecker behind the VM property.
        private void OnOceanRedDotChanged(bool visible)
        {
            oceanRedDot?.EnableInClassList("hidden", !visible);
        }

        // RedDot badge on the harvest-all (모두 획득) button: at least one placed facility has
        // collectable output. Pure class toggle — derivation lives in HarvestAllRedDotChecker
        // behind the VM property. Reuses the same icon-red-dot.png badge as the ocean medal.
        private void OnHarvestRedDotChanged(bool visible)
        {
            harvestAllRedDot?.EnableInClassList("hidden", !visible);
        }

        // "모두 획득" (harvest-all). UI event handler → async void with try/catch
        // (CLIENT_RULE §10.7): the VM call awaits the batch endpoint and opens the reward popup
        // on success. Swallow + log any unexpected exception so a click can never escape into
        // Unity's UI event loop.
        private async void OnHarvestAllButtonClicked()
        {
            try
            {
                await viewModel.OnHarvestAllClicked();
            }
            catch (System.Exception e)
            {
                UnityEngine.Debug.LogException(e);
            }
        }

        // Manual Home→Ocean nav, now conditional: if the fleet is parked within enter-distance of a
        // non-homestead port (i.e. the ocean red dot is shown), go straight to that port's PortScene
        // — the UI-only port screen — skipping the ocean view; otherwise sail-view as before.
        // viewModel.EnterablePort is non-null exactly when IsOceanRedDotVisible is true (the tracker
        // writes both atomically), so this routing matches the badge the player sees on this button.
        // Fire-and-forget the gated async transition (overlay cover + readiness gate); StayAndToast
        // on failure so a re-tap retries. The click handler stays sync per the UniTask convention.
        private void OnOceanButtonClicked()
        {
            // 1함대에 편성된 선박이 하나도 없으면 출항할 수 없다 — 토스트 후 return.
            if (!viewModel.HasFirstFleetShip())
            {
                ToastMsg.Show(CmsLocalization.Get(
                    "ConstraintMessage", "Loc_FleetNoShips", "1함대에 편성된 선박이 하나도 없습니다."));
                return;
            }

            CmsPortRow enterablePort = viewModel.EnterablePort;
            if (enterablePort != null)
            {
                gameScene.LoadPortAsync(enterablePort).Forget();
            }
            else
            {
                gameScene.LoadOceanAsync().Forget();
            }
        }

        private void OnBottomTrayOpenChanged(bool _)
        {
            RefreshNavigationButtonVisibility();
        }

        private void RefreshLabels()
        {
            SetLabel(harvestAllLabel, "Loc_Nav_HarvestAll");
            SetLabel(constructLabel, "Loc_Nav_Construct");
            SetLabel(oceanLabel, "Loc_Nav_Ocean");
        }

        private static void SetLabel(StrokeFillLabel label, string key)
        {
            if (label == null)
            {
                return;
            }
            label.text = LocalizationSettings.StringDatabase.GetLocalizedString(LocTable, key);
        }

        // Re-evaluate medal visibility. The binders are the single writers of each column's
        // hidden class; Refresh folds both terms — unlock (visible-when-locked) AND the
        // bottom-tray-open hide (the tray covers the medals). Called on a tray-open change (not
        // an UnlockChanged — the binders self-subscribe to that) and once at Setup.
        // No scene-aware branching here: the Homestead bottom-buttons group is shown only on
        // HomesteadScene (HudChromeView toggles its container by the HudChromeSet.HomesteadBottomButtons flag).
        private void RefreshNavigationButtonVisibility()
        {
            harvestAllBinder?.Refresh();
            constructBinder?.Refresh();
            oceanBinder?.Refresh();
        }
    }
}
