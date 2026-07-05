// ShipyardBackendResolverForDev is the DEV-build runtime dispatcher: it reads BuildMode at call
// time and delegates each IShipyardBackend call to the matching backend. It only exists in builds
// where LocalShipyardBackend is also compiled in (FS1_INCLUDE_LOCALBACKEND). Steam release
// registers a single fixed IShipyardBackend (LocalShipyardBackend) directly in
// ProjectLifetimeScope and never uses this resolver; network/mobile builds register
// RemoteShipyardBackend directly. Verbatim mirror of FleetBackendResolverForDev.
#if FS1_INCLUDE_LOCALBACKEND
using System;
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
    /// IShipyardBackend implementation that selects the correct backend based on the active
    /// <see cref="BuildMode"/>, mirroring <see cref="FleetBackendResolverForDev"/>. The injected
    /// <see cref="LocalShipyardBackend"/> is the SAME single instance registered as the
    /// ILocalStatusLoader, so the model the loader populated is the model the mutations validate.
    /// </summary>
    public sealed class ShipyardBackendResolverForDev : IShipyardBackend
    {
        private readonly IReadOnlyBuildModeState buildMode;
        private readonly RemoteShipyardBackend remote;
        private readonly LocalShipyardBackend local;

        public ShipyardBackendResolverForDev(
            IReadOnlyBuildModeState buildMode,
            RemoteShipyardBackend remote,
            LocalShipyardBackend local)
        {
            this.buildMode = buildMode;
            this.remote = remote;
            this.local = local;
        }

        /// <inheritdoc/>
        public UniTask<NetworkResponse<FleetBuildShip>> BuildShipAsync(
            ShipNo shipNo,
            Action<FleetBuildShip> onSuccess = null,
            Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.BuildShipAsync(shipNo, onSuccess, onError)
                : remote.BuildShipAsync(shipNo, onSuccess, onError);

        /// <inheritdoc/>
        public UniTask<NetworkResponse<FleetGetShip>> GetShipAsync(
            Action<FleetGetShip> onSuccess = null,
            Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.GetShipAsync(onSuccess, onError)
                : remote.GetShipAsync(onSuccess, onError);
    }
}
#endif
