using UnityEngine.UIElements;
using FS1.ViewModels.Main;

namespace FS1.Views.Main.Sections
{
    public abstract class MainViewSection
    {
        protected readonly VisualElement root;
        protected readonly MainViewModel viewModel;

        protected MainViewSection(VisualElement root, MainViewModel viewModel)
        {
            this.root = root;
            this.viewModel = viewModel;
        }

        public abstract void Setup();
        public abstract void Teardown();
        public virtual void OnLocaleChanged() { }
    }
}
