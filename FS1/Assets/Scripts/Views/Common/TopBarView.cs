using FS1.Core.Assets;
using FS1.Core.UI;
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
    // (gold / gem / crew / storage) come from TopBarViewModel. The center title + X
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
        private const string StorageOverClass = "top-bar__storage--over";

        private TopBarViewModel viewModel;
        private IReadOnlyHudOverlayState overlayState;
        private IHudOverlayState overlay;
        private IItemIconService iconService;

        private VisualElement topBarRoot;
        private StrokeFillLabel goldLabel;
        private StrokeFillLabel gemLabel;
        private StrokeFillLabel crewLabel;
        private StrokeFillLabel storageLabel;

        private VisualElement portCenter;
        private VisualElement portCloseRow;
        private VisualElement portFlag;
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
            IItemIconService iconService)
        {
            this.viewModel = viewModel;
            this.overlayState = overlayState;
            this.overlay = overlay;
            this.iconService = iconService;
        }

        private void Start()
        {
            var doc = GetComponent<UIDocument>();
            FacilityClickHandler.RegisterUIDocument(doc);
            var root = doc.rootVisualElement;
            topBarRoot = root.Q<VisualElement>("top-bar");
            goldLabel = root.Q<StrokeFillLabel>("top-bar__gold-label");
            gemLabel = root.Q<StrokeFillLabel>("top-bar__gem-label");
            crewLabel = root.Q<StrokeFillLabel>("top-bar__crew-label");
            storageLabel = root.Q<StrokeFillLabel>("top-bar__storage-label");

            portCenter = root.Q<VisualElement>("top-bar__port-center");
            portCloseRow = root.Q<VisualElement>("top-bar__port-close-row");
            portFlag = root.Q<VisualElement>("top-bar__port-flag");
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
                (HudCurrencySet.Crew, root.Q<VisualElement>("top-bar__pill--crew")),
                // Storage is now flag-gated (Homestead shows it, Ocean hides
                // it). The over-capacity red modifier on the inner
                // top-bar__storage-label is independent of this pill toggle.
                (HudCurrencySet.Storage, root.Q<VisualElement>("top-bar__pill--storage")),
            };

            // Load pill icons via Addressables instead of USS url() so all
            // item icons flow through the shared IItemIconService cache.
            // Addresses match the Addressables entries. Crew is NOT in the
            // addressables — its icon is a static USS url() reference
            // (Resources/Art/UI/Icons, applied by a modifier class in
            // top-bar.uss); a runtime LoadPillIcon call would overwrite it.
            LoadPillIcon(root.Q<VisualElement>("top-bar__res-ico--gold"), "Item_Gold");
            LoadPillIcon(root.Q<VisualElement>("top-bar__res-ico--diamond"), "Item_Diamond");
            LoadPillIcon(root.Q<VisualElement>("top-bar__res-ico--storage"), "Icon_Facility_Storage");

            viewModel.Gold.ValueChanged += OnGoldChanged;
            viewModel.GemCount.ValueChanged += OnGemChanged;
            viewModel.Crew.ValueChanged += OnCrewChanged;
            viewModel.StorageCapacity.ValueChanged += OnStorageCapacityChanged;
            viewModel.IsStorageOver.ValueChanged += OnStorageOverChanged;

            OnGoldChanged(viewModel.Gold.Value);
            OnGemChanged(viewModel.GemCount.Value);
            OnCrewChanged(viewModel.Crew.Value);
            OnStorageCapacityChanged(viewModel.StorageCapacity.Value);
            OnStorageOverChanged(viewModel.IsStorageOver.Value);

            // Overlay-stack subscriptions. HudOverlayState is the single
            // source of truth — the close button forwards to its
            // RequestCloseTop so TopBarView never touches HudManager or any
            // feature-specific service directly.
            overlayState.IsActive.ValueChanged += OnOverlayActiveChanged;
            overlayState.CurrentTitle.ValueChanged += OnOverlayTitleChanged;
            overlayState.CurrentCurrencies.ValueChanged += OnCurrenciesChanged;
            overlayState.ShowIcon.ValueChanged += OnShowIconChanged;

            // Prime in case the persistent HUD is ever rebuilt while an
            // overlay is already active.
            OnOverlayActiveChanged(overlayState.IsActive.Value);
            OnOverlayTitleChanged(overlayState.CurrentTitle.Value);
            OnCurrenciesChanged(overlayState.CurrentCurrencies.Value);
            OnShowIconChanged(overlayState.ShowIcon.Value);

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
                viewModel.Crew.ValueChanged -= OnCrewChanged;
                viewModel.StorageCapacity.ValueChanged -= OnStorageCapacityChanged;
                viewModel.IsStorageOver.ValueChanged -= OnStorageOverChanged;
            }

            if (overlayState != null)
            {
                overlayState.IsActive.ValueChanged -= OnOverlayActiveChanged;
                overlayState.CurrentTitle.ValueChanged -= OnOverlayTitleChanged;
                overlayState.CurrentCurrencies.ValueChanged -= OnCurrenciesChanged;
                overlayState.ShowIcon.ValueChanged -= OnShowIconChanged;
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

        private void OnCrewChanged(string value)
        {
            if (crewLabel != null) crewLabel.text = value;
        }

        private void OnStorageCapacityChanged(string value)
        {
            if (storageLabel != null) storageLabel.text = value;
        }

        // Toggle the red over-capacity modifier on the storage value label. Class
        // toggle (not direct style) keeps the color strategy in USS and observable
        // in the UXML inspector — same idiom as the port-center show/hide.
        private void OnStorageOverChanged(bool isOver)
        {
            storageLabel?.EnableInClassList(StorageOverClass, isOver);
        }

        private void OnOverlayActiveChanged(bool isActive)
        {
            // Toggle via class modifier rather than style.display — keeps the
            // toggle observable in the UXML inspector and lets USS own the
            // display strategy.
            portCenter?.EnableInClassList(PortCenterShowClass, isActive);
            portCloseRow?.EnableInClassList(PortCloseRowShowClass, isActive);
        }

        private void OnOverlayTitleChanged(string newTitle)
        {
            if (titleLabel != null)
            {
                titleLabel.text = newTitle ?? string.Empty;
            }
        }

        // Toggle the title icon (port-flag) visibility. When hidden, the
        // title label centers alone within the port-center container.
        private void OnShowIconChanged(bool show)
        {
            if (portFlag != null)
            {
                portFlag.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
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

        private void OnCloseClicked()
        {
            // Route to whatever overlay is currently on top — the stack maps
            // the click back to that feature's Close callback (Port.Close,
            // Inn.Close, …) without TopBarView knowing the routing.
            overlay.RequestCloseTop();
        }

        /// <summary>
        /// Fire-and-forget icon load for a TopBar pill element. Loads the
        /// Texture2D from Addressables via <see cref="IItemIconService"/>
        /// and applies it as the element's backgroundImage, replacing the
        /// former USS url() static reference.
        /// </summary>
        private async void LoadPillIcon(VisualElement iconElement, string address)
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
            catch
            {
                // Best-effort — pill icon load failure is non-critical.
                // The element remains empty; gameplay is unaffected.
            }
        }
    }
}
