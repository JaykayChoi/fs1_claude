// FleetBackendResolverForDev is the DEV-build runtime dispatcher: it reads BuildMode at
// call time and delegates each IFleetBackend call to the matching backend. It only exists
// in builds where LocalFleetBackend is also compiled in (FS1_INCLUDE_LOCALBACKEND). Steam
// release registers a single fixed IFleetBackend (LocalFleetBackend) directly in
// ProjectLifetimeScope and never uses this resolver; network/mobile builds register
// RemoteFleetBackend directly. Verbatim mirror of FacilityBackendResolverForDev.
#if FS1_INCLUDE_LOCALBACKEND
using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Backend.Local;
using FS1.Backend.Remote;
using FS1.Cms;
using FS1.Models;
using FS1.Models.Application;
using FS1.Network.Core;
using FS1.Network.Errors;
using FS1.Network.L2C;

namespace FS1.Backend.Dev
{
    /// <summary>
    /// IFleetBackend implementation that selects the correct backend based on the active
    /// <see cref="BuildMode"/>, mirroring <see cref="FacilityBackendResolverForDev"/>.
    /// Registered as <see cref="IFleetBackend"/> so callers are decoupled from the concrete
    /// backend.
    /// </summary>
    /// <remarks>
    /// <list type="bullet">
    /// <item><description>
    /// <see cref="BuildMode.Dev"/> and <see cref="BuildMode.Release"/>: delegates to
    /// <see cref="RemoteFleetBackend"/> (server-backed, wraps ILobbyClient).
    /// </description></item>
    /// <item><description>
    /// <see cref="BuildMode.Steam"/>: delegates to <see cref="LocalFleetBackend"/> (the
    /// localbackend authority — validates against its in-memory Secure* model, persists, publishes).
    /// </description></item>
    /// </list>
    /// The injected <see cref="LocalFleetBackend"/> is the SAME single instance registered
    /// as the ILocalStatusLoader, so the model the loader populated is the model the
    /// mutations validate.
    /// </remarks>
    public sealed class FleetBackendResolverForDev : IFleetBackend
    {
        private readonly IReadOnlyBuildModeState buildMode;
        private readonly RemoteFleetBackend remote;
        private readonly LocalFleetBackend local;

        public FleetBackendResolverForDev(
            IReadOnlyBuildModeState buildMode,
            RemoteFleetBackend remote,
            LocalFleetBackend local)
        {
            this.buildMode = buildMode;
            this.remote = remote;
            this.local = local;
        }

        /// <inheritdoc/>
        public UniTask<NetworkResponse<FleetTarget>> TargetAsync(
            int targetPosX, int targetPosY,
            Action<FleetTarget> onSuccess = null,
            Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.TargetAsync(targetPosX, targetPosY, onSuccess, onError)
                : remote.TargetAsync(targetPosX, targetPosY, onSuccess, onError);

        /// <inheritdoc/>
        public UniTask<NetworkResponse<FleetPath>> PathAsync(
            DefaultFleetNo fleetIdx,
            Action<FleetPath> onSuccess = null,
            Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.PathAsync(fleetIdx, onSuccess, onError)
                : remote.PathAsync(fleetIdx, onSuccess, onError);

        /// <inheritdoc/>
        public UniTask<NetworkResponse<FleetArrive>> ArriveAsync(
            Action<FleetArrive> onSuccess = null,
            Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.ArriveAsync(onSuccess, onError)
                : remote.ArriveAsync(onSuccess, onError);

        /// <inheritdoc/>
        public UniTask<NetworkResponse<FleetAssignCrew>> AssignCrewAsync(
            ShipId shipId, List<CrewNo> crewNos,
            Action<FleetAssignCrew> onSuccess = null,
            Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.AssignCrewAsync(shipId, crewNos, onSuccess, onError)
                : remote.AssignCrewAsync(shipId, crewNos, onSuccess, onError);

        /// <inheritdoc/>
        public UniTask<NetworkResponse<FleetChangeFleet>> ChangeFleetAsync(
            DefaultFleetNo fleetIdx, int formationIdx, ShipId shipId, List<CrewNo> crewNos,
            Action<FleetChangeFleet> onSuccess = null,
            Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.ChangeFleetAsync(fleetIdx, formationIdx, shipId, crewNos, onSuccess, onError)
                : remote.ChangeFleetAsync(fleetIdx, formationIdx, shipId, crewNos, onSuccess, onError);
    }
}
#endif
