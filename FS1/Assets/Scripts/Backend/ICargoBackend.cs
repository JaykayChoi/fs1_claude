using System;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Network.Core;
using FS1.Network.Errors;
using FS1.Network.L2C;

namespace FS1.Backend
{
    // Domain port for fleet cargo (선창) moves: load goods from the itemstore (창고)
    // into the FirstFleet's cargo, unload one type back, or unload the entire hold.
    // Gameplay (StoragePopupViewModel) injects this instead of ILobbyClient so the
    // transport (go server) vs localbackend (Steam) implementation can vary without touching
    // call sites — RemoteCargoBackend wraps ILobbyClient online; LocalCargoBackend is
    // the localbackend authority (+ CargoBackendResolverForDev). Signatures mirror
    // ILobbyClient 1:1 so migrating a call site is a pure dependency swap.
    public interface ICargoBackend
    {
        // item/loadCargo — move `count` of `itemNo` (goods only) from the itemstore into
        // the fleet's cargo. Response carries the updated Fleet + the itemstore consume
        // ItemDiff. Rejections: CodeInvalidParam (count<=0 / non-goods), CodePortTooFar
        // (moving fleet), CodeFleetCargoFull (capacity), CodeInsufficientItem (shortfall).
        UniTask<NetworkResponse<ItemLoadCargo>> LoadCargoAsync(
            DefaultFleetNo fleetIdx, ItemNo itemNo, int count,
            Action<ItemLoadCargo> onSuccess = null,
            Action<Proto> onError = null);

        // item/unloadCargo — move `count` of `itemNo` from cargo back into the itemstore.
        // Response carries the updated Fleet + the grant ItemDiff (+ a TrackDiff when the
        // GetItem accumulation changed). Rejections: CodeInvalidParam, CodePortTooFar,
        // CodeInsufficientItem (cargo slot missing/short), storage-capacity overflow.
        UniTask<NetworkResponse<ItemUnloadCargo>> UnloadCargoAsync(
            DefaultFleetNo fleetIdx, ItemNo itemNo, int count,
            Action<ItemUnloadCargo> onSuccess = null,
            Action<Proto> onError = null);

        // item/unloadAllCargo — move the ENTIRE cargo hold back into the itemstore in one
        // atomic batch ("모두 하역"). Response carries the (emptied) Fleet + the merged grant
        // ItemDiff (+ a TrackDiff when changed). An already-empty hold is a no-op success.
        UniTask<NetworkResponse<ItemUnloadAllCargo>> UnloadAllCargoAsync(
            DefaultFleetNo fleetIdx,
            Action<ItemUnloadAllCargo> onSuccess = null,
            Action<Proto> onError = null);
    }
}
