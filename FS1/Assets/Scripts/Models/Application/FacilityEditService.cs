using FS1.Cms;
using UnityEngine;

namespace FS1.Models.Application
{
    public sealed class FacilityEditService : IFacilityEditService
    {
        private readonly IFacilityEditState state;
        private readonly IBottomTrayService bottomTrayService;

        public FacilityEditService(IFacilityEditState state, IBottomTrayService bottomTrayService)
        {
            this.state = state;
            this.bottomTrayService = bottomTrayService;
        }

        public void Enter(FacilityId facilityId)
        {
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
    }
}
