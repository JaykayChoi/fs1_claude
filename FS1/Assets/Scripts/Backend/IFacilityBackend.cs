using System;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Network.Core;
using FS1.Network.Errors;
using FS1.Network.L2C;

namespace FS1.Backend
{
    // Domain port for facility mutations. Gameplay injects this instead of
    // ILobbyClient so the transport (go server) vs localbackend implementation can vary
    // without touching call sites — RemoteFacilityBackend wraps ILobbyClient today;
    // a future LocalFacilityBackend will provide the localbackend path (+ a resolver,
    // mirroring IAuthBackend). Signatures mirror ILobbyClient 1:1 so migrating a
    // call site is a pure dependency swap with no behaviour change.
    public interface IFacilityBackend
    {
        UniTask<NetworkResponse<FacilityKeep>> KeepAsync(
            FacilityId facilityId,
            Action<FacilityKeep> onSuccess = null,
            Action<Proto> onError = null);

        UniTask<NetworkResponse<FacilityMove>> MoveAsync(
            FacilityId facilityId, int posX, int posY, int direction,
            Action<FacilityMove> onSuccess = null,
            Action<Proto> onError = null);

        // Buy-place combine (B2): posX/posY/direction/state let one buy INSERT a facility row
        // already Placed at (x,y,dir) — no separate facility/move. The args default to
        // Inventory/0/0/0 so existing FacilityNo-only callers (botm bot, grant publisher,
        // tests) buy to the inventory at origin exactly as before. The authority validates only
        // the materials/cap and the state ∈ {Inventory,Placed} / direction ∈ {0,1} range;
        // placement validity is a client-side pre-check (posture 3a). Gameplay routes through
        // IFacilityEditService.BuyPlaceAsync / BuyKeepAsync, not this port directly.
        UniTask<NetworkResponse<FacilityBuy>> BuyAsync(
            FacilityNo facilityNo,
            int posX = 0, int posY = 0, int direction = 0,
            EFacilityState state = EFacilityState.Inventory,
            Action<FacilityBuy> onSuccess = null,
            Action<Proto> onError = null);

        // Upgrades one storage facility to its next level, consuming the next level's
        // materials (the localbackend/go server /facility/levelUpStorage mirror). Carries the target
        // facility's instance id; the backend resolves the +1 level, gates on the user level
        // unlock + material sufficiency, persists, and publishes L2C FacilityLevelUpStorage.
        UniTask<NetworkResponse<FacilityLevelUpStorage>> LevelUpStorageAsync(
            FacilityId facilityId,
            Action<FacilityLevelUpStorage> onSuccess = null,
            Action<Proto> onError = null);

        // facility/assignCrew (declarative last-write-wins): crewNo != 0 assigns that
        // crew to the facility — auto-moving it off any other facility and
        // auto-unassigning the target's previous crew; crewNo == 0 unassigns the
        // target's current crew. The response (and the published L2C
        // FacilityAssignCrew) carries EVERY facility whose derived assigned crew
        // changed and EVERY crew whose assignment changed.
        UniTask<NetworkResponse<FacilityAssignCrew>> AssignCrewAsync(
            FacilityId facilityId, CrewNo crewNo,
            Action<FacilityAssignCrew> onSuccess = null,
            Action<Proto> onError = null);

        // facility/changeProduction — set the facility's production_no (recipe). The backend
        // blocks on uncollected output / a fully-elapsed cycle, consumes no materials, and
        // stamps the producing clock only when a crew is assigned. Publishes
        // L2C FacilityChangeProduction.
        UniTask<NetworkResponse<FacilityChangeProduction>> ChangeProductionAsync(
            FacilityId facilityId, ProductionNo productionNo,
            Action<FacilityChangeProduction> onSuccess = null,
            Action<Proto> onError = null);

        // facility/addProducedCount — settle elapsed production time into produced_count,
        // consuming the recipe's materials (produced = min(timeCount, materialCount)). The
        // response carries the consumed-material itemdiff; no GetItem hook (consumption only).
        UniTask<NetworkResponse<FacilityAddProducedCount>> AddProducedCountAsync(
            FacilityId facilityId,
            Action<FacilityAddProducedCount> onSuccess = null,
            Action<Proto> onError = null);

        // facility/getProducedItems — grant product_amounts[i] * produced_count per product
        // item then zero produced_count (storage-cap gated; fires the GetItem hook). The
        // response carries the granted-item itemdiff.
        UniTask<NetworkResponse<FacilityGetProducedItems>> GetProducedItemsAsync(
            FacilityId facilityId,
            Action<FacilityGetProducedItems> onSuccess = null,
            Action<Proto> onError = null);

        // facility/getAllProducedItems — the "모두 획득" (harvest-all) batch counterpart of
        // getProducedItems: collect EVERY eligible placed facility's settled output in one call,
        // walking facility_id ascending and spending a single Goods-headroom scalar (partial fill
        // at facility-cycle granularity; non-Goods products always fully collected). Storage-cap
        // gated; fires the GetItem hook ONCE over the aggregated grant. The request has NO
        // facilityId param (cf. GetProducedItemsAsync); the response carries the touched facilities
        // + the aggregated granted-item itemdiff.
        UniTask<NetworkResponse<FacilityGetAllProducedItems>> GetAllProducedItemsAsync(
            Action<FacilityGetAllProducedItems> onSuccess = null,
            Action<Proto> onError = null);
    }
}
