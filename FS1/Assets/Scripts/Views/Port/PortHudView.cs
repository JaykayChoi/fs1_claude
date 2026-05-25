using FS1.Core.Navigation;
using FS1.Core.Toast;
using FS1.Core.UI;
using FS1.Models.Application;
using FS1.ViewModels.Port;
using UnityEngine;
using UnityEngine.Localization.Settings;
using UnityEngine.UIElements;
using VContainer;

namespace FS1.Views.Port
{
    // Full-screen Port HUD that opens when the user presses 입장 on PortPopup.
    // Inherits HudViewBase: visibility is toggled via display:Flex/None by
    // HudManager.NavigateTo/GoBack; locale changes fire OnLocaleChanged
    // regardless of visibility (HudViewBase auto-subscribes).
    //
    // Layout/typography matches reference/claude_design/port.html via
    // port-hud-view.uss. 여관 / 교역소 tiles open their respective HUDs; the
    // other two (공관 / 출항소) still emit stub toasts until their per-building
    // screens land. All visible labels (building names + stat headings) are
    // driven from the CommonUI localization table so KR/EN copy stays in sync
    // with the rest of the UI.
    [RequireComponent(typeof(UIDocument))]
    public sealed class PortHudView : HudViewBase
    {
        // CommonUI table entries for every label this View paints. The four
        // building names live on tiles below; the two stat headings (발전도 /
        // 투자 순위) live on the left city card. Keys are co-located so any
        // future rename is one edit.
        private const string LocTableName = "CommonUI";
        private const string LocBuildingGovKey = "Loc_Port_Building_Gov";
        private const string LocBuildingTradeKey = "Loc_Port_Building_Trade";
        private const string LocBuildingInnKey = "Loc_Port_Building_Inn";
        private const string LocBuildingHarborKey = "Loc_Port_Building_Harbor";
        private const string LocDevelopmentKey = "Loc_Port_Development";
        private const string LocInvestRankKey = "Loc_Port_InvestRank";

        private PortHudViewModel viewModel;
        private IInnHudService innHudService;
        private IMarketHudService marketHudService;
        private IPortHudService portHudService;

        private Label cityNameLabel;
        private Button buildingGov;
        private Button buildingTrade;
        private Button buildingInn;
        private Button buildingHarbor;

        // Labels driven by CommonUI keys (refreshed on locale change).
        private Label buildingNameGovLabel;
        private Label buildingNameTradeLabel;
        private Label buildingNameInnLabel;
        private Label buildingNameHarborLabel;
        private Label developmentLabel;
        private Label investRankLabel;

        [Inject]
        public void Construct(
            PortHudViewModel viewModel,
            IInnHudService innHudService,
            IMarketHudService marketHudService,
            IPortHudService portHudService)
        {
            this.viewModel = viewModel;
            this.innHudService = innHudService;
            this.marketHudService = marketHudService;
            this.portHudService = portHudService;
        }

        // Hide the root in Awake (before UIDocument's first frame paint) to
        // avoid a one-frame flash at default display:Flex on the initial
        // gameplay-scene load — the eager Resolve happens in OnSceneLoaded so
        // by the time Start runs the UXML has already had a chance to paint.
        protected override void Awake()
        {
            base.Awake();
            root.style.display = DisplayStyle.None;
        }

        private void Start()
        {
            // `root` is cached in HudViewBase.Awake. Query lazily here so the
            // UIDocument hierarchy is fully initialized.
            cityNameLabel = root.Q<Label>("port-hud__city-name");
            buildingGov = root.Q<Button>("port-hud__building--gov");
            buildingTrade = root.Q<Button>("port-hud__building--trade");
            buildingInn = root.Q<Button>("port-hud__building--inn");
            buildingHarbor = root.Q<Button>("port-hud__building--harbor");

            buildingNameGovLabel = root.Q<Label>("port-hud__building-name--gov");
            buildingNameTradeLabel = root.Q<Label>("port-hud__building-name--trade");
            buildingNameInnLabel = root.Q<Label>("port-hud__building-name--inn");
            buildingNameHarborLabel = root.Q<Label>("port-hud__building-name--harbor");
            developmentLabel = root.Q<Label>("port-hud__stat-lbl--development");
            investRankLabel = root.Q<Label>("port-hud__stat-lbl--rank");

            RefreshLocalizedLabels();

            // Investment-rank list — mouse drag-to-scroll per UI_TOOLKIT.md §3
            // (UI Toolkit doesn't drag on mouse natively; touch elastic is on
            // via the touch-scroll-type="Elastic" UXML attribute).
            var rankList = root.Q<ScrollView>("port-hud__rank-list");
            if (rankList != null)
            {
                ScrollViewDragScroll.Enable(rankList, ScrollAxis.Vertical);
            }

            if (buildingGov != null) buildingGov.clicked += OnBuildingGovClicked;
            if (buildingTrade != null) buildingTrade.clicked += OnBuildingTradeClicked;
            if (buildingInn != null) buildingInn.clicked += OnBuildingInnClicked;
            if (buildingHarbor != null) buildingHarbor.clicked += OnBuildingHarborClicked;

            if (viewModel != null)
            {
                viewModel.PortName.ValueChanged += OnPortNameChanged;
                OnPortNameChanged(viewModel.PortName.Value);
            }
        }

        private void OnDestroy()
        {
            if (buildingGov != null) buildingGov.clicked -= OnBuildingGovClicked;
            if (buildingTrade != null) buildingTrade.clicked -= OnBuildingTradeClicked;
            if (buildingInn != null) buildingInn.clicked -= OnBuildingInnClicked;
            if (buildingHarbor != null) buildingHarbor.clicked -= OnBuildingHarborClicked;

            if (viewModel != null)
            {
                viewModel.PortName.ValueChanged -= OnPortNameChanged;
            }
        }

        protected override void OnEnterHud(object shortcut)
        {
            // No internal state to restore — port name comes from PortHudState
            // and is refreshed by the ValueChanged subscription. The `shortcut`
            // argument is unused.
        }

        protected override object OnLeaveHud()
        {
            return null;
        }

        // HudViewBase auto-subscribes to CmsLocalization.LocaleChanged so this
        // fires whenever the active locale flips, regardless of visibility.
        // Refresh all CommonUI-driven labels so KR↔EN swaps stay in sync.
        protected override void OnLocaleChanged()
        {
            RefreshLocalizedLabels();
        }

        // ESC / system back routes through HudManager.HandleBackButton, which
        // calls OnBackRequested before falling through to GoBack. Closing
        // through PortHudService keeps portHudState.IsActive in sync with the
        // navigation stack — without this override, GoBack would hide the View
        // but leave IsActive=true, leaving TopBar's port-center + close-row
        // overlays visible over MainView.
        public override bool OnBackRequested()
        {
            portHudService.Close();
            return true;
        }

        private void OnPortNameChanged(string newName)
        {
            if (cityNameLabel != null)
            {
                cityNameLabel.text = newName ?? string.Empty;
            }
        }

        private void RefreshLocalizedLabels()
        {
            SetLocalized(buildingNameGovLabel, LocBuildingGovKey);
            SetLocalized(buildingNameTradeLabel, LocBuildingTradeKey);
            SetLocalized(buildingNameInnLabel, LocBuildingInnKey);
            SetLocalized(buildingNameHarborLabel, LocBuildingHarborKey);
            SetLocalized(developmentLabel, LocDevelopmentKey);
            SetLocalized(investRankLabel, LocInvestRankKey);
        }

        private static void SetLocalized(Label label, string key)
        {
            if (label == null)
            {
                return;
            }
            label.text = LocalizationSettings.StringDatabase
                .GetLocalizedString(LocTableName, key);
        }

        // Drop the null-conditional: if VContainer failed to inject these the
        // app is in an unrecoverable state and we want the NullReferenceException
        // surfaced immediately (silent dead buttons are worse than loud crashes).
        // The two stub tiles fall through ShowStubToast with their displayed
        // localized name so the toast reads correctly in the current locale.
        private void OnBuildingGovClicked()    => ShowStubToast(buildingNameGovLabel?.text);
        private void OnBuildingTradeClicked()  => marketHudService.Open();
        private void OnBuildingInnClicked()    => innHudService.Open();
        private void OnBuildingHarborClicked() => ShowStubToast(buildingNameHarborLabel?.text);

        private static void ShowStubToast(string buildingName)
        {
            Debug.Log($"[PortHud] {buildingName} click stub");
            ToastMsg.Show($"{buildingName} (구현 예정)");
        }
    }
}
