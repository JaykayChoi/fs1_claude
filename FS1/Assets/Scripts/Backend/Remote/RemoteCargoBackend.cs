using System;
using Cysharp.Threading.Tasks;
using FS1.Backend;
using FS1.Cms;
using FS1.Network.Clients;
using FS1.Network.Core;
using FS1.Network.Errors;
using FS1.Network.L2C;

namespace FS1.Backend.Remote
{
    // Server-backed ICargoBackend: thin pass-through to ILobbyClient. The lobby
    // methods already publish their L2C response on NetworkEventBus via
    // NetworkClientBase.SendAsync, so FleetStore and ItemStore update themselves —
    // no extra side effects here (mirror RemoteFacilityBackend).
    public sealed class RemoteCargoBackend : ICargoBackend
    {
        private readonly ILobbyClient lobby;

        public RemoteCargoBackend(ILobbyClient lobby)
        {
            this.lobby = lobby;
        }

        public UniTask<NetworkResponse<ItemLoadCargo>> LoadCargoAsync(
            DefaultFleetNo fleetIdx, ItemNo itemNo, int count,
            Action<ItemLoadCargo> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqItemLoadCargo(fleetIdx, itemNo, count, onSuccess, onError);

        public UniTask<NetworkResponse<ItemUnloadCargo>> UnloadCargoAsync(
            DefaultFleetNo fleetIdx, ItemNo itemNo, int count,
            Action<ItemUnloadCargo> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqItemUnloadCargo(fleetIdx, itemNo, count, onSuccess, onError);

        public UniTask<NetworkResponse<ItemUnloadAllCargo>> UnloadAllCargoAsync(
            DefaultFleetNo fleetIdx,
            Action<ItemUnloadAllCargo> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqItemUnloadAllCargo(fleetIdx, onSuccess, onError);
    }
}
