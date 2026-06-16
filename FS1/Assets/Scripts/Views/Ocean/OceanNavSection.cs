using UnityEngine.Localization.Settings;
using UnityEngine.UIElements;
using FS1.Core.UI;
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

        private Button portListButton;
        private Button curPosButton;
        private VisualElement portListCol;
        private VisualElement curPosCol;
        private StrokeFillLabel portListLabel;
        private StrokeFillLabel curPosLabel;

        public OceanNavSection(VisualElement root, MainViewModel viewModel,
            IBottomTrayService bottomTrayService, ICameraFollowService cameraFollowService)
            : base(root, viewModel)
        {
            this.bottomTrayService = bottomTrayService;
            this.cameraFollowService = cameraFollowService;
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
            portListCol = root.Q<VisualElement>("main-hud__port-list-col");
            curPosCol = root.Q<VisualElement>("main-hud__cur-pos-col");
            portListLabel = root.Q<StrokeFillLabel>("main-hud__port-list-label");
            curPosLabel = root.Q<StrokeFillLabel>("main-hud__cur-pos-label");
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

        private void OnBottomTrayOpenChanged(bool _)
        {
            RefreshNavigationButtonVisibility();
        }

        private void RefreshLabels()
        {
            SetLabel(portListLabel, "Loc_Nav_PortList");
            SetLabel(curPosLabel, "Loc_Nav_CurPos");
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
        }
    }
}
