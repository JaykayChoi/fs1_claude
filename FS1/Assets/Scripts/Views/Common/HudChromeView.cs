using System;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UIElements;
using FS1.Cms;
using FS1.Core.Assets;
using FS1.Core.Navigation;
using FS1.Core.UI;
using FS1.Factories;
using FS1.Game.World.Homestead;
using FS1.Models.Application;
using FS1.ViewModels.Chat;
using FS1.ViewModels.Common;
using FS1.ViewModels.Main;
using FS1.Views.Chat;
using FS1.Views.Homestead;
using FS1.Views.Main.Sections;
using FS1.Views.Ocean;
using VContainer;

namespace FS1.Views.Common
{
    // The single always-on persistent HUD chrome layer. Owns EVERY persistent screen-edge region
    // inside one safe-area frame: currency pills + overlay title/close (folded in from the former
    // TopBar), profile, quest, chat bar, top-right cluster, and ALL corner nav medals (settlement,
    // the Homestead group, the Ocean group). Shows/hides each region AND each currency pill per
    // active scene by the single HudChromeSet (the currency pill bits were folded in from the
    // former HudCurrencySet). This View knows NOTHING about which scene is active: it subscribes to
    // IReadOnlyHudOverlayState.CurrentChrome and toggles each region's / pill's .hidden by
    // (set & flag) != 0.
    //
    // Standalone persistent view (NOT a HudViewBase): it lives across scenes and never participates
    // in the HudManager root stack. This chrome is always on; the thin scene-default root HUD
    // (HomesteadHud / OceanHud / PortHudView) declares which regions + pills each scene wants via
    // its base entry, and this View toggles them by HudChromeSet — it never inspects which scene is
    // active. It owns the
    // chrome sections against its own document root, subscribes CmsLocalization.LocaleChanged itself
    // (HudViewBase's mechanism, replicated since this is not a HudViewBase), and pins the single
    // main-hud__safe-frame from the centralized SafeAreaState (no GeometryChangedEvent path) so the
    // absolutely-positioned corner blocks (chat bottom-left, settlement bottom-right) clear a notch.
    [RequireComponent(typeof(UIDocument))]
    public sealed class HudChromeView : MonoBehaviour
    {
        private const string HiddenClass = "hidden";
        // Modifier classes for the folded currency/title/close region (former TopBarView).
        private const string PortCenterShowClass = "top-bar__port-center--show";
        private const string CloseRowShowClass = "top-bar__close-row--show";
        private const string StorageOverClass = "top-bar__storage--over";

        [SerializeField]
        [Tooltip("Claim-burst particle art (Content/Shared/Art/QuestFx coin/gem/star/orb/sparkle VectorImages, ported from quest.html). HudHeaderSection cycles them across the radial burst particles; safe to leave empty while the burst is dormant.")]
        private VectorImage[] claimBurstIcons;

        private MainViewModel viewModel;
        private IReadOnlyHudOverlayState overlayState;
        private PopupFactory<ChatPopupView> chatPopupFactory;
        private ChatPopupViewModel chatPopupViewModel;
        private IGameSceneService gameScene;
        private IReadOnlySafeAreaState safeAreaState;
        // Pass-through deps for the hosted OceanBottomButtonsSection. All four are PROJECT-scope Singletons
        // (ProjectLifetimeScope), so the always-on chrome resolves them with no scene-lifetime
        // conflict — this is the accepted ctor-inflation SRP trade for one alignment parent.
        private IBottomTrayService bottomTrayService;
        private ICameraFollowService cameraFollowService;
        private ConfirmPopupFactory confirmPopupFactory;
        private IPortNavigationService portNavigationService;
        // Folded-in currency/title/close (former TopBarView) deps. topBarViewModel supplies the
        // currency label strings; iconService loads pill icons via Addressables; overlay (writable)
        // is needed only for the close button's RequestCloseTop. The currency-pill visibility and
        // overlay title/IsActive are read from overlayState (read-only). NOTE: overlay and
        // overlayState are the SAME HudOverlayState singleton — two interface views (writable vs
        // read-only), not two separate dependencies.
        private TopBarViewModel topBarViewModel;
        private IItemIconService iconService;
        private IHudOverlayState overlay;
        // The 함대 편성(FleetPopup) opener for the top-right fleet button. Passed through to
        // HudHeaderSection, which owns the fleet button's unlock-gated click. HudChromeView is a
        // HUD-chrome adapter, so it MAY hold this infra factory directly (CLIENT_RULE §10.2 —
        // designated infra services), mirroring how it already holds chatPopupFactory /
        // confirmPopupFactory for its hosted sections.
        private FleetPopupFactory fleetPopupFactory;

        // The 거래소 HUD opener for the expand-row auction button — the same HudHeaderSection
        // pass-through as fleetPopupFactory (designated infra service, CLIENT_RULE §10.2).
        private IAuctionHudService auctionHudService;

        // The 길드 HUD opener for the top-right guild button — the same HudHeaderSection
        // pass-through as auctionHudService (designated infra service, CLIENT_RULE §10.2).
        private IGuildHudService guildHudService;

        // The 친구 팝업(FriendPopupView) opener for the top-right friend button — a parameterless
        // PopupFactory threaded straight into HudHeaderSection, exactly like chatPopupFactory. A
        // HUD-chrome adapter MAY hold this infra factory directly (CLIENT_RULE §10.2).
        private PopupFactory<FS1.Views.Friend.FriendPopupView> friendPopupFactory;

        // Opens the MainQuestGuide highlight when the quest section is tapped and no reward is
        // claimable — the same HudHeaderSection pass-through as auctionHudService.
        private IMainQuestGuideService mainQuestGuideService;

        // Idle auto-trigger notifier — a pass-through into HudHeaderSection, which subscribes so an
        // idle-driven synthetic quest-section tap runs OnQuestClicked (CLIENT_RULE §10.2 infra).
        private IQuestIdleTriggerNotifier questIdleTrigger;

        // Read-only friend-visit state — a pass-through into HudHeaderSection, which uses it ONLY to
        // suppress the idle quest-section hint while visiting a friend's homestead (the Quest region
        // is hidden in visitor mode). Read-only Application State on a HUD-chrome adapter (CLIENT_RULE §10.2).
        private IReadOnlyFriendVisitState friendVisitState;

        private VisualElement root;
        private VisualElement safeFrame;

        // Currency/title/close elements folded in from TopBarView.
        private StrokeFillLabel goldLabel;
        private StrokeFillLabel gemLabel;
        private StrokeFillLabel crewLabel;
        private StrokeFillLabel storageLabel;
        private VisualElement portCenter;
        private VisualElement closeRow;
        private VisualElement portFlag;
        private Label titleLabel;
        private Button closeButton;

        // Currency pill VisualElements paired with the HudChromeSet flag that gates each. Same
        // (flag, element) table idiom as the chrome regions table — a new pill is one entry here.
        // Pills now ride the SAME HudChromeSet that drives the regions (the currency bits were
        // folded in from the former HudCurrencySet), so both tables are toggled by the single
        // CurrentChrome subscription in OnChromeChanged.
        private (HudChromeSet Flag, VisualElement Element)[] pills;

        private VisualElement profileRoot;
        private VisualElement questRoot;
        private VisualElement topRightRoot;
        private VisualElement settlementCol;
        private VisualElement homesteadBottomGroup;
        private VisualElement oceanBottomGroup;
        private VisualElement visitorBottomGroup;

        private HudHeaderSection hudHeader;
        private ChatSection chat;
        private SettlementSection settlement;
        private HomesteadBottomButtonsSection homesteadBottomButtons;
        private OceanBottomButtonsSection oceanBottomButtons;
        private VisitorBottomButtonsSection visitorBottomButtons;

        // Region root paired with the HudChromeSet flag that gates its visibility. Populated
        // in Start; iterated in OnChromeChanged. Same (flag, element) table idiom as
        // TopBarView.pills — adding a region is one new entry here + one new UXML element.
        private (HudChromeSet Flag, VisualElement Element)[] regions;

        [Inject]
        public void Construct(
            MainViewModel viewModel,
            IReadOnlyHudOverlayState overlayState,
            PopupFactory<ChatPopupView> chatPopupFactory,
            ChatPopupViewModel chatPopupViewModel,
            IGameSceneService gameScene,
            IReadOnlySafeAreaState safeAreaState,
            IBottomTrayService bottomTrayService,
            ICameraFollowService cameraFollowService,
            ConfirmPopupFactory confirmPopupFactory,
            IPortNavigationService portNavigationService,
            TopBarViewModel topBarViewModel,
            IItemIconService iconService,
            IHudOverlayState overlay,
            FleetPopupFactory fleetPopupFactory,
            IAuctionHudService auctionHudService,
            IGuildHudService guildHudService,
            PopupFactory<FS1.Views.Friend.FriendPopupView> friendPopupFactory,
            IMainQuestGuideService mainQuestGuideService,
            IQuestIdleTriggerNotifier questIdleTrigger,
            IReadOnlyFriendVisitState friendVisitState)
        {
            this.viewModel = viewModel;
            this.overlayState = overlayState;
            this.chatPopupFactory = chatPopupFactory;
            this.chatPopupViewModel = chatPopupViewModel;
            this.gameScene = gameScene;
            this.safeAreaState = safeAreaState;
            this.bottomTrayService = bottomTrayService;
            this.cameraFollowService = cameraFollowService;
            this.confirmPopupFactory = confirmPopupFactory;
            this.portNavigationService = portNavigationService;
            this.topBarViewModel = topBarViewModel;
            this.iconService = iconService;
            this.overlay = overlay;
            this.fleetPopupFactory = fleetPopupFactory;
            this.auctionHudService = auctionHudService;
            this.guildHudService = guildHudService;
            this.friendPopupFactory = friendPopupFactory;
            this.mainQuestGuideService = mainQuestGuideService;
            this.questIdleTrigger = questIdleTrigger;
            this.friendVisitState = friendVisitState;
        }

        private void Start()
        {
            if (viewModel == null || overlayState == null || chatPopupFactory == null)
            {
                Debug.LogError("[HudChromeView] Dependencies were not injected. HudChromeView must be created by VContainer (RegisterComponentInNewPrefab).");
                enabled = false;
                return;
            }

            var doc = GetComponent<UIDocument>();
            UIToolkitHitTest.RegisterUIDocument(doc);
            root = doc.rootVisualElement;

            safeFrame = root.Q<VisualElement>("main-hud__safe-frame");

            profileRoot = root.Q<VisualElement>("main-hud__profile");
            questRoot = root.Q<VisualElement>("main-hud__quest");
            topRightRoot = root.Q<VisualElement>("main-hud__top-right");
            settlementCol = root.Q<VisualElement>("main-hud__homestead-col");
            homesteadBottomGroup = root.Q<VisualElement>("main-hud__homestead-bottom-group");
            oceanBottomGroup = root.Q<VisualElement>("main-hud__ocean-bottom-group");
            visitorBottomGroup = root.Q<VisualElement>("main-hud__visitor-bottom-group");

            // Tap-anywhere-on-chrome dismisses an open bottom tray. A capture-phase (TrickleDown)
            // PointerDown on the profile / quest / top-right roots closes the tray BEFORE the tap's
            // own action runs on PointerUp — so tapping any of these persistent regions (a button OR
            // its dead-space, unlocked OR locked-and-toasting) first closes the tray, then performs
            // its thing. No StopPropagation, so the tapped button's own click and the quest Clickable
            // still fire; the tray (order-0 UIDocument) and this chrome (order-1) are separate
            // documents, so closing the tray never disturbs the pressed element's PointerUp. World
            // facility taps go through FacilityClickHandler (Pointer.current) and never reach here, so
            // they keep behaving exactly as before. The medals / settlement / chat roots are
            // intentionally NOT registered — they already hide while the tray is open. The top-right
            // root is picking-Ignore, but an Ignore ancestor still sits on a pickable child's
            // propagation path, so this one handler covers all its buttons (incl. the expand-row).
            profileRoot?.RegisterCallback<PointerDownEvent>(OnChromePointerDown, TrickleDown.TrickleDown);
            questRoot?.RegisterCallback<PointerDownEvent>(OnChromePointerDown, TrickleDown.TrickleDown);
            topRightRoot?.RegisterCallback<PointerDownEvent>(OnChromePointerDown, TrickleDown.TrickleDown);

            // Region registry — flag → region root. Order does not affect rendering; it only
            // affects iteration order in OnChromeChanged. Chat is intentionally absent: the
            // chat-bar element has multiple visibility owners (tray/popup/unlock + the chrome
            // flag), so ChatSection is the SINGLE writer of its hidden class and reads the
            // HudChromeSet.Chat flag itself (via the injected overlay state) — registering it
            // here too would re-introduce a last-writer-wins race on the same element.
            regions = new (HudChromeSet, VisualElement)[]
            {
                (HudChromeSet.Profile, profileRoot),
                (HudChromeSet.Quest, questRoot),
                (HudChromeSet.TopRightButtons, topRightRoot),
                (HudChromeSet.HomesteadButton, settlementCol),
                // Scene-exclusive medal groups inside the single nav row. The active scene's
                // PushBase ORs in exactly one of these; the inactive groups collapse (display:none).
                // The visitor group is on only while visiting a friend's homestead (HomesteadHud's
                // visitor PushBase set), and its set omits both the homestead and ocean groups, so
                // at most one of the three ever renders.
                (HudChromeSet.HomesteadBottomButtons, homesteadBottomGroup),
                (HudChromeSet.OceanBottomButtons, oceanBottomGroup),
                (HudChromeSet.VisitorBottomButtons, visitorBottomGroup),
            };

            // Safe-area: inset the single safe-frame from the centralized SafeAreaState. The frame
            // is a position:absolute positioned ancestor, so writing its left/right/top/bottom
            // moves the WHOLE chrome region — including the absolutely-positioned corner blocks
            // (chat bottom-left, settlement bottom-right) that root padding could never shift. This
            // View no longer computes safe-area or listens to GeometryChangedEvent; SafeAreaDriver
            // is the sole recompute trigger (it also catches the same-pixel landscape↔landscape
            // notch flip, which fires no GeometryChangedEvent). Subscribe + prime so a
            // rebuilt-while-active chrome reflects the current insets on its first frame.
            safeAreaState.Insets.ValueChanged += OnSafeInsetsChanged;
            OnSafeInsetsChanged(safeAreaState.Insets.Value);

            // Host the existing chrome sections against THIS document's root. Their Q queries
            // resolve against the hud-chrome.uxml markup (same main-hud__* names).
            hudHeader = new HudHeaderSection(
                root, viewModel, claimBurstIcons, fleetPopupFactory, auctionHudService,
                guildHudService, friendPopupFactory, mainQuestGuideService, questIdleTrigger,
                friendVisitState);
            chat = new ChatSection(root, viewModel, chatPopupFactory, chatPopupViewModel, overlayState);
            settlement = new SettlementSection(root, viewModel, gameScene);
            // The per-scene medal groups, formerly hosted by the deleted HomesteadHud / OceanHud.
            // Same MainViewSection hosting contract as the sections above — construct against THIS
            // document's root (the medals' main-hud__* elements live here now), Setup/Teardown/
            // OnLocaleChanged fanned out below. Their .hidden by-flag toggle is HudChromeView's
            // (the regions table); the sections only own clicks, labels, red dots, and the
            // tray-open hide on each medal column.
            homesteadBottomButtons = new HomesteadBottomButtonsSection(root, viewModel, gameScene);
            oceanBottomButtons = new OceanBottomButtonsSection(
                root, viewModel, bottomTrayService, cameraFollowService,
                confirmPopupFactory, portNavigationService);
            // The single 돌아가기 (go-home) medal, shown only while visiting a friend's homestead.
            // Owns just the go-home click (→ gameScene.ReturnFromFriendVisitAsync) and its label;
            // its group's by-flag .hidden toggle is HudChromeView's (the regions table above).
            visitorBottomButtons = new VisitorBottomButtonsSection(root, viewModel, gameScene);

            hudHeader.Setup();
            chat.Setup();
            settlement.Setup();
            homesteadBottomButtons.Setup();
            oceanBottomButtons.Setup();
            visitorBottomButtons.Setup();

            SetupTopBar();

            // Chrome-flag subscription. Same decoupling as TopBarView: subscribe + prime so a
            // rebuilt-while-active chrome reflects the current top entry on its first frame.
            overlayState.CurrentChrome.ValueChanged += OnChromeChanged;
            OnChromeChanged(overlayState.CurrentChrome.Value);

            // Standalone persistent view: replicate HudViewBase's locale subscription.
            CmsLocalization.LocaleChanged += OnLocaleChanged;
        }

        // Currency pills + overlay title/close, folded in from the deleted TopBarView. Queries the
        // top-bar__* elements (now in hud-chrome.uxml), binds the currency labels from
        // TopBarViewModel, builds the pill (flag, element) table, and toggles the port-center title +
        // close-row by HudOverlayState IsActive/CurrentTitle, forwarding the X click to
        // RequestCloseTop. Pill VISIBILITY is driven by the single CurrentChrome subscription
        // (OnChromeChanged), not here — the currency bits live in HudChromeSet now. Subscribe +
        // prime so a rebuilt-while-active chrome reflects current state.
        private void SetupTopBar()
        {
            goldLabel = root.Q<StrokeFillLabel>("top-bar__gold-label");
            gemLabel = root.Q<StrokeFillLabel>("top-bar__gem-label");
            crewLabel = root.Q<StrokeFillLabel>("top-bar__crew-label");
            storageLabel = root.Q<StrokeFillLabel>("top-bar__storage-label");

            portCenter = root.Q<VisualElement>("top-bar__port-center");
            closeRow = root.Q<VisualElement>("top-bar__close-row");
            portFlag = root.Q<VisualElement>("top-bar__port-flag");
            titleLabel = root.Q<Label>("top-bar__title");
            closeButton = root.Q<Button>("top-bar__close-button");

            // Pill registry — flag → pill element. Storage is flag-gated like the others (Homestead
            // shows it, Ocean hides it); the over-capacity red modifier on the inner label is
            // independent of this toggle. The flags are the currency bits of HudChromeSet (folded
            // in from the former HudCurrencySet) so OnChromeChanged toggles pills and regions alike.
            pills = new (HudChromeSet, VisualElement)[]
            {
                (HudChromeSet.Gold, root.Q<VisualElement>("top-bar__pill--gold")),
                (HudChromeSet.Gem, root.Q<VisualElement>("top-bar__pill--gem")),
                (HudChromeSet.Crew, root.Q<VisualElement>("top-bar__pill--crew")),
                (HudChromeSet.Storage, root.Q<VisualElement>("top-bar__pill--storage")),
            };

            // Pill icons via Addressables (shared IItemIconService cache). Crew is NOT addressable —
            // its icon is a static USS url() (Resources/Art/UI/Icons), so no runtime load for it.
            LoadPillIcon(root.Q<VisualElement>("top-bar__res-ico--gold"), "Item_Gold");
            LoadPillIcon(root.Q<VisualElement>("top-bar__res-ico--diamond"), "Item_Diamond");
            LoadPillIcon(root.Q<VisualElement>("top-bar__res-ico--storage"), "Icon_Facility_Storage");

            topBarViewModel.Gold.ValueChanged += OnGoldChanged;
            topBarViewModel.GemCount.ValueChanged += OnGemChanged;
            topBarViewModel.Crew.ValueChanged += OnCrewChanged;
            topBarViewModel.StorageCapacity.ValueChanged += OnStorageCapacityChanged;
            topBarViewModel.IsStorageOver.ValueChanged += OnStorageOverChanged;

            OnGoldChanged(topBarViewModel.Gold.Value);
            OnGemChanged(topBarViewModel.GemCount.Value);
            OnCrewChanged(topBarViewModel.Crew.Value);
            OnStorageCapacityChanged(topBarViewModel.StorageCapacity.Value);
            OnStorageOverChanged(topBarViewModel.IsStorageOver.Value);

            // Pills are toggled by the single CurrentChrome subscription wired in Start
            // (OnChromeChanged), since the currency bits now live in HudChromeSet — no separate
            // currency subscription here. Only the title / close / icon state remains TopBar-local.
            overlayState.IsActive.ValueChanged += OnOverlayActiveChanged;
            overlayState.CurrentTitle.ValueChanged += OnOverlayTitleChanged;
            overlayState.ShowIcon.ValueChanged += OnShowIconChanged;

            OnOverlayActiveChanged(overlayState.IsActive.Value);
            OnOverlayTitleChanged(overlayState.CurrentTitle.Value);
            OnShowIconChanged(overlayState.ShowIcon.Value);

            if (closeButton != null)
            {
                closeButton.clicked += OnCloseClicked;
            }
        }

        private void OnDestroy()
        {
            UIToolkitHitTest.UnregisterUIDocument(GetComponent<UIDocument>());

            profileRoot?.UnregisterCallback<PointerDownEvent>(OnChromePointerDown, TrickleDown.TrickleDown);
            questRoot?.UnregisterCallback<PointerDownEvent>(OnChromePointerDown, TrickleDown.TrickleDown);
            topRightRoot?.UnregisterCallback<PointerDownEvent>(OnChromePointerDown, TrickleDown.TrickleDown);

            if (safeAreaState != null)
            {
                safeAreaState.Insets.ValueChanged -= OnSafeInsetsChanged;
            }

            if (overlayState != null)
            {
                overlayState.CurrentChrome.ValueChanged -= OnChromeChanged;
                overlayState.IsActive.ValueChanged -= OnOverlayActiveChanged;
                overlayState.CurrentTitle.ValueChanged -= OnOverlayTitleChanged;
                overlayState.ShowIcon.ValueChanged -= OnShowIconChanged;
            }

            if (topBarViewModel != null)
            {
                topBarViewModel.Gold.ValueChanged -= OnGoldChanged;
                topBarViewModel.GemCount.ValueChanged -= OnGemChanged;
                topBarViewModel.Crew.ValueChanged -= OnCrewChanged;
                topBarViewModel.StorageCapacity.ValueChanged -= OnStorageCapacityChanged;
                topBarViewModel.IsStorageOver.ValueChanged -= OnStorageOverChanged;
            }

            if (closeButton != null)
            {
                closeButton.clicked -= OnCloseClicked;
            }

            CmsLocalization.LocaleChanged -= OnLocaleChanged;

            hudHeader?.Teardown();
            chat?.Teardown();
            settlement?.Teardown();
            homesteadBottomButtons?.Teardown();
            oceanBottomButtons?.Teardown();
            visitorBottomButtons?.Teardown();
        }

        // Show/hide each chrome region AND each currency pill according to the active HUD's
        // declared HudChromeSet (one set carries both region and pill bits since the former
        // HudCurrencySet was folded in). Class-based toggling keeps the display strategy in USS
        // and remains observable in the UXML inspector. Single subscription — both the regions and
        // the pills tables are walked here, so a pill and a region can never observe a different
        // top-of-stack value.
        private void OnChromeChanged(HudChromeSet chrome)
        {
            if (regions != null)
            {
                foreach ((HudChromeSet flag, VisualElement element) in regions)
                {
                    if (element == null)
                    {
                        continue;
                    }
                    bool visible = (chrome & flag) != 0;
                    element.EnableInClassList(HiddenClass, !visible);
                }
            }

            if (pills != null)
            {
                foreach ((HudChromeSet flag, VisualElement element) in pills)
                {
                    if (element == null)
                    {
                        continue;
                    }
                    bool visible = (chrome & flag) != 0;
                    element.EnableInClassList(HiddenClass, !visible);
                }
            }
        }

        private void OnGoldChanged(string value)
        {
            if (goldLabel != null)
            {
                goldLabel.text = value;
            }
        }

        private void OnGemChanged(string value)
        {
            if (gemLabel != null)
            {
                gemLabel.text = value;
            }
        }

        private void OnCrewChanged(string value)
        {
            if (crewLabel != null)
            {
                crewLabel.text = value;
            }
        }

        private void OnStorageCapacityChanged(string value)
        {
            if (storageLabel != null)
            {
                storageLabel.text = value;
            }
        }

        // Toggle the red over-capacity modifier on the storage value label. Class toggle (not
        // direct style) keeps the color strategy in USS and observable in the inspector.
        private void OnStorageOverChanged(bool isOver)
        {
            storageLabel?.EnableInClassList(StorageOverClass, isOver);
        }

        // Show/hide the overlay title + close row by HudOverlayState.IsActive. Class modifier (not
        // style.display) keeps the toggle observable and lets USS own the display strategy.
        private void OnOverlayActiveChanged(bool isActive)
        {
            portCenter?.EnableInClassList(PortCenterShowClass, isActive);
            closeRow?.EnableInClassList(CloseRowShowClass, isActive);
        }

        private void OnOverlayTitleChanged(string newTitle)
        {
            if (titleLabel != null)
            {
                titleLabel.text = newTitle ?? string.Empty;
            }
        }

        // Toggle the title icon (port-flag); when hidden the title label centers alone.
        private void OnShowIconChanged(bool show)
        {
            if (portFlag != null)
            {
                portFlag.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
            }
        }

        // Forward the X click to whatever overlay is on top — the stack maps it back to that
        // feature's Close callback (Port.Close, Inn.Close, …) without this View knowing the routing.
        private void OnCloseClicked()
        {
            overlay.RequestCloseTop();
        }

        // Capture-phase PointerDown on the profile / quest / top-right roots: close an open bottom
        // tray before the tapped element's own handler runs on PointerUp. Delegates to the VM's
        // single CloseBottomTrayIfOpen() so the "chrome tap dismisses the tray" concept has one
        // named home; a no-op when the tray is already closed.
        private void OnChromePointerDown(PointerDownEvent evt)
        {
            viewModel.CloseBottomTrayIfOpen();
        }

        // Fire-and-forget pill icon load via IItemIconService (Addressables Texture2D cache),
        // applied as the element's backgroundImage. Best-effort: a load failure leaves the element
        // empty and gameplay is unaffected.
        private async UniTaskVoid LoadPillIcon(VisualElement iconElement, string address)
        {
            if (iconElement == null || iconService == null)
            {
                return;
            }

            try
            {
                Texture2D tex = await iconService.LoadIconAsync(address);
                if (tex != null)
                {
                    iconElement.style.backgroundImage = new StyleBackground(tex);
                }
            }
            catch (OperationCanceledException)
            {
                // Normal — the pill icon load was cancelled on teardown. Ignore.
            }
            catch (Exception e)
            {
                // A real load failure (bad address key / missing asset) — surface it instead of
                // swallowing. Non-fatal (best-effort icon), so warn rather than throw.
                Debug.LogWarning(
                    $"[HudChromeView] pill icon load failed for '{address}': {e.Message}");
            }
        }

        // Fan out the locale change to the hosted sections (mirrors MainView.OnLocaleChanged).
        private void OnLocaleChanged()
        {
            hudHeader?.OnLocaleChanged();
            chat?.OnLocaleChanged();
            settlement?.OnLocaleChanged();
            homesteadBottomButtons?.OnLocaleChanged();
            oceanBottomButtons?.OnLocaleChanged();
            visitorBottomButtons?.OnLocaleChanged();
        }

        // Pin the safe-frame's four edges to the current insets. Packing convention matches
        // SafeAreaState: x=left, y=right, z=top, w=bottom. Writing these moves the entire chrome
        // region inside the display-safe area; ReactiveProperty already value-diffs, so this only
        // fires when an inset actually changes.
        private void OnSafeInsetsChanged(Vector4 insets)
        {
            if (safeFrame == null)
            {
                return;
            }

            safeFrame.style.left = insets.x;
            safeFrame.style.right = insets.y;
            safeFrame.style.top = insets.z;
            safeFrame.style.bottom = insets.w;
        }
    }
}
