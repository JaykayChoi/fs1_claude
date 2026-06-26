using System;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Models.Application;
using FS1.Network.Core;
using FS1.Network.Errors;
using FS1.Network.L2C;

namespace FS1.Backend.Blocking
{
    /// <summary>
    /// Default-on enrollment decorator for the Facility domain (the global
    /// server-request input blocker; .omc/plans/server-request-input-blocker.md).
    /// Every method forwards to the inner backend through
    /// <see cref="IServerRequestBlockService.Track"/> with a unique, stable route
    /// label, so each Facility mutation raises the block for its in-flight window.
    /// No method is exempt — every facility mutation is a player gesture worth
    /// guarding against double-submit.
    ///
    /// The composition root binds this as the public <see cref="IFacilityBackend"/>
    /// and constructs it via a factory that injects the underlying backend concrete
    /// (Remote / Local / resolver, resolved <c>.AsSelf()</c>) as <paramref name="inner"/>.
    /// This avoids a marker interface — and therefore avoids touching any backend
    /// concrete (no Local* change). Compile-time safety is preserved: this class
    /// implements <see cref="IFacilityBackend"/>, so a new port method breaks the
    /// build until it is wrapped here. The cross-domain GetItem accumulation that
    /// injects the LocalFacilityBackend CONCRETE bypasses this decorator (it does
    /// not go through the IFacilityBackend port), so it never raises a block.
    /// </summary>
    public sealed class InputBlockingFacilityBackend : IFacilityBackend
    {
        private readonly IFacilityBackend inner;
        private readonly IServerRequestBlockService blockService;

        public InputBlockingFacilityBackend(
            IFacilityBackend inner,
            IServerRequestBlockService blockService)
        {
            this.inner = inner;
            this.blockService = blockService;
        }

        public UniTask<NetworkResponse<FacilityKeep>> KeepAsync(
            FacilityId facilityId,
            Action<FacilityKeep> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(inner.KeepAsync(facilityId, onSuccess, onError), "Facility.Keep");

        public UniTask<NetworkResponse<FacilityMove>> MoveAsync(
            FacilityId facilityId, int posX, int posY, int direction,
            Action<FacilityMove> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(
                inner.MoveAsync(facilityId, posX, posY, direction, onSuccess, onError),
                "Facility.Move");

        public UniTask<NetworkResponse<FacilityBuy>> BuyAsync(
            FacilityNo facilityNo,
            int posX = 0, int posY = 0, int direction = 0,
            EFacilityState state = EFacilityState.Inventory,
            Action<FacilityBuy> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(
                inner.BuyAsync(facilityNo, posX, posY, direction, state, onSuccess, onError),
                "Facility.Buy");

        public UniTask<NetworkResponse<FacilityLevelUpStorage>> LevelUpStorageAsync(
            FacilityId facilityId,
            Action<FacilityLevelUpStorage> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(
                inner.LevelUpStorageAsync(facilityId, onSuccess, onError),
                "Facility.LevelUpStorage");

        public UniTask<NetworkResponse<FacilityAssignCrew>> AssignCrewAsync(
            FacilityId facilityId, CrewNo crewNo,
            Action<FacilityAssignCrew> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(
                inner.AssignCrewAsync(facilityId, crewNo, onSuccess, onError),
                "Facility.AssignCrew");

        public UniTask<NetworkResponse<FacilityChangeProduction>> ChangeProductionAsync(
            FacilityId facilityId, ProductionNo productionNo,
            Action<FacilityChangeProduction> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(
                inner.ChangeProductionAsync(facilityId, productionNo, onSuccess, onError),
                "Facility.ChangeProduction");

        public UniTask<NetworkResponse<FacilityAddProducedCount>> AddProducedCountAsync(
            FacilityId facilityId,
            Action<FacilityAddProducedCount> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(
                inner.AddProducedCountAsync(facilityId, onSuccess, onError),
                "Facility.AddProducedCount");

        public UniTask<NetworkResponse<FacilityGetProducedItems>> GetProducedItemsAsync(
            FacilityId facilityId,
            Action<FacilityGetProducedItems> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(
                inner.GetProducedItemsAsync(facilityId, onSuccess, onError),
                "Facility.GetProducedItems");

        public UniTask<NetworkResponse<FacilityGetAllProducedItems>> GetAllProducedItemsAsync(
            Action<FacilityGetAllProducedItems> onSuccess = null,
            Action<Proto> onError = null)
            => blockService.Track(
                inner.GetAllProducedItemsAsync(onSuccess, onError),
                "Facility.GetAllProducedItems");
    }
}
