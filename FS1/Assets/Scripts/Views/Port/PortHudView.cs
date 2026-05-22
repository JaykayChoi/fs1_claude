using FS1.Core.Navigation;
using FS1.Core.Toast;
using FS1.Core.UI;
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
    // port-hud-view.uss. Building tile clicks are currently stubs that emit a
    // toast — real per-building screens are tracked as follow-up tasks in the
    // consensus plan ADR.
    [RequireComponent(typeof(UIDocument))]
    public sealed class PortHudView : HudViewBase
    {
        private PortHudViewModel viewModel;

        private Label cityNameLabel;
        private Button bldGov;
        private Button bldTrade;
        private Button bldInn;
        private Button bldHarbor;

        [Inject]
        public void Construct(PortHudViewModel viewModel)
        {
            this.viewModel = viewModel;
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

            // HudViewBase doesn't hide the root in Awake (display starts at
            // whatever the prefab UXML serializes). Start hidden so the HUD only
            // appears after HudManager.NavigateTo flips it.
            root.style.display = DisplayStyle.None;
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

        private void OnPortNameChanged(string newName)
        {
            if (cityNameLabel != null)
            {
                cityNameLabel.text = newName ?? string.Empty;
            }
        }

        private void OnBldGovClicked()    => ShowStubToast("총독부");
        private void OnBldTradeClicked()  => ShowStubToast("교역소");
        private void OnBldInnClicked()    => ShowStubToast("여관");
        private void OnBldHarborClicked() => ShowStubToast("출항소");

        private static void ShowStubToast(string buildingName)
        {
            Debug.Log($"[PortHud] {buildingName} click stub");
            ToastMsg.Show($"{buildingName} (구현 예정)");
        }
    }
}
