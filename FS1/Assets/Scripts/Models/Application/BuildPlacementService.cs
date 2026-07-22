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
        private const string BlockerKey = "BuildPlacement";

        private readonly IBuildPlacementState state;
        private readonly IGridCoordinateService grid;
        private readonly PassabilityManager passability;
        private readonly IFacilityStore facilityStore;
        private readonly ICmsProvider cms;
        private readonly IGameplayInputBlockState inputBlock;
        private readonly IOwnedAreaService ownedArea;
        // Read-only friend-visit state (project-scoped). While visiting a friend's homestead build
        // placement must never begin — see BeginPlacement.
        private readonly IReadOnlyFriendVisitState friendVisitState;

        public BuildPlacementService(
            IBuildPlacementState state,
            IGridCoordinateService grid,
            PassabilityManager passability,
            IFacilityStore facilityStore,
            ICmsProvider cms,
            IGameplayInputBlockState inputBlock,
            IOwnedAreaService ownedArea,
            IReadOnlyFriendVisitState friendVisitState)
        {
            this.state = state;
            this.grid = grid;
            this.passability = passability;
            this.facilityStore = facilityStore;
            this.cms = cms;
            this.inputBlock = inputBlock;
            this.ownedArea = ownedArea;
            this.friendVisitState = friendVisitState;
        }

        public void BeginPlacement(FacilityNo id)
        {
            // VISITOR READ-ONLY: build placement is an own-player action (it raises the movement /
            // shortcut input blockers and is the entry point to placing/buying a facility). Never
            // begin placement in a friend's homestead. Guarding the single entry point keeps the
            // whole placement flow inert — PlacementInputBinder.Update early-returns while IsPlacing
            // stays false. Belt-and-suspenders: the build catalog UI is not shown while visiting.
            if (friendVisitState != null && friendVisitState.IsVisiting)
            {
                return;
            }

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
            CmsFacilityRow row = cms.GetFacility(id);
            if (row == null)
            {
                return false;
            }

            BoundsInt footprint = grid.MakeFootprintBounds(
                cell, new Vector2Int(row.Width, row.Height));
            passability.Block(footprint);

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
            CmsFacilityRow row = cms.GetFacility(id);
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
