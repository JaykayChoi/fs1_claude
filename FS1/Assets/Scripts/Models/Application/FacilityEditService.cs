using Cysharp.Threading.Tasks;
using FS1.Backend;
using FS1.Cms;
using FS1.Network.Core;
using FS1.Network.L2C;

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

        // Buy-place (B2): one facility/buy packet buys AND places the facility (state=Placed)
        // at (posX,posY,direction) — no separate facility/move. Returns the full response so
        // the controller reconciles the sentinel preview off the awaited result and toasts the
        // reject code on failure. Mirrors the ConfirmMoveAsync/KeepAsync style (route through
        // the port), but returns the response (not a bool) because the caller needs the minted
        // facility id for reconciliation.
        public UniTask<NetworkResponse<FacilityBuy>> BuyPlaceAsync(
            FacilityNo facilityNo, int posX, int posY, int direction)
            => facilityBackend.BuyAsync(
                facilityNo, posX, posY, direction, EFacilityState.Placed);

        // Buy-keep (보관): one facility/buy packet buys into storage (state=Inventory, pos
        // 0/0/0) — the legacy buy-to-inventory result, no in-world placement.
        public UniTask<NetworkResponse<FacilityBuy>> BuyKeepAsync(FacilityNo facilityNo)
            => facilityBackend.BuyAsync(
                facilityNo, 0, 0, 0, EFacilityState.Inventory);
    }
}
