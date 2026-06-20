using Cysharp.Threading.Tasks;
using FS1.Backend;
using FS1.Core.Navigation;
using FS1.Core.Toast;
using FS1.Core.UI;
using FS1.Factories;
using FS1.Models.Application;
using FS1.ViewModels.Port;
using UnityEngine;
using UnityEngine.Localization.Settings;
using UnityEngine.UIElements;
using VContainer;

namespace FS1.Views.Port
{
    // Full-screen Port HUD shown as the PortScene root HUD (via PortHudService.Open).
    // Inherits HudViewBase: visibility is toggled via display:Flex/None; locale
    // changes fire OnLocaleChanged regardless of visibility (HudViewBase
    // auto-subscribes).
    //
    // Layout/typography matches reference/claude_design/port2.html via
    // port-hud-view.uss: a painted harbor background, a top-center port name, a
    // left investment-rank panel (placeholder data), and a centered bottom row of
    // four building buttons. 여관 opens its HUD overlay; 교역소 opens the Market popup
    // (PopupFactory<MarketPopupView>); 출항소 leaves the port for the Ocean scene; 총독부
    // still emits a stub toast until its per-building screen lands. The port name binds to PortHudState.PortName (CMS Port.Name);
    // the four building labels and the rank heading are driven from the CommonUI
    // localization table (StrokeFillLabel) so KR/EN copy stays in sync.
    [RequireComponent(typeof(UIDocument))]
    public sealed class PortHudView : HudViewBase
    {
        // CommonUI table entries for every localized label this View paints. The
        // four building names live on the bottom buttons; the rank heading sits on
        // the left panel. Keys are co-located so any future rename is one edit.
        private const string LocTableName = "CommonUI";
        private const string LocBuildingGovKey = "Loc_Port_Building_Gov";
        private const string LocBuildingTradeKey = "Loc_Port_Building_Trade";
        private const string LocBuildingInnKey = "Loc_Port_Building_Inn";
        private const string LocBuildingHarborKey = "Loc_Port_Building_Harbor";
        private const string LocInvestRankKey = "Loc_Port_InvestRank";

        private PortHudViewModel viewModel;
        private PopupFactory<InnPopupView> innPopupFactory;
        private PopupFactory<MarketPopupView> marketPopupFactory;
        private IGameSceneService gameScene;
        private IPortBackend portBackend;
        private IReadOnlyPortHudState portHudState;

        private StrokeFillLabel portNameLabel;
        private Button buildingGov;
        private Button buildingTrade;
        private Button buildingInn;
        private Button buildingHarbor;

        // Labels driven by CommonUI keys (refreshed on locale change).
        private StrokeFillLabel buildingNameGovLabel;
        private StrokeFillLabel buildingNameTradeLabel;
        private StrokeFillLabel buildingNameInnLabel;
        private StrokeFillLabel buildingNameHarborLabel;
        private StrokeFillLabel investRankLabel;

        [Inject]
        public void Construct(
            PortHudViewModel viewModel,
            PopupFactory<InnPopupView> innPopupFactory,
            PopupFactory<MarketPopupView> marketPopupFactory,
            IGameSceneService gameScene,
            IPortBackend portBackend,
            IReadOnlyPortHudState portHudState)
        {
            this.viewModel = viewModel;
            this.innPopupFactory = innPopupFactory;
            this.marketPopupFactory = marketPopupFactory;
            this.gameScene = gameScene;
            this.portBackend = portBackend;
            this.portHudState = portHudState;
        }

        // Hide the root in Awake (before UIDocument's first frame paint) to avoid a
        // one-frame flash at default display:Flex on the initial gameplay-scene
        // load — the eager Resolve happens in OnSceneLoaded so by the time Start
        // runs the UXML has already had a chance to paint.
        protected override void Awake()
        {
            base.Awake();
            root.style.display = DisplayStyle.None;
        }

        private void Start()
        {
            // `root` is cached in HudViewBase.Awake. Query lazily here so the
            // UIDocument hierarchy is fully initialized.
            portNameLabel = root.Q<StrokeFillLabel>("port-hud__port-name");
            buildingGov = root.Q<Button>("port-hud__building--gov");
            buildingTrade = root.Q<Button>("port-hud__building--trade");
            buildingInn = root.Q<Button>("port-hud__building--inn");
            buildingHarbor = root.Q<Button>("port-hud__building--harbor");

            buildingNameGovLabel = root.Q<StrokeFillLabel>("port-hud__building-name--gov");
            buildingNameTradeLabel = root.Q<StrokeFillLabel>("port-hud__building-name--trade");
            buildingNameInnLabel = root.Q<StrokeFillLabel>("port-hud__building-name--inn");
            buildingNameHarborLabel = root.Q<StrokeFillLabel>("port-hud__building-name--harbor");
            investRankLabel = root.Q<StrokeFillLabel>("port-hud__rank-title");

            RefreshLocalizedLabels();

            if (buildingGov != null) buildingGov.clicked += OnBuildingGovClicked;
            if (buildingInn != null) buildingInn.clicked += OnBuildingInnClicked;
            if (buildingHarbor != null) buildingHarbor.clicked += OnBuildingHarborClicked;

            // 교역소 (trade) is a server-dependent feature; the offline Steam build has
            // no LocalTradeBackend (deferred — C5) and binds RemoteTradeBackend whose
            // lobbyd is unreachable. Per STEAM_BUILD_MODE, hide the entry point in the
            // Steam release build so the player never reaches a hanging trade call.
            // Non-Steam builds wire the button normally.
#if FS1_STEAM_RELEASE
            if (buildingTrade != null) buildingTrade.style.display = DisplayStyle.None;
#else
            if (buildingTrade != null) buildingTrade.clicked += OnBuildingTradeClicked;
#endif

            if (viewModel != null)
            {
                viewModel.PortName.ValueChanged += OnPortNameChanged;
                OnPortNameChanged(viewModel.PortName.Value);
            }
        }

        private void OnDestroy()
        {
            if (buildingGov != null) buildingGov.clicked -= OnBuildingGovClicked;
            if (buildingInn != null) buildingInn.clicked -= OnBuildingInnClicked;
            if (buildingHarbor != null) buildingHarbor.clicked -= OnBuildingHarborClicked;
#if !FS1_STEAM_RELEASE
            if (buildingTrade != null) buildingTrade.clicked -= OnBuildingTradeClicked;
#endif

            if (viewModel != null)
            {
                viewModel.PortName.ValueChanged -= OnPortNameChanged;
            }
        }

        protected override void OnEnterHud(object shortcut)
        {
            // No internal state to restore — port name comes from PortHudState and
            // is refreshed by the ValueChanged subscription. `shortcut` is unused.
            //
            // Warm the current port's inn snapshot on PortScene entry (the spec's
            // "PortScene 입장 시 crew/port_status 호출") so the server (re)generates +
            // persists the inn before the player opens the 여관 popup. Fire-and-forget;
            // the InnPopup re-validates + re-fetches on open if its cache is expired.
            if (portHudState.CurrentPort != null)
            {
                portBackend.ReqCrewPortStatusAsync(portHudState.CurrentPort.GetCmsType()).Forget();
            }
        }

        protected override object OnLeaveHud()
        {
            return null;
        }

        // HudViewBase auto-subscribes to CmsLocalization.LocaleChanged so this fires
        // whenever the active locale flips, regardless of visibility. Refresh all
        // CommonUI-driven labels so KR↔EN swaps stay in sync.
        protected override void OnLocaleChanged()
        {
            RefreshLocalizedLabels();
        }

        // ESC / system back routes through HudManager.HandleBackButton, which calls
        // OnBackRequested before falling through to GoBack. The Port HUD is the
        // PortScene ROOT (not an overlay over Ocean), and PortScene has no defined
        // return destination yet (deferred C4). So consume ESC as a no-op here
        // rather than closing onto a blank root. Inn/Market overlays opened ON TOP
        // of Port handle their own back via their own currentView; this only
        // affects ESC when the Port HUD itself is the top.
        public override bool OnBackRequested()
        {
            return true;
        }

        private void OnPortNameChanged(string newName)
        {
            if (portNameLabel != null)
            {
                portNameLabel.text = newName ?? string.Empty;
            }
        }

        private void RefreshLocalizedLabels()
        {
            SetLocalized(buildingNameGovLabel, LocBuildingGovKey);
            SetLocalized(buildingNameTradeLabel, LocBuildingTradeKey);
            SetLocalized(buildingNameInnLabel, LocBuildingInnKey);
            SetLocalized(buildingNameHarborLabel, LocBuildingHarborKey);
            SetLocalized(investRankLabel, LocInvestRankKey);
        }

        private static void SetLocalized(StrokeFillLabel label, string key)
        {
            if (label == null)
            {
                return;
            }
            label.text = LocalizationSettings.StringDatabase
                .GetLocalizedString(LocTableName, key);
        }

        // Drop the null-conditional on the services: if VContainer failed to inject
        // these the app is in an unrecoverable state and we want the
        // NullReferenceException surfaced immediately (silent dead buttons are worse
        // than loud crashes). 여관 opens the Inn popup (over the Port HUD, no TopBar
        // overlay); 교역소 opens the Market popup; 출항소 leaves the port for the Ocean scene
        // (the coordinator disposes the Port base entry on the scene swap — see
        // PersistentHudCoordinator.OnActiveSceneChanged); only 총독부 remains a stub toast
        // until its screen lands (localized name reads per locale).
        private void OnBuildingGovClicked()    => ShowStubToast(buildingNameGovLabel?.text);
        private void OnBuildingTradeClicked()  => marketPopupFactory.Open();
        private void OnBuildingInnClicked()    => innPopupFactory.Open();
        private void OnBuildingHarborClicked() => gameScene.LoadOcean();

        private static void ShowStubToast(string buildingName)
        {
            Debug.Log($"[PortHud] {buildingName} click stub");
            ToastMsg.Show($"{buildingName} (구현 예정)");
        }
    }
}
