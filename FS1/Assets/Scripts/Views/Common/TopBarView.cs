using UnityEngine;
using UnityEngine.UIElements;
using FS1.ViewModels.Common;

namespace FS1.Views.Common
{
    [RequireComponent(typeof(UIDocument))]
    public sealed class TopBarView : MonoBehaviour
    {
        private static TopBarView instance;

        private TopBarViewModel viewModel;
        private Label goldLabel;
        private Label gemLabel;
        private Label laborLabel;

        public TopBarViewModel ViewModel => viewModel;

        private void Awake()
        {
            if (instance != null)
            {
                Destroy(gameObject);
                return;
            }
            instance = this;
            DontDestroyOnLoad(gameObject);
        }

        private void Start()
        {
            viewModel = new TopBarViewModel();
            var root = GetComponent<UIDocument>().rootVisualElement;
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
            if (instance == this)
            {
                instance = null;
            }
            if (viewModel == null)
            {
                return;
            }
            viewModel.Gold.ValueChanged -= OnGoldChanged;
            viewModel.GemCount.ValueChanged -= OnGemChanged;
            viewModel.Labor.ValueChanged -= OnLaborChanged;
            viewModel.Dispose();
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
