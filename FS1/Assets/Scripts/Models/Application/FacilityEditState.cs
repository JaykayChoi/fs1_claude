using FS1.Cms;
using FS1.Core.Base;

namespace FS1.Models.Application
{
    public interface IReadOnlyFacilityEditState
    {
        IReadOnlyReactiveProperty<bool> IsEditing { get; }
        IReadOnlyReactiveProperty<FacilityId> EditingFacilityId { get; }
    }

    public interface IFacilityEditState : IReadOnlyFacilityEditState
    {
        void SetEditing(bool value);
        void SetEditingFacilityId(FacilityId id);
    }

    public sealed class FacilityEditState : IFacilityEditState
    {
        private readonly ReactiveProperty<bool> isEditing = new ReactiveProperty<bool>(false);
        private readonly ReactiveProperty<FacilityId> editingFacilityId = new ReactiveProperty<FacilityId>(default);

        public IReadOnlyReactiveProperty<bool> IsEditing => isEditing;
        public IReadOnlyReactiveProperty<FacilityId> EditingFacilityId => editingFacilityId;

        public void SetEditing(bool value)
        {
            isEditing.Value = value;
        }

        public void SetEditingFacilityId(FacilityId id)
        {
            editingFacilityId.Value = id;
        }
    }
}
