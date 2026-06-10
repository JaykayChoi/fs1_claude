using Cysharp.Threading.Tasks;
using FS1.Backend;
using FS1.Cms;
using UnityEngine;

namespace FS1.Models.Application
{
    public sealed class FacilityEditService : IFacilityEditService
    {
        private readonly IFacilityEditState state;
        private readonly IBottomTrayService bottomTrayService;
        private readonly IFacilityBackend facilityBackend;

        public FacilityEditService(
            IFacilityEditState state,
            IBottomTrayService bottomTrayService,
            IFacilityBackend facilityBackend)
        {
            this.state = state;
            this.bottomTrayService = bottomTrayService;
            this.facilityBackend = facilityBackend;
        }

        public void Enter(FacilityId facilityId)
        {
            // Re-enter guard: a long-press on ANOTHER facility while one is already being
            // edited would swap EditingFacilityId without re-firing IsEditing, desyncing
            // FacilityEditController (its enter/exit rides the IsEditing edge). Also load-
            // bearing for the MQ1 guided-build stage ④, which must keep the bought 밭 as the
            // one-and-only edit target while world input is open for dragging.
            if (state.IsEditing.Value)
            {
                return;
            }
            state.SetEditingFacilityId(facilityId);
            state.SetEditing(true);
            bottomTrayService.OpenBuild();
        }

        public void Exit()
        {
            state.SetEditing(false);
            state.SetEditingFacilityId(default);
            // Bottom tray intentionally NOT closed — stays open after edit mode ends.
        }

        public void SetEditCircle(Vector2 center, float radius)
        {
            state.SetEditCircle(center, radius);
        }

        public void SetEditCircleCenter(Vector2 center)
        {
            state.SetEditCircle(center, state.EditCircleRadius.Value);
        }

        public async UniTask<bool> ConfirmMoveAsync(
            FacilityId facilityId, int tileX, int tileY, int direction)
        {
            var response = await facilityBackend.MoveAsync(
                facilityId, tileX, tileY, direction);
            return response.IsSuccess;
        }

        public async UniTask<bool> KeepAsync(FacilityId facilityId)
        {
            var response = await facilityBackend.KeepAsync(facilityId);
            return response.IsSuccess;
        }
    }
}
