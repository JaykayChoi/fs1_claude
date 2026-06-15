using Cysharp.Threading.Tasks;
using UnityEngine.Localization.Settings;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using FS1.Core.Navigation;
using FS1.Core.UI;
using FS1.Models.Application;
using FS1.ViewModels.Main;

namespace FS1.Views.Main.Sections
{
    public sealed class NavButtonsSection : MainViewSection
    {
        private const string LocTable = "CommonUI";

        private readonly IGameSceneService gameScene;
        private readonly IBottomTrayService bottomTrayService;
        private readonly ICameraFollowService cameraFollowService;

        private Button harvestAllButton;
        private Button constructButton;
        private Button oceanButton;
        private VisualElement oceanRedDot;
        private Button homesteadButton;
        private Button portListButton;
        private Button curPosButton;
        private VisualElement harvestAllCol;
        private VisualElement constructCol;
        private VisualElement oceanCol;
        private VisualElement homesteadCol;
        private VisualElement portListCol;
        private VisualElement curPosCol;
        private StrokeFillLabel harvestAllLabel;
        private StrokeFillLabel constructLabel;
        private StrokeFillLabel oceanLabel;
        private StrokeFillLabel homesteadLabel;
        private StrokeFillLabel portListLabel;
        private StrokeFillLabel curPosLabel;

        public NavButtonsSection(VisualElement root, MainViewModel viewModel, IGameSceneService gameScene, IBottomTrayService bottomTrayService, ICameraFollowService cameraFollowService)
            : base(root, viewModel)
        {
            this.gameScene = gameScene;
            this.bottomTrayService = bottomTrayService;
            this.cameraFollowService = cameraFollowService;
        }

        public override void Setup()
        {
            QueryElements();
            BindEvents();
            // Refresh on BOTH signals. The legacy synchronous LoadScene path made the
            // loaded scene active the instant sceneLoaded fired, so sceneLoaded alone kept
            // visibility correct. The in-game Home↔Ocean transitions now load ADDITIVELY and
            // defer SceneManager.SetActiveScene to the reveal tail — so sceneLoaded fires
            // while the OLD scene is still active (visibility computed for the wrong scene),
            // and the later active-scene swap raises activeSceneChanged, NOT sceneLoaded.
            // Subscribing to activeSceneChanged is what re-runs the refresh after the active
            // scene actually flips; sceneLoaded is kept so any remaining synchronous loads
            // (e.g. SessionRecovery's sync LoadHomestead) still refresh.
            SceneManager.sceneLoaded += OnSceneLoaded;
            SceneManager.activeSceneChanged += OnActiveSceneChanged;
            RefreshLabels();
            RefreshNavigationButtonVisibility();
        }

        public override void Teardown()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.activeSceneChanged -= OnActiveSceneChanged;
            UnbindEvents();
        }

        public override void OnLocaleChanged()
        {
            RefreshLabels();
        }

        private void QueryElements()
        {
            harvestAllButton = root.Q<Button>("main-hud__harvest-all-button");
            constructButton = root.Q<Button>("main-hud__construct-button");
            oceanButton = root.Q<Button>("main-hud__ocean-button");
            oceanRedDot = root.Q<VisualElement>("main-hud__ocean-red-dot");
            homesteadButton = root.Q<Button>("main-hud__homestead-button");
            portListButton = root.Q<Button>("main-hud__port-list-button");
            curPosButton = root.Q<Button>("main-hud__cur-pos-button");
            harvestAllCol = root.Q<VisualElement>("main-hud__harvest-all-col");
            constructCol = root.Q<VisualElement>("main-hud__construct-col");
            oceanCol = root.Q<VisualElement>("main-hud__ocean-col");
            homesteadCol = root.Q<VisualElement>("main-hud__homestead-col");
            portListCol = root.Q<VisualElement>("main-hud__port-list-col");
            curPosCol = root.Q<VisualElement>("main-hud__cur-pos-col");
            harvestAllLabel = root.Q<StrokeFillLabel>("main-hud__harvest-all-label");
            constructLabel = root.Q<StrokeFillLabel>("main-hud__construct-label");
            oceanLabel = root.Q<StrokeFillLabel>("main-hud__ocean-label");
            homesteadLabel = root.Q<StrokeFillLabel>("main-hud__homestead-label");
            portListLabel = root.Q<StrokeFillLabel>("main-hud__port-list-label");
            curPosLabel = root.Q<StrokeFillLabel>("main-hud__cur-pos-label");
        }

        private void BindEvents()
        {
            if (harvestAllButton != null) harvestAllButton.clicked += OnHarvestAllButtonClicked;
            if (constructButton != null) constructButton.clicked += viewModel.OnConstructClicked;
            if (oceanButton != null) oceanButton.clicked += OnOceanButtonClicked;
            if (homesteadButton != null) homesteadButton.clicked += OnHomesteadButtonClicked;
            if (portListButton != null) portListButton.clicked += OnPortListButtonClicked;
            if (curPosButton != null) curPosButton.clicked += OnCurPosButtonClicked;
            viewModel.IsBottomTrayOpen.ValueChanged += OnBottomTrayOpenChanged;
            viewModel.IsOceanRedDotVisible.ValueChanged += OnOceanRedDotChanged;
            // Initial state — the tracker may have evaluated before this
            // section was set up (entry-point singleton vs lazy HUD spawn).
            OnOceanRedDotChanged(viewModel.IsOceanRedDotVisible.Value);
        }

        private void UnbindEvents()
        {
            if (harvestAllButton != null) harvestAllButton.clicked -= OnHarvestAllButtonClicked;
            if (constructButton != null) constructButton.clicked -= viewModel.OnConstructClicked;
            if (oceanButton != null) oceanButton.clicked -= OnOceanButtonClicked;
            if (homesteadButton != null) homesteadButton.clicked -= OnHomesteadButtonClicked;
            if (portListButton != null) portListButton.clicked -= OnPortListButtonClicked;
            if (curPosButton != null) curPosButton.clicked -= OnCurPosButtonClicked;
            viewModel.IsBottomTrayOpen.ValueChanged -= OnBottomTrayOpenChanged;
            viewModel.IsOceanRedDotVisible.ValueChanged -= OnOceanRedDotChanged;
        }

        // RedDot badge on the ocean button (fleet parked at an enterable
        // non-homestead port). Pure class toggle — derivation lives in
        // OceanRedDotTracker behind the ViewModel property.
        private void OnOceanRedDotChanged(bool visible)
        {
            oceanRedDot?.EnableInClassList("hidden", !visible);
        }

        // "모두 획득" (harvest-all). UI event handler → async void with try/catch
        // (CLIENT_RULE §10.7): the VM call awaits the batch endpoint and opens the reward
        // popup on success. Swallow + log any unexpected exception so a click can never
        // escape into Unity's UI event loop.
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

        // Manual Home→Ocean nav. Fire-and-forget the gated async transition (overlay
        // cover + Ocean-ready gate); StayAndToast on failure so a re-tap retries. The
        // click handler stays sync per the UniTask convention.
        private void OnOceanButtonClicked() => gameScene.LoadOceanAsync().Forget();

        // Manual Ocean→Home nav. StayAndToast — a failure keeps the player on OceanScene
        // with an error toast and a clean re-tap.
        private void OnHomesteadButtonClicked() =>
            gameScene.LoadHomesteadFromGameAsync(TransitionFailureMode.StayAndToast).Forget();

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

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            RefreshNavigationButtonVisibility();
        }

        // Raised by SceneManager.SetActiveScene in the gated transition's reveal tail — the
        // moment the destination scene actually becomes active. This is the signal that
        // makes RefreshNavigationButtonVisibility see the correct active scene after an
        // additive Home↔Ocean swap (sceneLoaded fired too early, while the old scene was
        // still active). previous/next are unused: the refresh re-reads GetActiveScene.
        private void OnActiveSceneChanged(Scene previous, Scene next)
        {
            RefreshNavigationButtonVisibility();
        }

        private void RefreshLabels()
        {
            SetLabel(harvestAllLabel, "Loc_Nav_HarvestAll");
            SetLabel(constructLabel, "Loc_Nav_Construct");
            SetLabel(oceanLabel, "Loc_Nav_Ocean");
            SetLabel(homesteadLabel, "Loc_Nav_Homestead");
            SetLabel(portListLabel, "Loc_Nav_PortList");
            SetLabel(curPosLabel, "Loc_Nav_CurPos");
        }

        private static void SetLabel(StrokeFillLabel label, string key)
        {
            if (label == null) return;
            label.text = LocalizationSettings.StringDatabase.GetLocalizedString(LocTable, key);
        }

        private void RefreshNavigationButtonVisibility()
        {
            string sceneName = SceneManager.GetActiveScene().name;
            bool inHome = sceneName == SceneNames.Homestead;
            bool inOcean = sceneName == SceneNames.Ocean;
            bool catalogOpen = viewModel != null && viewModel.IsBottomTrayOpen.Value;

            if (harvestAllCol != null)
            {
                harvestAllCol.EnableInClassList("hidden", !inHome || catalogOpen);
            }

            if (constructCol != null)
            {
                constructCol.EnableInClassList("hidden", !inHome || catalogOpen);
            }

            if (oceanCol != null)
            {
                oceanCol.EnableInClassList("hidden", !inHome || catalogOpen);
            }

            if (homesteadCol != null)
            {
                homesteadCol.EnableInClassList("hidden", !inOcean || catalogOpen);
            }

            if (portListCol != null)
            {
                portListCol.EnableInClassList("hidden", !inOcean || catalogOpen);
            }

            if (curPosCol != null)
            {
                curPosCol.EnableInClassList("hidden", !inOcean || catalogOpen);
            }
        }
    }
}
