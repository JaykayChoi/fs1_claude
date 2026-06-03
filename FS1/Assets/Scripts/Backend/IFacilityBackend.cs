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
    }
}
