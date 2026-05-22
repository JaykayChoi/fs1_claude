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
    [RequireComponent(typeof(UIDocument))]
    public sealed class TopBarView : MonoBehaviour
    {
        private const string PortCenterShowClass = "top-bar__port-center--show";
        private const string PortCloseRowShowClass = "top-bar__port-close-row--show";

        private TopBarViewModel viewModel;
        private IReadOnlyPortHudState portHudState;
        private IPortHudService portHudService;

        private Label goldLabel;
        private Label gemLabel;
        private Label laborLabel;

        private VisualElement portCenter;
        private VisualElement portCloseRow;
        private Label titleLabel;
        private Button portCloseButton;

        public TopBarViewModel ViewModel => viewModel;

        [Inject]
        public void Construct(TopBarViewModel viewModel, IReadOnlyPortHudState portHudState, IPortHudService portHudService)
        {
            this.viewModel = viewModel;
            this.portHudState = portHudState;
            this.portHudService = portHudService;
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

            // Port-HUD overlay subscriptions. PortHudState is the single source
            // of truth — the close button delegates to PortHudService.Close()
            // so TopBarView never touches HudManager directly.
            if (portHudState != null)
            {
                portHudState.PortName.ValueChanged += OnPortNameChanged;
                portHudState.IsActive.ValueChanged += OnPortHudActiveChanged;

                OnPortNameChanged(portHudState.PortName.Value);
                OnPortHudActiveChanged(portHudState.IsActive.Value);
            }

            if (portCloseButton != null)
            {
                portCloseButton.clicked += OnPortCloseClicked;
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

            if (portHudState != null)
            {
                portHudState.PortName.ValueChanged -= OnPortNameChanged;
                portHudState.IsActive.ValueChanged -= OnPortHudActiveChanged;
            }

            if (portCloseButton != null)
            {
                portCloseButton.clicked -= OnPortCloseClicked;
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

        private void OnPortNameChanged(string newName)
        {
            if (titleLabel != null)
            {
                titleLabel.text = newName ?? string.Empty;
            }
        }

        private void OnPortHudActiveChanged(bool isActive)
        {
            // Toggle via class modifier rather than style.display — keeps the
            // toggle observable in the UXML inspector and lets USS own the
            // display strategy.
            portCenter?.EnableInClassList(PortCenterShowClass, isActive);
            portCloseRow?.EnableInClassList(PortCloseRowShowClass, isActive);
        }

        private void OnPortCloseClicked()
        {
            portHudService?.Close();
        }
    }
}
