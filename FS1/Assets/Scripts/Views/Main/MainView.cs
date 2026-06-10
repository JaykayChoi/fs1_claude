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

        [SerializeField]
        [Tooltip("Claim-burst particle art (Content/Shared/Art/QuestFx coin/gem/star/orb/sparkle VectorImages, ported from quest.html). HudHeaderSection cycles them across the radial burst particles; safe to leave empty while the burst is dormant.")]
        private VectorImage[] claimBurstIcons;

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
        private PopupFactory<ChatPopupView> chatPopupFactory;
        private ChatPopupViewModel chatPopupViewModel;

        private VisualElement hudRoot;

        private HudHeaderSection hudHeader;
        private ChatSection chat;
        private NavButtonsSection navButtons;
        private BottomTraySection bottomTray;

        [Inject]
        public void Construct(MainViewModel viewModel, PopupManager popupManager, HudManager hudManager, ProductionPopupFactory popupFactory, IGameSceneService gameScene, IInteractionState interaction, IReadOnlyFacilityEditState facilityEditState, IAssetLoader assetLoader, ICmsProvider cmsProvider, IBottomTrayService bottomTrayService, IPortNavigationService portNavigationService, ICameraFollowService cameraFollowService, PopupFactory<ChatPopupView> chatPopupFactory, ChatPopupViewModel chatPopupViewModel)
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

            hudHeader = new HudHeaderSection(root, viewModel, claimBurstIcons);
            chat = new ChatSection(root, viewModel, chatPopupFactory, chatPopupViewModel);
            navButtons = new NavButtonsSection(root, viewModel, gameScene, bottomTrayService, cameraFollowService);
            bottomTray = new BottomTraySection(root, viewModel, interaction, assetLoader, storageLabel, cmsProvider, portNavigationService);

            hudHeader.Setup();
            chat.Setup();
            navButtons.Setup();
            bottomTray.Setup();
        }

        private void OnDestroy()
        {
            FacilityClickHandler.FacilityClicked -= OnFacilityClicked;
            FacilityClickHandler.UnregisterUIDocument(GetComponent<UIDocument>());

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

            // Aggregated shortcut lock (multi-key: dialogue open, build placement, MQ1 cinematic):
            // the WHOLE ESC/back-button chain is inert — including popup-close, which is itself a
            // shortcut. Flows that need their own ESC handling while this is set (e.g. placement
            // cancel) read the keyboard at the scene level, not through this chain.
            if (viewModel.IsShortcutBlocked.Value)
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
