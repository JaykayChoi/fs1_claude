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

        private TopBarViewModel viewModel;
        private IReadOnlyHudOverlayState overlayState;
        private IHudOverlayState overlay;

        private Label goldLabel;
        private Label gemLabel;
        private Label laborLabel;

        private VisualElement portCenter;
        private VisualElement portCloseRow;
        private Label titleLabel;
        private Button portCloseButton;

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
            IHudOverlayState overlay)
        {
            this.viewModel = viewModel;
            this.overlayState = overlayState;
            this.overlay = overlay;
        }

        private void Start()
        {
            var doc = GetComponent<UIDocument>();
            FacilityClickHandler.RegisterUIDocument(doc);
            var root = doc.rootVisualElement;
            goldLabel = root.Q<Label>("top-bar__gold-label");
            gemLabel = root.Q<Label>("top-bar__gem-label");
            laborLabel = root.Q<Label>("top-bar__labor-label");

            portCenter = root.Q<VisualElement>("top-bar__port-center");
            portCloseRow = root.Q<VisualElement>("top-bar__port-close-row");
            titleLabel = root.Q<Label>("top-bar__title");
            portCloseButton = root.Q<Button>("top-bar__port-close-button");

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

            // Prime in case the persistent HUD is ever rebuilt while an
            // overlay is already active.
            OnOverlayActiveChanged(overlayState.IsActive.Value);
            OnOverlayTitleChanged(overlayState.CurrentTitle.Value);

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
        }

        private void OnOverlayTitleChanged(string newTitle)
        {
            if (titleLabel != null)
            {
                titleLabel.text = newTitle ?? string.Empty;
            }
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
