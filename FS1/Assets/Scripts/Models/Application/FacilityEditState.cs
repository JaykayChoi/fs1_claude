using FS1.Cms;
using FS1.Core.Base;

namespace FS1.Models.Application
{
    public sealed class FacilityEditState : IFacilityEditState
    {
        private readonly ReactiveProperty<bool> isEditing = new ReactiveProperty<bool>(false);
        private readonly ReactiveProperty<FacilityId> editingFacilityId = new ReactiveProperty<FacilityId>(default);
        private readonly ReactiveProperty<int> tileX = new ReactiveProperty<int>(0);
        private readonly ReactiveProperty<int> tileY = new ReactiveProperty<int>(0);

        public IReadOnlyReactiveProperty<bool> IsEditing => isEditing;
        public IReadOnlyReactiveProperty<FacilityId> EditingFacilityId => editingFacilityId;
        public IReadOnlyReactiveProperty<int> TileX => tileX;
        public IReadOnlyReactiveProperty<int> TileY => tileY;

        public void SetEditing(bool value)
        {
            isEditing.Value = value;
        }

        public void SetEditingFacilityId(FacilityId id)
        {
            editingFacilityId.Value = id;
        }

        public void SetPosition(int x, int y)
        {
            tileX.Value = x;
            tileY.Value = y;
        }
    }
}
