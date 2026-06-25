using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Network.Core;
using FS1.Network.L2C;

namespace FS1.Models.Application
{
    public interface IFacilityEditService
    {
        void Enter(FacilityId facilityId);
        void Exit();

        /// <summary>
        /// Persists the edited facility's position/direction through the facility
        /// backend port (facility/move). Returns true on success; the caller owns
        /// the visual revert/toast on failure. Does NOT Exit() — success/failure
        /// flow control stays with the caller.
        /// </summary>
        UniTask<bool> ConfirmMoveAsync(FacilityId facilityId, int tileX, int tileY, int direction);

        /// <summary>
        /// Stores the edited facility back to inventory through the facility
        /// backend port (facility/keep). Returns true on success.
        /// </summary>
        UniTask<bool> KeepAsync(FacilityId facilityId);

        /// <summary>
        /// Pending-purchase OK/place intent: buys the facility AND places it in one
        /// facility/buy packet (state=Placed) at (posX,posY,direction) — no separate
        /// facility/move (B2). Returns the response so the caller can reconcile the
        /// preview off the awaited result (the minted facility id) and toast the reject
        /// code on failure. The caller owns the client-side blocked-footprint pre-check
        /// (posture 3a) — a blocked placement must not call this.
        /// </summary>
        UniTask<NetworkResponse<FacilityBuy>> BuyPlaceAsync(
            FacilityNo facilityNo, int posX, int posY, int direction);

        /// <summary>
        /// Pending-purchase Keep/보관 intent: buys the facility into storage in one
        /// facility/buy packet (state=Inventory, pos 0/0/0) — the legacy buy-to-inventory
        /// result, no in-world placement. Returns the response so the caller can toast the
        /// reject code on failure.
        /// </summary>
        UniTask<NetworkResponse<FacilityBuy>> BuyKeepAsync(FacilityNo facilityNo);
    }
}
