using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Network.Core;
using FS1.Network.Errors;
using FS1.Network.L2C;

namespace FS1.Backend
{
    // Domain port for fleet movement commands (Ocean scene) + the ship-roster
    // assignment (ships ride the fleet domain surface). Mirrors ILobbyClient 1:1;
    // LocalFleetBackend owns the localbackend movement + assignment state.
    public interface IFleetBackend
    {
        UniTask<NetworkResponse<FleetTarget>> TargetAsync(
            int targetPosX, int targetPosY,
            Action<FleetTarget> onSuccess = null,
            Action<Proto> onError = null);

        UniTask<NetworkResponse<FleetPath>> PathAsync(
            DefaultFleetNo fleetIdx,
            Action<FleetPath> onSuccess = null,
            Action<Proto> onError = null);

        UniTask<NetworkResponse<FleetArrive>> ArriveAsync(
            Action<FleetArrive> onSuccess = null,
            Action<Proto> onError = null);

        // fleet/assignCrew (declarative last-write-wins): crewNos is the ship's NEW
        // FULL ROSTER, order preserved ([0] = the captain; the server persists 1-based
        // cabin indexes, cabin 1 = captain). Absent roster members are unassigned;
        // crews on another ship are pulled automatically; an empty list clears the
        // roster. The response (and the published L2C FleetAssignCrew) carries every
        // affected ship + crew.
        UniTask<NetworkResponse<FleetAssignCrew>> AssignCrewAsync(
            ShipId shipId, List<CrewNo> crewNos,
            Action<FleetAssignCrew> onSuccess = null,
            Action<Proto> onError = null);

        // fleet/changeFleet: move a ship between dock (fleetIdx 0) and a fleet (fleetIdx>=1).
        // Joining a fleet assigns crewNos (>=1 required) atomically with the fleet_idx change AND
        // places the ship at formationIdx (the fleet slot NUMBER: 1..10, front slot = 1 — 0 is
        // reserved for the dock); moving to the dock clears the roster and forces formationIdx 0.
        // Response carries the moved ship + affected crews.
        UniTask<NetworkResponse<FleetChangeFleet>> ChangeFleetAsync(
            DefaultFleetNo fleetIdx, int formationIdx, ShipId shipId, List<CrewNo> crewNos,
            Action<FleetChangeFleet> onSuccess = null,
            Action<Proto> onError = null);
    }
}
