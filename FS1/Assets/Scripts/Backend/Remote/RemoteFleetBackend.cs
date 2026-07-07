using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Backend;
using FS1.Cms;
using FS1.Network.Clients;
using FS1.Network.Core;
using FS1.Network.Errors;
using FS1.Network.L2C;

namespace FS1.Backend.Remote
{
    // Server-backed IFleetBackend: thin pass-through to ILobbyClient.
    public sealed class RemoteFleetBackend : IFleetBackend
    {
        private readonly ILobbyClient lobby;

        public RemoteFleetBackend(ILobbyClient lobby)
        {
            this.lobby = lobby;
        }

        public UniTask<NetworkResponse<FleetTarget>> TargetAsync(
            int targetPosX, int targetPosY,
            Action<FleetTarget> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqFleetTarget(targetPosX, targetPosY, onSuccess, onError);

        public UniTask<NetworkResponse<FleetPath>> PathAsync(
            DefaultFleetNo fleetIdx,
            Action<FleetPath> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqFleetPath(fleetIdx, onSuccess, onError);

        public UniTask<NetworkResponse<FleetArrive>> ArriveAsync(
            Action<FleetArrive> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqFleetArrive(onSuccess, onError);

        public UniTask<NetworkResponse<FleetAssignCrew>> AssignCrewAsync(
            ShipId shipId, List<CrewNo> crewNos,
            Action<FleetAssignCrew> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqFleetAssignCrew(shipId, crewNos, onSuccess, onError);

        public UniTask<NetworkResponse<FleetChangeFleet>> ChangeFleetAsync(
            DefaultFleetNo fleetIdx, int formationIdx, ShipId shipId, List<CrewNo> crewNos,
            Action<FleetChangeFleet> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqFleetChangeFleet(fleetIdx, formationIdx, shipId, crewNos, onSuccess, onError);
    }
}
