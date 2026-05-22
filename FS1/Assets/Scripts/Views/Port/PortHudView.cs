using FS1.Core.Navigation;
using FS1.Core.Toast;
using FS1.Core.UI;
using FS1.Models.Application;
using FS1.ViewModels.Port;
using UnityEngine;
using UnityEngine.UIElements;
using VContainer;

namespace FS1.Views.Port
{
    // Full-screen Port HUD that opens when the user presses 입장 on PortPopup.
    // Inherits HudViewBase: visibility is toggled via display:Flex/None by
    // HudManager.NavigateTo/GoBack; locale changes fire OnLocaleChanged
    // regardless of visibility (HudViewBase auto-subscribes).
    //
    // Layout/typography matches reference/claude_design/port.html exactly via
    // port-hud-view.uss. 여관 tile now opens the Inn HUD; the other three
    // building tiles remain stub toasts until their per-building screens land.
    [RequireComponent(typeof(UIDocument))]
    public sealed class PortHudView : HudViewBase
    {
        private PortHudViewModel viewModel;
        private IInnHudService innHudService;
        private ITradeHudService tradeHudService;
        private IPortHudService portHudService;

        private Label cityNameLabel;
        private Button bldGov;
        private Button bldTrade;
        private Button bldInn;
        private Button bldHarbor;

        [Inject]
        public void Construct(
            PortHudViewModel viewModel,
            IInnHudService innHudService,
            ITradeHudService tradeHudService,
            IPortHudService portHudService)
        {
            this.viewModel = viewModel;
            this.innHudService = innHudService;
            this.tradeHudService = tradeHudService;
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
            bldGov = root.Q<Button>("port-hud__bld--gov");
            bldTrade = root.Q<Button>("port-hud__bld--trade");
            bldInn = root.Q<Button>("port-hud__bld--inn");
            bldHarbor = root.Q<Button>("port-hud__bld--harbor");

            // Investment-rank list — mouse drag-to-scroll per UI_TOOLKIT.md §3
            // (UI Toolkit doesn't drag on mouse natively; touch elastic is on
            // via the touch-scroll-type="Elastic" UXML attribute).
            var rankList = root.Q<ScrollView>("port-hud__rank-list");
            if (rankList != null)
            {
                ScrollViewDragScroll.Enable(rankList, ScrollAxis.Vertical);
            }

            if (bldGov != null) bldGov.clicked += OnBldGovClicked;
            if (bldTrade != null) bldTrade.clicked += OnBldTradeClicked;
            if (bldInn != null) bldInn.clicked += OnBldInnClicked;
            if (bldHarbor != null) bldHarbor.clicked += OnBldHarborClicked;

            if (viewModel != null)
            {
                viewModel.PortName.ValueChanged += OnPortNameChanged;
                OnPortNameChanged(viewModel.PortName.Value);
            }
        }

        private void OnDestroy()
        {
            if (bldGov != null) bldGov.clicked -= OnBldGovClicked;
            if (bldTrade != null) bldTrade.clicked -= OnBldTradeClicked;
            if (bldInn != null) bldInn.clicked -= OnBldInnClicked;
            if (bldHarbor != null) bldHarbor.clicked -= OnBldHarborClicked;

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

        // Drop the null-conditional: if VContainer failed to inject these the
        // app is in an unrecoverable state and we want the NullReferenceException
        // surfaced immediately (silent dead buttons are worse than loud crashes).
        private void OnBldGovClicked()    => ShowStubToast("총독부");
        private void OnBldTradeClicked()  => tradeHudService.Open();
        private void OnBldInnClicked()    => innHudService.Open();
        private void OnBldHarborClicked() => ShowStubToast("출항소");

        private static void ShowStubToast(string buildingName)
        {
            Debug.Log($"[PortHud] {buildingName} click stub");
            ToastMsg.Show($"{buildingName} (구현 예정)");
        }
    }
}
