using FS1.Cms;
using FS1.Core.Base;
using UnityEngine;

namespace FS1.Models.Application
{
    public interface IReadOnlyFacilityEditState
    {
        IReadOnlyReactiveProperty<bool> IsEditing { get; }
        IReadOnlyReactiveProperty<FacilityId> EditingFacilityId { get; }
        IReadOnlyReactiveProperty<Vector2> EditCircleCenter { get; }
        IReadOnlyReactiveProperty<float> EditCircleRadius { get; }
    }

    public interface IFacilityEditState : IReadOnlyFacilityEditState
    {
        void SetEditing(bool value);
        void SetEditingFacilityId(FacilityId id);
        void SetEditCircle(Vector2 center, float radius);
    }

    public sealed class FacilityEditState : IFacilityEditState
    {
        private readonly ReactiveProperty<bool> isEditing = new ReactiveProperty<bool>(false);
        private readonly ReactiveProperty<FacilityId> editingFacilityId = new ReactiveProperty<FacilityId>(default);
        private readonly ReactiveProperty<Vector2> editCircleCenter = new ReactiveProperty<Vector2>(Vector2.zero);
        private readonly ReactiveProperty<float> editCircleRadius = new ReactiveProperty<float>(0f);

        public IReadOnlyReactiveProperty<bool> IsEditing => isEditing;
        public IReadOnlyReactiveProperty<FacilityId> EditingFacilityId => editingFacilityId;
        public IReadOnlyReactiveProperty<Vector2> EditCircleCenter => editCircleCenter;
        public IReadOnlyReactiveProperty<float> EditCircleRadius => editCircleRadius;

        public void SetEditing(bool value)
        {
            isEditing.Value = value;
        }

        public void SetEditingFacilityId(FacilityId id)
        {
            editingFacilityId.Value = id;
        }

        public void SetEditCircle(Vector2 center, float radius)
        {
            editCircleCenter.Value = center;
            editCircleRadius.Value = radius;
        }
    }
}
