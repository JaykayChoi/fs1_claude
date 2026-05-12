using FS1.Game.World;
using FS1.Game.World.Homestead;
using FS1.Game.World.Coords;
using FS1.ViewModels.Common;
using UnityEngine;
using UnityEngine.UIElements;
using VContainer;

namespace FS1.Views.Common
{
    [RequireComponent(typeof(UIDocument))]
    public sealed class TopBarView : MonoBehaviour
    {
        private TopBarViewModel viewModel;
        private Label goldLabel;
        private Label gemLabel;
        private Label laborLabel;

        public TopBarViewModel ViewModel => viewModel;

        [Inject]
        public void Construct(TopBarViewModel viewModel)
        {
            this.viewModel = viewModel;
        }

        private void Start()
        {
            var doc = GetComponent<UIDocument>();
            FacilityClickHandler.RegisterUIDocument(doc);
            var root = doc.rootVisualElement;
            goldLabel = root.Q<Label>("top-bar__gold-label");
            gemLabel = root.Q<Label>("top-bar__gem-label");
            laborLabel = root.Q<Label>("top-bar__labor-label");

            viewModel.Gold.ValueChanged += OnGoldChanged;
            viewModel.GemCount.ValueChanged += OnGemChanged;
            viewModel.Labor.ValueChanged += OnLaborChanged;

            OnGoldChanged(viewModel.Gold.Value);
            OnGemChanged(viewModel.GemCount.Value);
            OnLaborChanged(viewModel.Labor.Value);
        }

        private void OnDestroy()
        {
            FacilityClickHandler.UnregisterUIDocument(GetComponent<UIDocument>());
            if (viewModel == null)
            {
                return;
            }
            viewModel.Gold.ValueChanged -= OnGoldChanged;
            viewModel.GemCount.ValueChanged -= OnGemChanged;
            viewModel.Labor.ValueChanged -= OnLaborChanged;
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
    }
}
