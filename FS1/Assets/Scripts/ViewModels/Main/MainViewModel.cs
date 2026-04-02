using FS1.Core.Base;

namespace FS1.ViewModels.Main
{
    public sealed class MainViewModel : ViewModelBase
    {
        public ReactiveProperty<bool> IsMenuOpen { get; } = new ReactiveProperty<bool>(false);

        public void ToggleMenu()
        {
            IsMenuOpen.Value = !IsMenuOpen.Value;
        }

        public override void Dispose()
        {
            IsMenuOpen.Dispose();
            base.Dispose();
        }
    }
}
