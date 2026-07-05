#if FS1_INCLUDE_LOCALBACKEND
using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Backend;
using FS1.Cms;
using FS1.Network;
using FS1.Network.Core;
using FS1.Network.Errors;
using FS1.Network.L2C;

namespace FS1.Backend.Local
{
    // SERVER-PARITY: go/lobbyd/route/fleet/build_ship.go#handleBuildShip — change both sides
    // SERVER-PARITY: go/lobbyd/route/fleet/get_ship.go#handleGetShip — change both sides
    // Shipyard domain localbackend (the "API/business" half of the domain's two-class split:
    // LocalShipyardDatabase = DB queries, this = API processing). This class is the localbackend
    // authority for the Shipyard domain (LOCALBACKEND.md §4 Layer 3 / the go server's
    // route/fleet/{build_ship,get_ship}.go). It implements BOTH:
    //   - ILocalStatusLoader (Order 3, BEFORE Fleet 4) — the LOAD half, and
    //   - IShipyardBackend — the MUTATION half (buildShip / getShip).
    //
    // ★ F2 — THE LOADER HALF PUBLISHES NOTHING. Unlike every other status loader, LoadAndPublishAsync
    //   does NOT assemble a DTO and Publish it. There is NO shipyard status event on the go wire —
    //   shipyard reaches the client ONLY inside FFleetStatus.Shipyard, which LocalFleetBackend (the
    //   SOLE publisher) composes by reading THIS backend's LocalShipyardModel. So the loader's only
    //   job is to load the shipyards row and STAMP the Secure* model; a Publish here would either
    //   double-emit or emit a status event that does not exist on the wire. Do NOT "fix" this to
    //   follow the generic sec6-step-2 "assemble DTO + Publish" recipe. Order 3 guarantees the model
    //   is stamped BEFORE Fleet (Order 4) publishes FleetStatus.Shipyard from it.
    //
    // SINGLE shared instance (the cheat-defense load-bearing invariant): the loader role populates
    // the in-memory Secure* model, and the mutation role validates against THAT same model — so both
    // roles MUST run on one object (one Lifetime.Singleton registered As<ILocalStatusLoader>()
    // .AsSelf(), injected into ShipyardBackendResolverForDev as the concrete LocalShipyardBackend).
    // Two instances would let buildShip/getShip validate a model the loader never filled → every
    // mutation spuriously rejects.
    //
    // The mutations follow the LocalFleetBackend.TargetAsync envelope: mutationLock.WaitAsync →
    // freshness guard → validate against the Secure* model (mirror the go checks) → persist one tx →
    // post-commit apply Secure* + BackupVerifiedAsync → publish the L2C event → release. Reject codes
    // mirror go, one SPECIFIC reason per rejection (ShipyardBusy / ShipyardLevelTooLow /
    // InsufficientItem for build; ShipNotBuilding / ShipStillBuilding for getShip); freshness / tx
    // throw → InvalidState (the localbackend-only guards).
    public sealed class LocalShipyardBackend : IShipyardBackend, ILocalStatusLoader
    {
        private readonly LocalBackend backend;
        private readonly ILocalShipyardDatabase db;
        private readonly NetworkEventBus eventBus;
        private readonly IGameClock clock;

        // The in-memory authoritative shipyard model (the genv.FShipyard mirror; LOCALBACKEND.md
        // §3/§4). A SHARED DI singleton: this backend is its sole loader/mutator, AND
        // LocalFleetBackend READS it to compose FleetStatus.Shipyard (the single-publisher model).
        // It MUST be the same instance LocalFleetBackend is injected with.
        private readonly LocalShipyardModel model;

        // The SHARED items model (the cross-domain spend pattern — buildShip deducts build materials
        // against THIS same instance the Item loader fills, exactly like Facility.Buy; shipyards has
        // no items of its own). Read-only sufficiency check pre-tx, SpendStack post-commit.
        private readonly LocalItemModel itemModel;

        // The SHARED fleet model (ships ride the fleet domain — the fleet model owns the ship
        // entries). getShip appends the freshly-built ship to it post-commit so a later
        // fleet/assignCrew sees it, and builds the FleetGetShip.Ship DTO from it.
        private readonly LocalFleetModel fleetModel;

        // CMS — the ship row (materials, ShipyardLevelLimit, ShipyardExp, ShipbuildingTimeSec).
        private readonly ICmsProvider cms;

        // Serializes the WHOLE of buildShip + getShip (validate → tx → mutate → publish) on this
        // instance, exactly like LocalFleetBackend.mutationLock — both validate against the
        // in-memory model before their first await and mutate after commit, so without this lock
        // two overlapping calls could both validate the same pre-mutation state.
        private readonly System.Threading.SemaphoreSlim mutationLock =
            new System.Threading.SemaphoreSlim(1, 1);

        public LocalShipyardBackend(
            LocalBackend backend, ILocalShipyardDatabase db, NetworkEventBus eventBus,
            IGameClock clock, LocalShipyardModel model, LocalItemModel itemModel,
            LocalFleetModel fleetModel, ICmsProvider cms)
        {
            this.backend = backend;
            this.db = db;
            this.eventBus = eventBus;
            this.clock = clock;
            this.model = model;
            this.itemModel = itemModel;
            this.fleetModel = fleetModel;
            this.cms = cms;
        }

        // Order 3 — BEFORE Fleet (4). The shipyard model must be stamped before LocalFleetBackend
        // (the sole publisher) reads it into FleetStatus.Shipyard. See the class F2 note.
        public int Order => 3;

        // Exposed internal for the editor test runner to drive the load/mutate sequence through the
        // public surface, and for LocalFleetBackend to read when composing FleetStatus.Shipyard.
        public LocalShipyardModel Model => model;

        // The LOAD half — F2: PUBLISHES NOTHING. Loads the shipyards row into the authoritative
        // Secure* model and stamps the active save id for the mutation freshness guard. A rowless
        // user defaults to {level 1, exp 0, building 0, start 0} inside LoadFrom (the go
        // NewShipyard() mirror). LocalFleetBackend publishes the shipyard state as part of
        // FleetStatus.Shipyard.
        public async UniTask LoadAndPublishAsync()
        {
            List<ShipyardRow> rows = await db.GetActiveSaveShipyardRowsAsync();
            model.LoadFrom(rows, backend.ActiveSaveId);
        }

        // SERVER-PARITY: go/lobbyd/route/fleet/build_ship.go#handleBuildShip — change both sides
        public async UniTask<NetworkResponse<FleetBuildShip>> BuildShipAsync(
            ShipNo shipNo,
            Action<FleetBuildShip> onSuccess = null,
            Action<Proto> onError = null)
        {
            await mutationLock.WaitAsync();
            try
            {
                // (1) Freshness guard (LOCALBACKEND.md G1).
                if (model.LoadedForSaveId == null || model.LoadedForSaveId != backend.ActiveSaveId)
                {
                    return RejectBuild(EErrorCode.InvalidState, onError);
                }

                long userId = backend.ActiveSaveId.Value.Value;

                // (2) Ship exists in CMS (go handleBuildShip's cms.Ship[ShipNo] miss → InvalidParam).
                CmsShipRow shipRow = cms.GetShip(shipNo);
                if (shipRow == null)
                {
                    return RejectBuild(EErrorCode.InvalidParam, onError);
                }

                // (3) Not already building (go's building_ship_no != 0 → CodeShipyardBusy).
                if (model.IsBuilding())
                {
                    return RejectBuild(EErrorCode.ShipyardBusy, onError);
                }

                // (4) Shipyard level gate (go's ShipyardLevelLimit > shipyard.level →
                // CodeShipyardLevelTooLow), validated against the Secure* level.
                if (shipRow.ShipyardLevelLimit > (int)model.Level)
                {
                    return RejectBuild(EErrorCode.ShipyardLevelTooLow, onError);
                }

                // (5) Fold the material requirement by item_no (a ship may list the same item_no
                // twice) and validate sufficiency against the Secure* items model (NEVER the display
                // Store) — the go server's witem.ValidateOptionalDiff → CodeInsufficientItem mirror.
                var spends = new Dictionary<int, long>();
                if (shipRow.MaterialItemNos != null && shipRow.MaterialItemAmounts != null)
                {
                    int count = Math.Min(shipRow.MaterialItemNos.Count, shipRow.MaterialItemAmounts.Count);
                    for (int i = 0; i < count; i++)
                    {
                        int itemNo = shipRow.MaterialItemNos[i];
                        long amount = shipRow.MaterialItemAmounts[i];
                        if (amount <= 0)
                        {
                            continue;
                        }
                        spends.TryGetValue(itemNo, out long running);
                        spends[itemNo] = running + amount;
                    }
                }
                foreach (KeyValuePair<int, long> kv in spends)
                {
                    if (!itemModel.HasStack(kv.Key, kv.Value))
                    {
                        return RejectBuild(EErrorCode.InsufficientItem, onError);
                    }
                }

                long nowSec = clock.GetUnixSec();

                // (6) Persist (the FIRST persisting await) — DB-owned tx: deduct materials +
                // materialize the shipyard row (building slot + start). On a throw, reject
                // InvalidState (model untouched — mutate-after-commit → model == DB).
                try
                {
                    await db.SaveBuildShipAsync(
                        userId, (int)model.Level, (int)model.Exp, (int)shipNo, nowSec, spends);
                }
                catch
                {
                    return RejectBuild(EErrorCode.InvalidState, onError);
                }

                // (7) After commit: spend the materials in the items model + build the negative
                // item-diff, mutate the shipyard model, refresh the backup, then publish. The
                // localbackend item-diff bridge: publish ItemDiffEvent ourselves so ItemStore applies
                // the deltas (online DispatchResponseEffects does that from FleetBuildShip.ItemDiff,
                // but a localbackend publish on the bus bypasses it — LOCALBACKEND.md §6 GOTCHA).
                var itemDiff = new List<Item>();
                foreach (KeyValuePair<int, long> kv in spends)
                {
                    ItemModelEntry entry = itemModel.SpendStack(kv.Key, kv.Value);
                    if (entry != null)
                    {
                        itemDiff.Add(new Item
                        {
                            Id = (ItemId)(ulong)entry.Id,
                            No = (ItemNo)entry.No,
                            Amount = (I64Id)(-kv.Value),
                            Lv = entry.Lv,
                            Opt = entry.Opt,
                        });
                    }
                }

                model.ApplyBuildShip((int)shipNo, nowSec);
                await backend.BackupVerifiedAsync(backend.OpenedSteamId.Value);

                var result = new FleetBuildShip
                {
                    Shipyard = model.ToWireDto(),
                    ItemDiff = itemDiff,
                };
                if (itemDiff.Count > 0)
                {
                    eventBus.Publish(new ItemDiffEvent(itemDiff));
                }
                eventBus.Publish<FleetBuildShip>(result);
                onSuccess?.Invoke(result);

                return new NetworkResponse<FleetBuildShip> { IsSuccess = true, Data = result };
            }
            finally
            {
                mutationLock.Release();
            }
        }

        // SERVER-PARITY: go/lobbyd/route/fleet/get_ship.go#handleGetShip — change both sides
        public async UniTask<NetworkResponse<FleetGetShip>> GetShipAsync(
            Action<FleetGetShip> onSuccess = null,
            Action<Proto> onError = null)
        {
            await mutationLock.WaitAsync();
            try
            {
                // (1) Freshness guard.
                if (model.LoadedForSaveId == null || model.LoadedForSaveId != backend.ActiveSaveId)
                {
                    return RejectGet(EErrorCode.InvalidState, onError);
                }

                long userId = backend.ActiveSaveId.Value.Value;

                // (2) Something must be building (go's building_ship_no == 0 → CodeShipNotBuilding).
                if (!model.IsBuilding())
                {
                    return RejectGet(EErrorCode.ShipNotBuilding, onError);
                }

                int buildingShipNo = (int)model.BuildingShipNo;
                CmsShipRow shipRow = cms.GetShip((ShipNo)buildingShipNo);
                if (shipRow == null)
                {
                    // A committed build slot with no CMS row is a data-integrity impossibility
                    // (the ship_no was validated at buildShip time), so this reports InvalidState —
                    // matching the go getShip twin (get_ship.go: CodeInvalidState). NOTE: buildShip's
                    // cms miss is InvalidParam (an unvalidated request arg); getShip's is InvalidState
                    // (a corrupt already-committed slot). The two handlers deliberately differ.
                    return RejectGet(EErrorCode.InvalidState, onError);
                }

                // (3) Build-time elapsed gate (go's now - building_start < ShipbuildingTimeSec →
                // CodeShipStillBuilding), validated against the Secure* start.
                long nowSec = clock.GetUnixSec();
                long elapsed = nowSec - (long)model.BuildingStartUnixSec;
                if (elapsed < shipRow.ShipbuildingTimeSec)
                {
                    return RejectGet(EErrorCode.ShipStillBuilding, onError);
                }

                // (4) Advance the exp/level curve (go's exp += ShipyardExp; level =
                // ShipyardLevelFromExp(exp)).
                int newExp = (int)model.Exp + shipRow.ShipyardExp;
                int newLevel = CmsEx.ShipyardLevelFromExp(newExp);

                // (5) Persist (the FIRST persisting await) — DB-owned tx: clear the build slot +
                // advance exp/level, then INSERT the built ship (fleet_idx 0). On a throw, reject
                // InvalidState (models untouched).
                long shipId;
                try
                {
                    shipId = await db.SaveGetShipAsync(userId, newLevel, newExp, buildingShipNo, 0);
                }
                catch
                {
                    return RejectGet(EErrorCode.InvalidState, onError);
                }

                // (6) After commit: mutate the shipyard model (clear slot + advance curve), mirror
                // the new ship into the SHARED fleet authority model (ships ride the fleet domain)
                // and build its DTO, refresh the backup, then publish FleetGetShip.
                model.ApplyGetShip(newExp, newLevel);
                Ship shipDto = fleetModel.AddShipAndBuildDto(shipId, buildingShipNo, 0);
                await backend.BackupVerifiedAsync(backend.OpenedSteamId.Value);

                var result = new FleetGetShip
                {
                    Ship = shipDto,
                    Shipyard = model.ToWireDto(),
                };
                eventBus.Publish<FleetGetShip>(result);
                onSuccess?.Invoke(result);

                return new NetworkResponse<FleetGetShip> { IsSuccess = true, Data = result };
            }
            finally
            {
                mutationLock.Release();
            }
        }

        private NetworkResponse<FleetBuildShip> RejectBuild(EErrorCode code, Action<Proto> onError)
        {
            return LocalReject.Create<FleetBuildShip>(eventBus, code, onError);
        }

        private NetworkResponse<FleetGetShip> RejectGet(EErrorCode code, Action<Proto> onError)
        {
            return LocalReject.Create<FleetGetShip>(eventBus, code, onError);
        }
    }
}
#endif
