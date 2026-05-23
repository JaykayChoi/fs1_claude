using FS1.Game.World;
using FS1.Game.World.Homestead;
using FS1.Game.World.Coords;
using FS1.Models.Application;
using FS1.ViewModels.Common;
using UnityEngine;
using UnityEngine.UIElements;
using VContainer;

namespace FS1.Views.Common
{
    // Shared TopBar overlay across every gameplay scene. Currency labels
    // (gold / gem / labor) come from TopBarViewModel. The center title + X
    // close-button row are driven entirely by IReadOnlyHudOverlayState — a
    // generic overlay stack that any feature HUD (Port, Inn, future Trade /
    // Harbor / Gov) pushes onto. This View intentionally knows NOTHING about
    // which feature is currently on top: it just subscribes to IsActive +
    // CurrentTitle and forwards X clicks to RequestCloseTop.
    [RequireComponent(typeof(UIDocument))]
    public sealed class TopBarView : MonoBehaviour
    {
        private const string PortCenterShowClass = "top-bar__port-center--show";
        private const string PortCloseRowShowClass = "top-bar__port-close-row--show";
        private const string HiddenClass = "hidden";
        private const string LightThemeClass = "top-bar--light";

        private TopBarViewModel viewModel;
        private IReadOnlyHudOverlayState overlayState;
        private IHudOverlayState overlay;
        private IReadOnlyHudThemeState themeState;

        private VisualElement topBarRoot;
        private Label goldLabel;
        private Label gemLabel;
        private Label laborLabel;

        private VisualElement portCenter;
        private VisualElement portCloseRow;
        private Label titleLabel;
        private Button portCloseButton;

        // Pill VisualElements paired with the HudCurrencySet flag that gates
        // their visibility. Populated in Start; iterated in
        // OnCurrenciesChanged. Keeping the (flag, element) pairing in one
        // table means a new pill is one new entry here + one new UXML element
        // — no scattered branches.
        private (HudCurrencySet Flag, VisualElement Element)[] pills;

        public TopBarViewModel ViewModel => viewModel;

        // Note: we inject both the read-only and writable interfaces of the
        // same HudOverlayState singleton. The read-only side is for the title
        // / IsActive subscriptions; the writable side is needed only for the
        // X-button -> RequestCloseTop fan-out. Splitting the two interfaces
        // keeps a future ViewModel safe from mutating the overlay stack.
        [Inject]
        public void Construct(
            TopBarViewModel viewModel,
            IReadOnlyHudOverlayState overlayState,
            IHudOverlayState overlay,
            IReadOnlyHudThemeState themeState)
        {
            this.viewModel = viewModel;
            this.overlayState = overlayState;
            this.overlay = overlay;
            this.themeState = themeState;
        }

        private void Start()
        {
            var doc = GetComponent<UIDocument>();
            FacilityClickHandler.RegisterUIDocument(doc);
            var root = doc.rootVisualElement;
            topBarRoot = root.Q<VisualElement>("top-bar");
            goldLabel = root.Q<Label>("top-bar__gold-label");
            gemLabel = root.Q<Label>("top-bar__gem-label");
            laborLabel = root.Q<Label>("top-bar__labor-label");

            portCenter = root.Q<VisualElement>("top-bar__port-center");
            portCloseRow = root.Q<VisualElement>("top-bar__port-close-row");
            titleLabel = root.Q<Label>("top-bar__title");
            portCloseButton = root.Q<Button>("top-bar__port-close-button");

            // Pill registry — UXML names live in top-bar.uxml. Order in this
            // array doesn't affect rendering (the pill row in UXML is what
            // the user sees); it only affects iteration order in
            // OnCurrenciesChanged.
            pills = new (HudCurrencySet, VisualElement)[]
            {
                (HudCurrencySet.Gold, root.Q<VisualElement>("top-bar__pill--gold")),
                (HudCurrencySet.Gem, root.Q<VisualElement>("top-bar__pill--gem")),
                (HudCurrencySet.Labor, root.Q<VisualElement>("top-bar__pill--labor")),
                (HudCurrencySet.Provisions, root.Q<VisualElement>("top-bar__pill--provisions")),
            };

            viewModel.Gold.ValueChanged += OnGoldChanged;
            viewModel.GemCount.ValueChanged += OnGemChanged;
            viewModel.Labor.ValueChanged += OnLaborChanged;

            OnGoldChanged(viewModel.Gold.Value);
            OnGemChanged(viewModel.GemCount.Value);
            OnLaborChanged(viewModel.Labor.Value);

            // Overlay-stack subscriptions. HudOverlayState is the single
            // source of truth — the close button forwards to its
            // RequestCloseTop so TopBarView never touches HudManager or any
            // feature-specific service directly.
            overlayState.IsActive.ValueChanged += OnOverlayActiveChanged;
            overlayState.CurrentTitle.ValueChanged += OnOverlayTitleChanged;
            overlayState.CurrentCurrencies.ValueChanged += OnCurrenciesChanged;

            if (themeState != null)
            {
                themeState.CurrentTheme.ValueChanged += OnThemeOrOverlayChanged;
            }

            // Prime in case the persistent HUD is ever rebuilt while an
            // overlay is already active.
            OnOverlayActiveChanged(overlayState.IsActive.Value);
            OnOverlayTitleChanged(overlayState.CurrentTitle.Value);
            OnCurrenciesChanged(overlayState.CurrentCurrencies.Value);
            RefreshThemeClass();

            if (portCloseButton != null)
            {
                portCloseButton.clicked += OnCloseClicked;
            }
        }

        private void OnDestroy()
        {
            FacilityClickHandler.UnregisterUIDocument(GetComponent<UIDocument>());

            if (viewModel != null)
            {
                viewModel.Gold.ValueChanged -= OnGoldChanged;
                viewModel.GemCount.ValueChanged -= OnGemChanged;
                viewModel.Labor.ValueChanged -= OnLaborChanged;
            }

            if (overlayState != null)
            {
                overlayState.IsActive.ValueChanged -= OnOverlayActiveChanged;
                overlayState.CurrentTitle.ValueChanged -= OnOverlayTitleChanged;
                overlayState.CurrentCurrencies.ValueChanged -= OnCurrenciesChanged;
            }

            if (themeState != null)
            {
                themeState.CurrentTheme.ValueChanged -= OnThemeOrOverlayChanged;
            }

            if (portCloseButton != null)
            {
                portCloseButton.clicked -= OnCloseClicked;
            }
        }

        private void OnGoldChanged(string value)
        {
            if (goldLabel != null) goldLabel.text = value;
        }

        private void OnGemChanged(string value)
        {
            if (gemLabel != null) gemLabel.text = value;
        }

        private void OnLaborChanged(string value)
        {
            if (laborLabel != null) laborLabel.text = value;
        }

        private void OnOverlayActiveChanged(bool isActive)
        {
            // Toggle via class modifier rather than style.display — keeps the
            // toggle observable in the UXML inspector and lets USS own the
            // display strategy.
            portCenter?.EnableInClassList(PortCenterShowClass, isActive);
            portCloseRow?.EnableInClassList(PortCloseRowShowClass, isActive);

            // Overlay surfaces are always dark chrome, so entering/leaving one
            // changes the effective TopBar theme.
            RefreshThemeClass();
        }

        private void OnOverlayTitleChanged(string newTitle)
        {
            if (titleLabel != null)
            {
                titleLabel.text = newTitle ?? string.Empty;
            }
        }

        // Show/hide each pill according to the active overlay's declared
        // HudCurrencySet (or the state's default when the stack is empty).
        // Class-based toggling — same idiom as the port-center show/hide —
        // keeps the display strategy in USS and remains observable in the
        // UXML inspector while debugging.
        private void OnCurrenciesChanged(HudCurrencySet currencies)
        {
            if (pills == null)
            {
                return;
            }

            foreach ((HudCurrencySet flag, VisualElement element) in pills)
            {
                if (element == null)
                {
                    continue;
                }
                bool visible = (currencies & flag) != 0;
                element.EnableInClassList(HiddenClass, !visible);
            }
        }

        // Fired when the scene-level theme changes (e.g. Homestead→Ocean).
        // Delegates to RefreshThemeClass which also factors in overlay state.
        private void OnThemeOrOverlayChanged(HudTheme theme)
        {
            RefreshThemeClass();
        }

        // Effective theme: when an overlay HUD is on top (Port/Inn/Trade),
        // the TopBar is always Dark regardless of the scene default — those
        // overlays have dark chrome and a light TopBar would clash. When no
        // overlay is active, the scene's declared theme applies.
        private void RefreshThemeClass()
        {
            bool overlayActive = overlayState != null && overlayState.IsActive.Value;
            bool sceneLight = themeState != null
                && themeState.CurrentTheme.Value == HudTheme.Light;
            bool effectiveLight = sceneLight && !overlayActive;

            topBarRoot?.EnableInClassList(LightThemeClass, effectiveLight);
        }

        private void OnCloseClicked()
        {
            // Route to whatever overlay is currently on top — the stack maps
            // the click back to that feature's Close callback (Port.Close,
            // Inn.Close, …) without TopBarView knowing the routing.
            overlay.RequestCloseTop();
        }
    }
}
