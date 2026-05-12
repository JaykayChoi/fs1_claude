using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using FS1.Core.Navigation;
using FS1.ViewModels.Main;

namespace FS1.Views.Main.Sections
{
    public sealed class NavButtonsSection : MainViewSection
    {
        private readonly IGameSceneService gameScene;

        private Button constructButton;
        private Button oceanButton;
        private Button homesteadButton;
        private Button portListButton;
        private VisualElement harvestAllCol;
        private VisualElement constructCol;
        private VisualElement oceanCol;
        private VisualElement homesteadCol;
        private VisualElement portListCol;

        public NavButtonsSection(VisualElement root, MainViewModel viewModel, IGameSceneService gameScene)
            : base(root, viewModel)
        {
            this.gameScene = gameScene;
        }

        public override void Setup()
        {
            QueryElements();
            BindEvents();
            SceneManager.sceneLoaded += OnSceneLoaded;
            RefreshNavigationButtonVisibility();
        }

        public override void Teardown()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            UnbindEvents();
        }

        private void QueryElements()
        {
            constructButton = root.Q<Button>("main-hud__construct-button");
            oceanButton = root.Q<Button>("main-hud__ocean-button");
            homesteadButton = root.Q<Button>("main-hud__homestead-button");
            portListButton = root.Q<Button>("main-hud__port-list-button");
            harvestAllCol = root.Q<VisualElement>("main-hud__harvest-all-col");
            constructCol = root.Q<VisualElement>("main-hud__construct-col");
            oceanCol = root.Q<VisualElement>("main-hud__ocean-col");
            homesteadCol = root.Q<VisualElement>("main-hud__homestead-col");
            portListCol = root.Q<VisualElement>("main-hud__port-list-col");
        }

        private void BindEvents()
        {
            if (constructButton != null) constructButton.clicked += viewModel.OnConstructClicked;
            if (oceanButton != null) oceanButton.clicked += OnOceanButtonClicked;
            if (homesteadButton != null) homesteadButton.clicked += OnHomesteadButtonClicked;
            if (portListButton != null) portListButton.clicked += OnPortListButtonClicked;
            viewModel.IsBuildCatalogOpen.ValueChanged += OnBuildCatalogOpenChanged;
        }

        private void UnbindEvents()
        {
            if (constructButton != null) constructButton.clicked -= viewModel.OnConstructClicked;
            if (oceanButton != null) oceanButton.clicked -= OnOceanButtonClicked;
            if (homesteadButton != null) homesteadButton.clicked -= OnHomesteadButtonClicked;
            if (portListButton != null) portListButton.clicked -= OnPortListButtonClicked;
            viewModel.IsBuildCatalogOpen.ValueChanged -= OnBuildCatalogOpenChanged;
        }

        private void OnOceanButtonClicked() => gameScene.LoadOcean();

        private void OnHomesteadButtonClicked() => gameScene.LoadHomestead();

        private void OnPortListButtonClicked()
        {
            // TODO: open port list popup
        }

        private void OnBuildCatalogOpenChanged(bool _)
        {
            RefreshNavigationButtonVisibility();
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            RefreshNavigationButtonVisibility();
        }

        private void RefreshNavigationButtonVisibility()
        {
            string sceneName = SceneManager.GetActiveScene().name;
            bool inHome = sceneName == "HomesteadScene";
            bool inOcean = sceneName == "OceanScene";
            bool catalogOpen = viewModel != null && viewModel.IsBuildCatalogOpen.Value;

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
                homesteadCol.EnableInClassList("hidden", !inOcean);
            }

            if (portListCol != null)
            {
                portListCol.EnableInClassList("hidden", !inOcean);
            }
        }
    }
}
