using FS1.Core.Base;

namespace FS1.Models.Application
{
    public interface IReadOnlyBuildCatalogState
    {
        IReadOnlyReactiveProperty<bool> IsOpen { get; }
    }
}
