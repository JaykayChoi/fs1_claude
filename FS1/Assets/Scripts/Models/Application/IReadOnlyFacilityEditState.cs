using FS1.Cms;
using FS1.Core.Base;

namespace FS1.Models.Application
{
    public interface IReadOnlyFacilityEditState
    {
        IReadOnlyReactiveProperty<bool> IsEditing { get; }
        IReadOnlyReactiveProperty<FacilityId> EditingFacilityId { get; }
        IReadOnlyReactiveProperty<int> TileX { get; }
        IReadOnlyReactiveProperty<int> TileY { get; }
    }
}
