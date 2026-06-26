// FacilityBackendResolverForDev is the DEV-build runtime dispatcher: it reads BuildMode at
// call time and delegates each IFacilityBackend call to the matching backend. It only exists
// in builds where LocalFacilityBackend is also compiled in (FS1_INCLUDE_LOCALBACKEND). Steam
// release registers a single fixed IFacilityBackend (LocalFacilityBackend) directly in
// ProjectLifetimeScope and never uses this resolver; network/mobile builds register
// RemoteFacilityBackend directly.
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
    /// IFacilityBackend implementation that selects the correct backend based on the active
    /// <see cref="BuildMode"/>, mirroring <see cref="AuthBackendResolverForDev"/>. Registered
    /// <c>.AsSelf()</c> only (NOT as the public <see cref="IFacilityBackend"/>): the global
    /// input-blocking decorator (InputBlockingFacilityBackend) binds the public port and a DI
    /// factory wraps this resolver as its inner, so callers inject the decorator and this stays
    /// the inner dispatch.
    /// </summary>
    /// <remarks>
    /// <list type="bullet">
    /// <item><description>
    /// <see cref="BuildMode.Dev"/> and <see cref="BuildMode.Release"/>: delegates to
    /// <see cref="RemoteFacilityBackend"/> (server-backed, wraps ILobbyClient).
    /// </description></item>
    /// <item><description>
    /// <see cref="BuildMode.Steam"/>: delegates to <see cref="LocalFacilityBackend"/> (the
    /// localbackend authority — validates against its in-memory Secure* model, persists, publishes).
    /// </description></item>
    /// </list>
    /// The injected <see cref="LocalFacilityBackend"/> is the SAME single instance registered
    /// as the ILocalStatusLoader, so the model the loader populated is the model Move validates.
    /// </remarks>
    public sealed class FacilityBackendResolverForDev : IFacilityBackend
    {
        private readonly IReadOnlyBuildModeState buildMode;
        private readonly RemoteFacilityBackend remote;
        private readonly LocalFacilityBackend local;

        public FacilityBackendResolverForDev(
            IReadOnlyBuildModeState buildMode,
            RemoteFacilityBackend remote,
            LocalFacilityBackend local)
        {
            this.buildMode = buildMode;
            this.remote = remote;
            this.local = local;
        }

        /// <inheritdoc/>
        public UniTask<NetworkResponse<FacilityKeep>> KeepAsync(
            FacilityId facilityId,
            Action<FacilityKeep> onSuccess = null,
            Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.KeepAsync(facilityId, onSuccess, onError)
                : remote.KeepAsync(facilityId, onSuccess, onError);

        /// <inheritdoc/>
        public UniTask<NetworkResponse<FacilityMove>> MoveAsync(
            FacilityId facilityId, int posX, int posY, int direction,
            Action<FacilityMove> onSuccess = null,
            Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.MoveAsync(facilityId, posX, posY, direction, onSuccess, onError)
                : remote.MoveAsync(facilityId, posX, posY, direction, onSuccess, onError);

        /// <inheritdoc/>
        public UniTask<NetworkResponse<FacilityBuy>> BuyAsync(
            FacilityNo facilityNo,
            int posX = 0, int posY = 0, int direction = 0,
            EFacilityState state = EFacilityState.Inventory,
            Action<FacilityBuy> onSuccess = null,
            Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.BuyAsync(facilityNo, posX, posY, direction, state, onSuccess, onError)
                : remote.BuyAsync(facilityNo, posX, posY, direction, state, onSuccess, onError);

        /// <inheritdoc/>
        public UniTask<NetworkResponse<FacilityLevelUpStorage>> LevelUpStorageAsync(
            FacilityId facilityId,
            Action<FacilityLevelUpStorage> onSuccess = null,
            Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.LevelUpStorageAsync(facilityId, onSuccess, onError)
                : remote.LevelUpStorageAsync(facilityId, onSuccess, onError);

        /// <inheritdoc/>
        public UniTask<NetworkResponse<FacilityAssignCrew>> AssignCrewAsync(
            FacilityId facilityId, CrewNo crewNo,
            Action<FacilityAssignCrew> onSuccess = null,
            Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.AssignCrewAsync(facilityId, crewNo, onSuccess, onError)
                : remote.AssignCrewAsync(facilityId, crewNo, onSuccess, onError);

        /// <inheritdoc/>
        public UniTask<NetworkResponse<FacilityChangeProduction>> ChangeProductionAsync(
            FacilityId facilityId, ProductionNo productionNo,
            Action<FacilityChangeProduction> onSuccess = null,
            Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.ChangeProductionAsync(facilityId, productionNo, onSuccess, onError)
                : remote.ChangeProductionAsync(facilityId, productionNo, onSuccess, onError);

        /// <inheritdoc/>
        public UniTask<NetworkResponse<FacilityAddProducedCount>> AddProducedCountAsync(
            FacilityId facilityId,
            Action<FacilityAddProducedCount> onSuccess = null,
            Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.AddProducedCountAsync(facilityId, onSuccess, onError)
                : remote.AddProducedCountAsync(facilityId, onSuccess, onError);

        /// <inheritdoc/>
        public UniTask<NetworkResponse<FacilityGetProducedItems>> GetProducedItemsAsync(
            FacilityId facilityId,
            Action<FacilityGetProducedItems> onSuccess = null,
            Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.GetProducedItemsAsync(facilityId, onSuccess, onError)
                : remote.GetProducedItemsAsync(facilityId, onSuccess, onError);

        /// <inheritdoc/>
        public UniTask<NetworkResponse<FacilityGetAllProducedItems>> GetAllProducedItemsAsync(
            Action<FacilityGetAllProducedItems> onSuccess = null,
            Action<Proto> onError = null)
            => buildMode.Current == BuildMode.Steam
                ? local.GetAllProducedItemsAsync(onSuccess, onError)
                : remote.GetAllProducedItemsAsync(onSuccess, onError);
    }
}
#endif
