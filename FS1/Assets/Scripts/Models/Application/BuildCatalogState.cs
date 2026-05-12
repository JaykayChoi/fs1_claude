using FS1.Core.Base;

namespace FS1.Models.Application
{
    public interface IReadOnlyBuildCatalogState
    {
        IReadOnlyReactiveProperty<bool> IsOpen { get; }
    }

    public interface IBuildCatalogState : IReadOnlyBuildCatalogState
    {
        void SetOpen(bool value);
    }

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
