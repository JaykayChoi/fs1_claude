using System;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Network.Core;
using FS1.Network.Errors;
using FS1.Network.L2C;

namespace FS1.Backend
{
    // Domain port for shipyard ship-building commands (fleet/buildShip + fleet/getShip). Shipyard
    // load rides the FleetStatus surface (FFleetStatus.Shipyard), so there is no separate shipyard
    // status request — this port carries only the two mutations. Mirrors ILobbyClient 1:1;
    // LocalShipyardBackend owns the localbackend shipyard authority (validate against its in-memory
    // Secure* model, persist, publish the same L2C the go server returns).
    public interface IShipyardBackend
    {
        // fleet/buildShip: start ONE build. The authority validates ship exists, materials
        // sufficient, not already building, and ShipyardLevelLimit <= shipyard.level; deducts the
        // materials and sets the build slot. The response (L2C.FleetBuildShip) carries the updated
        // Shipyard + the deducted ItemDiff (negative deltas).
        UniTask<NetworkResponse<FleetBuildShip>> BuildShipAsync(
            ShipNo shipNo,
            Action<FleetBuildShip> onSuccess = null,
            Action<Proto> onError = null);

        // fleet/getShip: collect the finished build. The authority validates something is building
        // and the build time has elapsed; creates the ships row (fleet_idx 0), clears the build
        // slot, and advances exp/level. The response (L2C.FleetGetShip) carries the new Ship + the
        // updated Shipyard.
        UniTask<NetworkResponse<FleetGetShip>> GetShipAsync(
            Action<FleetGetShip> onSuccess = null,
            Action<Proto> onError = null);
    }
}
