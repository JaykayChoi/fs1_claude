// CargoBackendResolverForDev is the DEV-build runtime dispatcher: it reads BuildMode at call
// time and delegates each ICargoBackend call to the matching backend. It only exists in builds
// where LocalCargoBackend is also compiled in (FS1_INCLUDE_LOCALBACKEND). Steam release
// registers a single fixed ICargoBackend (LocalCargoBackend) directly in ProjectLifetimeScope
// and never uses this resolver; network/mobile builds register RemoteCargoBackend directly.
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
    /// ICargoBackend implementation that selects the correct backend based on the active
    /// <see cref="BuildMode"/>, mirroring <see cref="FacilityBackendResolverForDev"/>.
    /// Registered as <see cref="ICargoBackend"/> so callers are decoupled from the concrete
    /// backend.
    /// </summary>
    /// <remarks>
    /// <list type="bullet">
    /// <item><description>
    /// <see cref="BuildMode.Dev"/> and <see cref="BuildMode.Release"/>: delegates to
    /// <see cref="RemoteCargoBackend"/> (server-backed, wraps ILobbyClient).
    /// </description></item>
    /// <item><description>
    /// <see cref="BuildMode.Steam"/>: delegates to <see cref="LocalCargoBackend"/> (the localbackend
    /// authority — validates against the shared in-memory Secure* item/fleet models, persists,
    /// publishes).
    /// </description></item>
    /// </list>
    /// The injected <see cref="LocalCargoBackend"/> validates against the SAME shared
    /// LocalItemModel / LocalFleetModel singletons the Item / Fleet loaders populate, so the
    /// model a cargo move validates is the model login filled.
    /// </remarks>
    public sealed class CargoBackendResolverForDev : ICargoBackend
    {
        private readonly IReadOnlyBuildModeState buildMode;
        private readonly RemoteCargoBackend remote;
        private readonly LocalCargoBackend local;

        public CargoBackendResolverForDev(
            IReadOnlyBuildModeState buildMode,
            RemoteCargoBackend remote,
            LocalCargoBackend local)
        {
            this.buildMode = buildMode;
            this.remote = remote;
            this.local = local;
        }

        /// <inheritdoc/>
        public UniTask<NetworkResponse<ItemLoadCargo>> LoadCargoAsync(
            DefaultFleetNo fleetIdx, ItemNo itemNo, int count,
            Action<ItemLoadCargo> onSuccess = null,
            Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.LoadCargoAsync(fleetIdx, itemNo, count, onSuccess, onError)
                : remote.LoadCargoAsync(fleetIdx, itemNo, count, onSuccess, onError);

        /// <inheritdoc/>
        public UniTask<NetworkResponse<ItemUnloadCargo>> UnloadCargoAsync(
            DefaultFleetNo fleetIdx, ItemNo itemNo, int count,
            Action<ItemUnloadCargo> onSuccess = null,
            Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.UnloadCargoAsync(fleetIdx, itemNo, count, onSuccess, onError)
                : remote.UnloadCargoAsync(fleetIdx, itemNo, count, onSuccess, onError);

        /// <inheritdoc/>
        public UniTask<NetworkResponse<ItemUnloadAllCargo>> UnloadAllCargoAsync(
            DefaultFleetNo fleetIdx,
            Action<ItemUnloadAllCargo> onSuccess = null,
            Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.UnloadAllCargoAsync(fleetIdx, onSuccess, onError)
                : remote.UnloadAllCargoAsync(fleetIdx, onSuccess, onError);
    }
}
#endif
