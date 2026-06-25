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
    // Server-backed IFacilityBackend: thin pass-through to ILobbyClient. The
    // lobby methods already publish their L2C response on NetworkEventBus via
    // NetworkClientBase.SendAsync, so FacilityStore updates itself — no extra
    // side effects here (mirror RemoteAuthBackend).
    public sealed class RemoteFacilityBackend : IFacilityBackend
    {
        private readonly ILobbyClient lobby;

        public RemoteFacilityBackend(ILobbyClient lobby)
        {
            this.lobby = lobby;
        }

        public UniTask<NetworkResponse<FacilityKeep>> KeepAsync(
            FacilityId facilityId,
            Action<FacilityKeep> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqFacilityKeep(facilityId, onSuccess, onError);

        public UniTask<NetworkResponse<FacilityMove>> MoveAsync(
            FacilityId facilityId, int posX, int posY, int direction,
            Action<FacilityMove> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqFacilityMove(facilityId, posX, posY, direction, onSuccess, onError);

        public UniTask<NetworkResponse<FacilityBuy>> BuyAsync(
            FacilityNo facilityNo,
            int posX = 0, int posY = 0, int direction = 0,
            EFacilityState state = EFacilityState.Inventory,
            Action<FacilityBuy> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqFacilityBuy(facilityNo, posX, posY, direction, state, onSuccess, onError);

        public UniTask<NetworkResponse<FacilityLevelUpStorage>> LevelUpStorageAsync(
            FacilityId facilityId,
            Action<FacilityLevelUpStorage> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqFacilityLevelUpStorage(facilityId, onSuccess, onError);

        public UniTask<NetworkResponse<FacilityAssignCrew>> AssignCrewAsync(
            FacilityId facilityId, CrewNo crewNo,
            Action<FacilityAssignCrew> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqFacilityAssignCrew(facilityId, crewNo, onSuccess, onError);

        public UniTask<NetworkResponse<FacilityChangeProduction>> ChangeProductionAsync(
            FacilityId facilityId, ProductionNo productionNo,
            Action<FacilityChangeProduction> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqFacilityChangeProduction(facilityId, productionNo, onSuccess, onError);

        public UniTask<NetworkResponse<FacilityAddProducedCount>> AddProducedCountAsync(
            FacilityId facilityId,
            Action<FacilityAddProducedCount> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqFacilityAddProducedCount(facilityId, onSuccess, onError);

        public UniTask<NetworkResponse<FacilityGetProducedItems>> GetProducedItemsAsync(
            FacilityId facilityId,
            Action<FacilityGetProducedItems> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqFacilityGetProducedItems(facilityId, onSuccess, onError);

        // Field-less harvest-all: pass straight through to the lobby (no facilityId). SendAsync
        // publishes the L2C FacilityGetAllProducedItems on NetworkEventBus + bridges the ItemDiff
        // via DispatchResponseEffects, so FacilityStore / ItemStore update themselves — nothing to
        // do here (the RemoteFacilityBackend.GetProducedItemsAsync precedent, just no facilityId).
        public UniTask<NetworkResponse<FacilityGetAllProducedItems>> GetAllProducedItemsAsync(
            Action<FacilityGetAllProducedItems> onSuccess = null,
            Action<Proto> onError = null)
            => lobby.ReqFacilityGetAllProducedItems(onSuccess, onError);
    }
}
