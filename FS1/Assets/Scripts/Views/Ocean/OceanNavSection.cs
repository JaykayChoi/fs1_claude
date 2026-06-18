using UnityEngine.Localization.Settings;
using UnityEngine.UIElements;
using FS1.Core.Toast;
using FS1.Core.UI;
using FS1.Factories;
using FS1.Models.Application;
using FS1.ViewModels.Main;
using FS1.Views.Main.Sections;

namespace FS1.Views.Ocean
{
    // Ocean-only nav medals (bottom-right): cur-pos / port-list. Extracted from
    // NavButtonsSection's ocean branch. Because OceanHud owns only its own buttons, the old
    // cross-scene .hidden toggling is gone — only the bottom-tray-open hide remains (the
    // PortList tray covers the medals). Built as a MainViewSection so it shares the section
    // lifecycle (Setup / Teardown / OnLocaleChanged) used across the HUD.
    public sealed class OceanNavSection : MainViewSection
    {
        private const string LocTable = "CommonUI";

        private readonly IBottomTrayService bottomTrayService;
        private readonly ICameraFollowService cameraFollowService;
        private readonly ConfirmPopupFactory confirmPopupFactory;
        private readonly IPortNavigationService portNavigationService;

        private Button portListButton;
        private Button curPosButton;
        private Button returnHomeButton;
        private VisualElement portListCol;
        private VisualElement curPosCol;
        private VisualElement returnHomeCol;
        private StrokeFillLabel portListLabel;
        private StrokeFillLabel curPosLabel;
        private StrokeFillLabel returnHomeLabel;

        public OceanNavSection(VisualElement root, MainViewModel viewModel,
            IBottomTrayService bottomTrayService, ICameraFollowService cameraFollowService,
            ConfirmPopupFactory confirmPopupFactory, IPortNavigationService portNavigationService)
            : base(root, viewModel)
        {
            this.bottomTrayService = bottomTrayService;
            this.cameraFollowService = cameraFollowService;
            this.confirmPopupFactory = confirmPopupFactory;
            this.portNavigationService = portNavigationService;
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
            portListButton = root.Q<Button>("main-hud__port-list-button");
            curPosButton = root.Q<Button>("main-hud__cur-pos-button");
            returnHomeButton = root.Q<Button>("main-hud__return-home-button");
            portListCol = root.Q<VisualElement>("main-hud__port-list-col");
            curPosCol = root.Q<VisualElement>("main-hud__cur-pos-col");
            returnHomeCol = root.Q<VisualElement>("main-hud__return-home-col");
            portListLabel = root.Q<StrokeFillLabel>("main-hud__port-list-label");
            curPosLabel = root.Q<StrokeFillLabel>("main-hud__cur-pos-label");
            returnHomeLabel = root.Q<StrokeFillLabel>("main-hud__return-home-label");
        }

        private void BindEvents()
        {
            if (portListButton != null)
            {
                portListButton.clicked += OnPortListButtonClicked;
            }
            if (curPosButton != null)
            {
                curPosButton.clicked += OnCurPosButtonClicked;
            }
            if (returnHomeButton != null)
            {
                returnHomeButton.clicked += OnReturnHomeButtonClicked;
            }
            viewModel.IsBottomTrayOpen.ValueChanged += OnBottomTrayOpenChanged;
        }

        private void UnbindEvents()
        {
            if (portListButton != null)
            {
                portListButton.clicked -= OnPortListButtonClicked;
            }
            if (curPosButton != null)
            {
                curPosButton.clicked -= OnCurPosButtonClicked;
            }
            if (returnHomeButton != null)
            {
                returnHomeButton.clicked -= OnReturnHomeButtonClicked;
            }
            viewModel.IsBottomTrayOpen.ValueChanged -= OnBottomTrayOpenChanged;
        }

        private void OnPortListButtonClicked()
        {
            bottomTrayService.OpenPortList();
        }

        private void OnCurPosButtonClicked()
        {
            cameraFollowService.FocusFleet();
        }

        // "귀항": confirm first, then sail the fleet home. The confirm popup text is
        // resolved here (the shared ConfirmPopupView takes a plain string per open);
        // the 확인/취소 button labels are the popup's defaults, so they are not passed.
        // On 확인, RequestReturnHome bridges to the Ocean scene (OceanSceneManager),
        // which resolves the home port + dock tile and issues the fleet move.
        private void OnReturnHomeButtonClicked()
        {
            // Already moored at the homestead → skip the confirm popup and the move; just toast
            // a notice. Uses the same docked-at-home judgment as the homestead ship-arrival path
            // (via MainViewModel → FleetDockStatus), so this fires exactly when the fleet is
            // shown docked.
            if (viewModel.IsFirstFleetDockedAtHome())
            {
                ToastMsg.Show(LocalizationSettings.StringDatabase.GetLocalizedString(
                    LocTable, "Loc_ReturnHome_AlreadyHome"));
                return;
            }

            string prompt = LocalizationSettings.StringDatabase.GetLocalizedString(
                LocTable, "Loc_ReturnHome_Prompt");
            confirmPopupFactory.Open(prompt, onConfirm: portNavigationService.RequestReturnHome);
        }

        private void OnBottomTrayOpenChanged(bool _)
        {
            RefreshNavigationButtonVisibility();
        }

        private void RefreshLabels()
        {
            SetLabel(portListLabel, "Loc_Nav_PortList");
            SetLabel(curPosLabel, "Loc_Nav_CurPos");
            SetLabel(returnHomeLabel, "Loc_Nav_ReturnHome");
        }

        private static void SetLabel(StrokeFillLabel label, string key)
        {
            if (label == null)
            {
                return;
            }
            label.text = LocalizationSettings.StringDatabase.GetLocalizedString(LocTable, key);
        }

        // Hide the ocean medals while the bottom tray (PortList) is open — the tray covers
        // them. No scene-aware branching: OceanHud is only ever active on OceanScene.
        private void RefreshNavigationButtonVisibility()
        {
            bool catalogOpen = viewModel != null && viewModel.IsBottomTrayOpen.Value;
            portListCol?.EnableInClassList("hidden", catalogOpen);
            curPosCol?.EnableInClassList("hidden", catalogOpen);
            returnHomeCol?.EnableInClassList("hidden", catalogOpen);
        }
    }
}
