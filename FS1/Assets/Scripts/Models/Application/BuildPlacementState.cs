using FS1.Cms;
using FS1.Core.Base;
using UnityEngine;

namespace FS1.Models.Application
{
    public interface IReadOnlyBuildPlacementState
    {
        IReadOnlyReactiveProperty<FacilityNo?> SelectedFacility { get; }
        IReadOnlyReactiveProperty<Vector3Int?> HoveredCell { get; }
        IReadOnlyReactiveProperty<bool> IsPlacementValid { get; }
        IReadOnlyReactiveProperty<bool> IsPlacing { get; }
    }

    public interface IBuildPlacementState : IReadOnlyBuildPlacementState
    {
        void SetSelectedFacility(FacilityNo? id);
        void SetHoveredCell(Vector3Int? cell);
        void SetPlacementValid(bool valid);
        void SetPlacing(bool placing);
    }

    public sealed class BuildPlacementState : IBuildPlacementState
    {
        private readonly ReactiveProperty<FacilityNo?> selectedFacility =
            new ReactiveProperty<FacilityNo?>(null);
        private readonly ReactiveProperty<Vector3Int?> hoveredCell =
            new ReactiveProperty<Vector3Int?>(null);
        private readonly ReactiveProperty<bool> isPlacementValid =
            new ReactiveProperty<bool>(false);
        private readonly ReactiveProperty<bool> isPlacing =
            new ReactiveProperty<bool>(false);

        public IReadOnlyReactiveProperty<FacilityNo?> SelectedFacility => selectedFacility;
        public IReadOnlyReactiveProperty<Vector3Int?> HoveredCell => hoveredCell;
        public IReadOnlyReactiveProperty<bool> IsPlacementValid => isPlacementValid;
        public IReadOnlyReactiveProperty<bool> IsPlacing => isPlacing;

        public void SetSelectedFacility(FacilityNo? id) => selectedFacility.Value = id;
        public void SetHoveredCell(Vector3Int? cell) => hoveredCell.Value = cell;
        public void SetPlacementValid(bool valid) => isPlacementValid.Value = valid;
        public void SetPlacing(bool placing) => isPlacing.Value = placing;
    }
}
