using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Localization;
using UnityEngine.UIElements;
using FS1.Cms;
using FS1.Core.Assets;
using FS1.Core.DI;
using FS1.Core.Navigation;
using FS1.Core.Popup;
using FS1.Factories;
using FS1.Game.World;
using FS1.Game.World.Homestead;
using FS1.Models.Application;
using FS1.ViewModels.Chat;
using FS1.ViewModels.Main;
using FS1.Views.Chat;
using FS1.Views.Main.Sections;
using VContainer;

namespace FS1.Views.Main
{
    public sealed class MainView : HudViewBase
    {
        [SerializeField]
        private LocalizedString storageLabel;

        private MainViewModel viewModel;
        private PopupManager popupManager;
        private HudManager hudManager;
        private ProductionPopupFactory popupFactory;
        private IGameSceneService gameScene;
        private IInteractionState interaction;
        private IReadOnlyFacilityEditState facilityEditState;
        private IAssetLoader assetLoader;
        private ICmsProvider cmsProvider;
        private IBottomTrayService bottomTrayService;
        private IPortNavigationService portNavigationService;
        private ICameraFollowService cameraFollowService;
        private IReadOnlyHudThemeState themeState;
        private PopupFactory<ChatPopupView> chatPopupFactory;
        private ChatPopupViewModel chatPopupViewModel;

        private const string LightThemeClass = "main-hud--light";

        private VisualElement hudRoot;

        private HudHeaderSection hudHeader;
        private ChatSection chat;
        private NavButtonsSection navButtons;
        private BottomTraySection bottomTray;

        [Inject]
        public void Construct(MainViewModel viewModel, PopupManager popupManager, HudManager hudManager, ProductionPopupFactory popupFactory, IGameSceneService gameScene, IInteractionState interaction, IReadOnlyFacilityEditState facilityEditState, IAssetLoader assetLoader, ICmsProvider cmsProvider, IBottomTrayService bottomTrayService, IPortNavigationService portNavigationService, ICameraFollowService cameraFollowService, IReadOnlyHudThemeState themeState, PopupFactory<ChatPopupView> chatPopupFactory, ChatPopupViewModel chatPopupViewModel)
        {
            this.viewModel = viewModel;
            this.popupManager = popupManager;
            this.hudManager = hudManager;
            this.popupFactory = popupFactory;
            this.gameScene = gameScene;
            this.interaction = interaction;
            this.facilityEditState = facilityEditState;
            this.assetLoader = assetLoader;
            this.cmsProvider = cmsProvider;
            this.bottomTrayService = bottomTrayService;
            this.portNavigationService = portNavigationService;
            this.cameraFollowService = cameraFollowService;
            this.themeState = themeState;
            this.chatPopupFactory = chatPopupFactory;
            this.chatPopupViewModel = chatPopupViewModel;
        }

        private void Start()
        {
            if (viewModel == null || popupManager == null || hudManager == null || popupFactory == null)
            {
                Debug.LogError("[MainView] Dependencies were not injected. MainView must be created by VContainer (RegisterComponentInNewPrefab).");
                enabled = false;
                return;
            }

            hudManager.SetRoot(this);
            FacilityClickHandler.FacilityClicked += OnFacilityClicked;
            FacilityClickHandler.RegisterUIDocument(GetComponent<UIDocument>());

            hudRoot = root.Q<VisualElement>("main-hud");

            hudHeader = new HudHeaderSection(root, viewModel);
            chat = new ChatSection(root, viewModel, chatPopupFactory, chatPopupViewModel);
            navButtons = new NavButtonsSection(root, viewModel, gameScene, bottomTrayService, cameraFollowService);
            bottomTray = new BottomTraySection(root, viewModel, interaction, assetLoader, storageLabel, cmsProvider, portNavigationService);

            hudHeader.Setup();
            chat.Setup();
            navButtons.Setup();
            bottomTray.Setup();

            if (themeState != null)
            {
                themeState.CurrentTheme.ValueChanged += OnThemeChanged;
                OnThemeChanged(themeState.CurrentTheme.Value);
            }
        }

        private void OnDestroy()
        {
            FacilityClickHandler.FacilityClicked -= OnFacilityClicked;
            FacilityClickHandler.UnregisterUIDocument(GetComponent<UIDocument>());

            if (themeState != null)
            {
                themeState.CurrentTheme.ValueChanged -= OnThemeChanged;
            }

            hudHeader?.Teardown();
            chat?.Teardown();
            navButtons?.Teardown();
            bottomTray?.Teardown();
        }

        private void Update()
        {
            if (Keyboard.current == null || !Keyboard.current.escapeKey.wasPressedThisFrame)
            {
                return;
            }

            if (popupManager != null && popupManager.HandleBackButton())
            {
                return;
            }

            if (hudManager != null && hudManager.HandleBackButton())
            {
                return;
            }

            viewModel.ToggleMenu();
        }

        private void OnThemeChanged(HudTheme theme)
        {
            hudRoot?.EnableInClassList(LightThemeClass, theme == HudTheme.Light);
        }

        protected override void OnLocaleChanged()
        {
            hudHeader?.OnLocaleChanged();
            chat?.OnLocaleChanged();
            navButtons?.OnLocaleChanged();
            bottomTray?.OnLocaleChanged();
        }

        protected override void OnEnterHud(object shortcut)
        {
            bottomTray?.RestoreShortcut(shortcut);
        }

        protected override object OnLeaveHud()
        {
            return bottomTray?.GetShortcut();
        }

        public override bool OnBackRequested()
        {
            return bottomTray != null && bottomTray.OnBackRequested();
        }

        private void OnFacilityClicked(FacilityId facilityId)
        {
            if (facilityEditState != null && facilityEditState.IsEditing.Value)
            {
                return;
            }
            popupFactory.Open(facilityId);
        }
    }
}
