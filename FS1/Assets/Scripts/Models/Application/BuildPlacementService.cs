using FS1.Cms;
using FS1.Game.World;
using FS1.Game.World.Homestead;
using FS1.Game.World.Coords;
using FS1.Models;
using UnityEngine;

namespace FS1.Models.Application
{
    public interface IBuildPlacementService
    {
        void BeginPlacement(FacilityNo id);
        void UpdateHover(Vector3 worldPos);
        bool TryConfirm();
        void Cancel();
    }

    public sealed class BuildPlacementService : IBuildPlacementService
    {
        private const string BlockerKey = "BuildCatalog";

        private readonly IBuildPlacementState state;
        private readonly IGridCoordinateService grid;
        private readonly PassabilityManager passability;
        private readonly IFacilityStore facilityStore;
        private readonly ICmsProvider cms;
        private readonly IGameplayInputBlockState inputBlock;
        private readonly IOwnedAreaService ownedArea;

        public BuildPlacementService(
            IBuildPlacementState state,
            IGridCoordinateService grid,
            PassabilityManager passability,
            IFacilityStore facilityStore,
            ICmsProvider cms,
            IGameplayInputBlockState inputBlock,
            IOwnedAreaService ownedArea)
        {
            this.state = state;
            this.grid = grid;
            this.passability = passability;
            this.facilityStore = facilityStore;
            this.cms = cms;
            this.inputBlock = inputBlock;
            this.ownedArea = ownedArea;
        }

        public void BeginPlacement(FacilityNo id)
        {
            state.SetSelectedFacility(id);
            state.SetPlacing(true);
            state.SetPlacementValid(false);
            inputBlock.SetMovementBlocker(BlockerKey, true);
            inputBlock.SetShortcutBlocker(BlockerKey, true);
        }

        public void UpdateHover(Vector3 worldPos)
        {
            if (!state.IsPlacing.Value || !state.SelectedFacility.Value.HasValue)
            {
                state.SetHoveredCell(null);
                state.SetPlacementValid(false);
                return;
            }

            Vector3Int cell = grid.WorldToCell(worldPos);
            state.SetHoveredCell(cell);
            state.SetPlacementValid(IsValidPlacement(state.SelectedFacility.Value.Value, cell));
        }

        public bool TryConfirm()
        {
            if (!state.IsPlacing.Value
                || !state.SelectedFacility.Value.HasValue
                || !state.HoveredCell.Value.HasValue
                || !state.IsPlacementValid.Value)
            {
                return false;
            }

            FacilityNo id = state.SelectedFacility.Value.Value;
            Vector3Int cell = state.HoveredCell.Value.Value;
            CmsFacilityRow row = CmsManager.GetFacility(id);
            if (row == null)
            {
                return false;
            }

            BoundsInt footprint = grid.MakeFootprintBounds(
                cell, new Vector2Int(row.Width, row.Height));
            passability.Block(footprint);

            // Facility-store add is the responsibility of the network/store
            // pipeline; this service just records the local placement state.
            // The build/placement network request lives outside v1 scope.

            Cancel();
            return true;
        }

        public void Cancel()
        {
            state.SetSelectedFacility(null);
            state.SetHoveredCell(null);
            state.SetPlacing(false);
            state.SetPlacementValid(false);
            inputBlock.SetMovementBlocker(BlockerKey, false);
            inputBlock.SetShortcutBlocker(BlockerKey, false);
        }

        private bool IsValidPlacement(FacilityNo id, Vector3Int anchor)
        {
            CmsFacilityRow row = CmsManager.GetFacility(id);
            if (row == null)
            {
                return false;
            }
            BoundsInt footprint = grid.MakeFootprintBounds(
                anchor, new Vector2Int(row.Width, row.Height));
            foreach (Vector3Int c in grid.EnumerateCells(footprint))
            {
                if (!passability.IsPassable(c))
                {
                    return false;
                }
                if (ownedArea != null && !ownedArea.Contains(c))
                {
                    return false;
                }
            }
            return true;
        }
    }
}
