using System;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Network.Core;
using FS1.Network.Errors;
using FS1.Network.L2C;

namespace FS1.Backend
{
    // Domain port for facility mutations. Gameplay injects this instead of
    // ILobbyClient so the transport (server) vs offline implementation can vary
    // without touching call sites — RemoteFacilityBackend wraps ILobbyClient today;
    // a future LocalFacilityBackend will provide the offline path (+ a resolver,
    // mirroring IAuthBackend). Signatures mirror ILobbyClient 1:1 so migrating a
    // call site is a pure dependency swap with no behaviour change.
    public interface IFacilityBackend
    {
        UniTask<NetworkResponse<FacilityKeep>> KeepAsync(
            FacilityId facilityId,
            Action<FacilityKeep> onSuccess = null,
            Action<Proto> onError = null);

        UniTask<NetworkResponse<FacilityMove>> MoveAsync(
            FacilityId facilityId, int posX, int posY, int direction,
            Action<FacilityMove> onSuccess = null,
            Action<Proto> onError = null);

        UniTask<NetworkResponse<FacilityBuy>> BuyAsync(
            FacilityNo facilityNo,
            Action<FacilityBuy> onSuccess = null,
            Action<Proto> onError = null);

        // Upgrades one storage facility to its next level, consuming the next level's
        // materials (the offline/server /facility/levelUpStorage mirror). Carries the target
        // facility's instance id; the backend resolves the +1 level, gates on the user level
        // unlock + material sufficiency, persists, and publishes L2C FacilityLevelUpStorage.
        UniTask<NetworkResponse<FacilityLevelUpStorage>> LevelUpStorageAsync(
            FacilityId facilityId,
            Action<FacilityLevelUpStorage> onSuccess = null,
            Action<Proto> onError = null);

        // facility/assignCrew (declarative last-write-wins): crewNo != 0 assigns that
        // crew to the facility — auto-moving it off any other facility and
        // auto-unassigning the target's previous crew; crewNo == 0 unassigns the
        // target's current crew. The response (and the published L2C
        // FacilityAssignCrew) carries EVERY facility whose derived assigned crew
        // changed and EVERY crew whose assignment changed.
        UniTask<NetworkResponse<FacilityAssignCrew>> AssignCrewAsync(
            FacilityId facilityId, CrewNo crewNo,
            Action<FacilityAssignCrew> onSuccess = null,
            Action<Proto> onError = null);
    }
}
