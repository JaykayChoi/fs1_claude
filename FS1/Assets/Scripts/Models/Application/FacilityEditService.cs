using Cysharp.Threading.Tasks;
using FS1.Backend;
using FS1.Cms;

namespace FS1.Models.Application
{
    public sealed class FacilityEditService : IFacilityEditService
    {
        private readonly IFacilityEditState state;
        private readonly IFacilityBackend facilityBackend;

        public FacilityEditService(
            IFacilityEditState state,
            IFacilityBackend facilityBackend)
        {
            this.state = state;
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

            // Tray coordination lives entirely in the View off this IsEditing edge (HomesteadHud →
            // BottomTraySection.BeginEditHide/EndEditRestore): EVERY facility edit — long-pressing a
            // placed facility OR placing a bought/from-storage one (incl. MQ1 guided build) — hides
            // the tray for the duration and restores it on Exit. So Enter no longer touches the tray.
        }

        public void Exit()
        {
            state.SetEditing(false);
            state.SetEditingFacilityId(default);
            // Tray coordination lives off the IsEditing edge: HomesteadHud restores the hidden tray
            // (reopen to its pre-edit state, or stay closed) for every facility edit.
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
