using FS1.Core.Base;

namespace FS1.Models.Application
{
    public sealed class BuildCatalogState : IBuildCatalogState
    {
        private readonly ReactiveProperty<bool> isOpen = new ReactiveProperty<bool>(false);

        public IReadOnlyReactiveProperty<bool> IsOpen => isOpen;

        public void SetOpen(bool value)
        {
            isOpen.Value = value;
        }
    }
}
