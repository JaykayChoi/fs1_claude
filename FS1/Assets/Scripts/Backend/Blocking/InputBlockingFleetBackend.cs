using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Models.Application;
using FS1.Network.Core;
using FS1.Network.Errors;
using FS1.Network.L2C;

namespace FS1.Backend.Blocking
{
    /// <summary>
    /// Default-on input-blocking decorator for the Fleet domain. Target (the sail
    /// gesture) and AssignCrew (the ship-roster gesture) block; Path + Arrive are
    /// exempt — they are AUTOMATIC follow-ups of the Target gesture, not separate
    /// player taps, so blocking them would over-block. Forwards through
    /// <see cref="IServerRequestBlockService.Track"/>; exempt labels are Track
    /// pass-throughs. The composition root binds this as the public
    /// <see cref="IFleetBackend"/> via a factory that injects the underlying concrete
    /// as <c>inner</c> — no marker interface, no concrete change.
    /// </summary>
    public sealed class InputBlockingFleetBackend : IFleetBackend
    {
        private readonly IFleetBackend inner;
        private readonly IServerRequestBlockService blockService;

        public InputBlockingFleetBackend(
            IFleetBackend inner,
            IServerRequestBlockService blockService)
        {
            this.inner = inner;
            this.blockService = blockService;
        }

        public UniTask<NetworkResponse<FleetTarget>> TargetAsync(
            int targetPosX, int targetPosY,
            Action<FleetTarget> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(
                inner.TargetAsync(targetPosX, targetPosY, onSuccess, onError),
                "Fleet.Target");

        public UniTask<NetworkResponse<FleetPath>> PathAsync(
            DefaultFleetNo fleetIdx,
            Action<FleetPath> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(
                inner.PathAsync(fleetIdx, onSuccess, onError),
                ServerRequestExemptions.FleetPath);

        public UniTask<NetworkResponse<FleetArrive>> ArriveAsync(
            Action<FleetArrive> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(
                inner.ArriveAsync(onSuccess, onError),
                ServerRequestExemptions.FleetArrive);

        public UniTask<NetworkResponse<FleetAssignCrew>> AssignCrewAsync(
            ShipId shipId, List<CrewNo> crewNos,
            Action<FleetAssignCrew> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(
                inner.AssignCrewAsync(shipId, crewNos, onSuccess, onError),
                "Fleet.AssignCrew");

        public UniTask<NetworkResponse<FleetChangeFleet>> ChangeFleetAsync(
            DefaultFleetNo fleetIdx, int formationIdx, ShipId shipId, List<CrewNo> crewNos,
            Action<FleetChangeFleet> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(
                inner.ChangeFleetAsync(fleetIdx, formationIdx, shipId, crewNos, onSuccess, onError),
                "Fleet.ChangeFleet");
    }
}
