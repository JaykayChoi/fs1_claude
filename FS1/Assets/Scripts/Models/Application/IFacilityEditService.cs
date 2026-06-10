using Cysharp.Threading.Tasks;
using FS1.Cms;
using UnityEngine;

namespace FS1.Models.Application
{
    public interface IFacilityEditService
    {
        void Enter(FacilityId facilityId);
        void Exit();
        void SetEditCircle(Vector2 center, float radius);
        void SetEditCircleCenter(Vector2 center);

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
    }
}
