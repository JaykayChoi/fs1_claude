using UnityEngine;
using UnityEngine.UIElements;
using FS1.Cms;
using FS1.Core.Navigation;
using FS1.Core.UI;
using FS1.Factories;
using FS1.Game.World.Homestead;
using FS1.Models.Application;
using FS1.ViewModels.Chat;
using FS1.ViewModels.Main;
using FS1.Views.Chat;
using FS1.Views.Main.Sections;
using VContainer;

namespace FS1.Views.Common
{
    // Shared persistent HUD chrome layer. Hosts the regions that used to live inside MainView
    // (profile / quest / chat / top-right cluster / settlement medal) and shows/hides each one
    // per active HUD by HudChromeSet — structurally identical to how TopBarView toggles pills
    // by HudCurrencySet. This View knows NOTHING about which HUD is active: it subscribes to
    // IReadOnlyHudOverlayState.CurrentChrome and toggles each region root via .hidden, exactly
    // mirroring TopBarView.OnCurrenciesChanged + its subscribe/prime idiom.
    //
    // Standalone persistent view (NOT a HudViewBase) — like TopBarView it lives across scenes
    // and never participates in the HudManager root stack. It owns the chrome sections against
    // its own document root, subscribes CmsLocalization.LocaleChanged itself (HudViewBase's
    // mechanism, replicated here since this is not a HudViewBase), and applies SafeArea padding
    // because chrome has edge-anchored elements (chat bottom-left, settlement bottom-right) that
    // must clear a display cutout.
    [RequireComponent(typeof(UIDocument))]
    public sealed class HudChromeView : MonoBehaviour
    {
        private const string HiddenClass = "hidden";

        [SerializeField]
        [Tooltip("Claim-burst particle art (Content/Shared/Art/QuestFx coin/gem/star/orb/sparkle VectorImages, ported from quest.html). HudHeaderSection cycles them across the radial burst particles; safe to leave empty while the burst is dormant.")]
        private VectorImage[] claimBurstIcons;

        private MainViewModel viewModel;
        private IReadOnlyHudOverlayState overlayState;
        private PopupFactory<ChatPopupView> chatPopupFactory;
        private ChatPopupViewModel chatPopupViewModel;
        private IGameSceneService gameScene;

        private VisualElement root;

        private VisualElement profileRoot;
        private VisualElement questRoot;
        private VisualElement topRightRoot;
        private VisualElement settlementCol;

        private HudHeaderSection hudHeader;
        private ChatSection chat;
        private SettlementSection settlement;

        // Region root paired with the HudChromeSet flag that gates its visibility. Populated
        // in Start; iterated in OnChromeChanged. Same (flag, element) table idiom as
        // TopBarView.pills — adding a region is one new entry here + one new UXML element.
        private (HudChromeSet Flag, VisualElement Element)[] regions;

        // Last safe insets applied to root (panel units). Guards the relayout loop: writing
        // padding changes geometry, which re-fires GeometryChangedEvent — re-applying the SAME
        // insets would loop, so we early-out when nothing changed. Seeded to an impossible value
        // so the first real computation always applies. Mirrors MainView's guard.
        private Vector4 lastSafeInsets = new Vector4(-1f, -1f, -1f, -1f);

        [Inject]
        public void Construct(
            MainViewModel viewModel,
            IReadOnlyHudOverlayState overlayState,
            PopupFactory<ChatPopupView> chatPopupFactory,
            ChatPopupViewModel chatPopupViewModel,
            IGameSceneService gameScene)
        {
            this.viewModel = viewModel;
            this.overlayState = overlayState;
            this.chatPopupFactory = chatPopupFactory;
            this.chatPopupViewModel = chatPopupViewModel;
            this.gameScene = gameScene;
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
            FacilityClickHandler.RegisterUIDocument(doc);
            root = doc.rootVisualElement;

            profileRoot = root.Q<VisualElement>("main-hud__profile");
            questRoot = root.Q<VisualElement>("main-hud__quest");
            topRightRoot = root.Q<VisualElement>("main-hud__top-right");
            settlementCol = root.Q<VisualElement>("main-hud__homestead-col");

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
            };

            // Safe-area: pad the document flex root so any FLEX-laid chrome content clears a
            // cutout. Known limitation (carried over from MainView, see UI_TOOLKIT.md §1): root
            // padding only shifts flex children — absolutely-positioned blocks (chat bottom-left,
            // settlement bottom-right) are NOT moved by it, so on a notched device those still need
            // their own offsets if they ever overlap a cutout. Re-applied on geometry change; the
            // cached-insets guard prevents a padding<->relayout loop.
            root.RegisterCallback<GeometryChangedEvent>(OnRootGeometryChanged);

            // Host the existing chrome sections against THIS document's root. Their Q queries
            // resolve against the hud-chrome.uxml markup (same main-hud__* names).
            hudHeader = new HudHeaderSection(root, viewModel, claimBurstIcons);
            chat = new ChatSection(root, viewModel, chatPopupFactory, chatPopupViewModel, overlayState);
            settlement = new SettlementSection(root, viewModel, gameScene);

            hudHeader.Setup();
            chat.Setup();
            settlement.Setup();

            // Chrome-flag subscription. Same decoupling as TopBarView: subscribe + prime so a
            // rebuilt-while-active chrome reflects the current top entry on its first frame.
            overlayState.CurrentChrome.ValueChanged += OnChromeChanged;
            OnChromeChanged(overlayState.CurrentChrome.Value);

            // Standalone persistent view: replicate HudViewBase's locale subscription.
            CmsLocalization.LocaleChanged += OnLocaleChanged;
        }

        private void OnDestroy()
        {
            FacilityClickHandler.UnregisterUIDocument(GetComponent<UIDocument>());

            root?.UnregisterCallback<GeometryChangedEvent>(OnRootGeometryChanged);

            if (overlayState != null)
            {
                overlayState.CurrentChrome.ValueChanged -= OnChromeChanged;
            }
            CmsLocalization.LocaleChanged -= OnLocaleChanged;

            hudHeader?.Teardown();
            chat?.Teardown();
            settlement?.Teardown();
        }

        // Show/hide each chrome region according to the active HUD's declared HudChromeSet.
        // Class-based toggling — same idiom as TopBarView.OnCurrenciesChanged — keeps the
        // display strategy in USS and remains observable in the UXML inspector.
        private void OnChromeChanged(HudChromeSet chrome)
        {
            if (regions == null)
            {
                return;
            }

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

        // Fan out the locale change to the hosted sections (mirrors MainView.OnLocaleChanged).
        private void OnLocaleChanged()
        {
            hudHeader?.OnLocaleChanged();
            chat?.OnLocaleChanged();
            settlement?.OnLocaleChanged();
        }

        private void OnRootGeometryChanged(GeometryChangedEvent evt)
        {
            if (root == null)
            {
                return;
            }

            if (!SafeArea.GetInsetsInPanelUnits(
                root.panel, out float l, out float r, out float t, out float b))
            {
                return;
            }

            var insets = new Vector4(l, r, t, b);
            if (insets == lastSafeInsets)
            {
                return;
            }
            lastSafeInsets = insets;

            root.style.paddingLeft = l;
            root.style.paddingRight = r;
            root.style.paddingTop = t;
            root.style.paddingBottom = b;
        }
    }
}
