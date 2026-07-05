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
    // Server-backed IShipyardBackend: thin pass-through to ILobbyClient (fleet/buildShip +
    // fleet/getShip).
    public sealed class RemoteShipyardBackend : IShipyardBackend
    {
        private readonly ILobbyClient lobby;

        public RemoteShipyardBackend(ILobbyClient lobby)
        {
            this.lobby = lobby;
        }

        public UniTask<NetworkResponse<FleetBuildShip>> BuildShipAsync(
            ShipNo shipNo,
            Action<FleetBuildShip> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqFleetBuildShip(shipNo, onSuccess, onError);

        public UniTask<NetworkResponse<FleetGetShip>> GetShipAsync(
            Action<FleetGetShip> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqFleetGetShip(onSuccess, onError);
    }
}
