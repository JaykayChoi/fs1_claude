#if FS1_INCLUDE_LOCALBACKEND
using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Backend;
using FS1.Backend.Local.World;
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
    // ★ 선창 (cargo) build materials — buildShip counts the FirstFleet's docked 선창 toward the
    //   material cost (warehouse-first, cargo for the shortfall), exactly like Facility.Buy, via the
    //   single door itemWorld.ConsumeWithCargoFallback gated on fleetWorld.IsFirstFleetDockedAtHomestead.
    //   The 선창 lives on the SHARED LocalFleetModel (the same instance the Fleet loader fills and every
    //   cargo/consume path mutates). buildShip writes the FirstFleet's new cargo column INSIDE the SINGLE
    //   SaveBuildShip tx (the SaveFacilityBuy cross-domain pattern — items → shipyards → fleets, NOT a
    //   separate LocalFleetDatabase call), then post-commit mutates LocalFleetModel.ApplyCargo and
    //   publishes the Fleet-carrying FleetBuildShip so FleetStore refreshes its cached 선창 (a localbackend
    //   publish bypasses NetworkClientBase.DispatchResponseEffects — LOCALBACKEND.md §6 GOTCHA). Because
    //   the 선창 mutation shares LocalFleetModel with LocalFleetBackend/LocalCargoBackend, cross-domain
    //   serialization here relies on the GLOBAL InputBlocking{Shipyard/Fleet/Cargo}Backend decorator
    //   (one in-flight blocking request at a time, screen-wide), NOT the per-backend mutationLock (which
    //   only serializes this backend against itself). The mutationLock guards buildShip/getShip on this
    //   instance; it does NOT guard a concurrent LocalCargoBackend touching the same fleet cargo — the
    //   input blocker does.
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

        // The localbackend `world/witem` mirror (the shared item-economy math/model-op layer) — the
        // SINGLE DOOR for buildShip's material consumption. buildShip routes ALL its build materials
        // (Goods 목재 + Money 골드) through itemWorld.ConsumeWithCargoFallback (docked-선창-aware; gold
        // is never in cargo so it stays itemstore-only), and the itemstore deductions through
        // ConsumeStackItemToDiff — so no bare LocalItemModel consume is invoked directly here
        // (RunCargoFallbackGuardTests). Holds the SAME shared LocalItemModel the Item loader fills, so
        // it is a behaviour-identical wrapper, never a second source of truth (the cross-domain spend
        // pattern — buildShip deducts against the shared items model exactly like Facility.Buy;
        // shipyards has no items of its own).
        private readonly LocalItemWorld itemWorld;

        // The localbackend `world/wfleet` mirror — the homestead dock gate. buildShip counts the
        // FirstFleet's 선창 (cargo) toward the material cost ONLY when the fleet is docked at the
        // homestead (fleetWorld.IsFirstFleetDockedAtHomestead), mirroring Facility.Buy; not docked ⇒
        // cargo is not counted (byte-identical to the itemstore-only build). The SINGLE dock-judgment
        // method both this backend and LocalFacilityBackend route through — never re-duplicated.
        private readonly LocalFleetWorld fleetWorld;

        // The SHARED fleet model (ships ride the fleet domain — the fleet model owns the ship
        // entries AND the FirstFleet's 선창 cargo manifest). getShip appends the freshly-built ship to
        // it post-commit so a later fleet/assignCrew sees it, and builds the FleetGetShip.Ship DTO
        // from it. buildShip reads/mutates the FirstFleet's cargo through it (ParseCargoSlots via the
        // world's ConsumeWithCargoFallback, ApplyCargo post-commit) and builds the published Fleet DTO
        // (ToWireDto) so FleetStore refreshes its cached 선창 after a docked-cargo build.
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
            IGameClock clock, LocalShipyardModel model, LocalItemWorld itemWorld,
            LocalFleetModel fleetModel, LocalFleetWorld fleetWorld, ICmsProvider cms)
        {
            this.backend = backend;
            this.db = db;
            this.eventBus = eventBus;
            this.clock = clock;
            this.model = model;
            this.itemWorld = itemWorld;
            this.fleetModel = fleetModel;
            this.fleetWorld = fleetWorld;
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
                // twice) then validate + split each material itemstore-first / docked-선창-fallback
                // through the SINGLE door — the go build_ship.go FoldMaterialNeeds + ConsumeWithCargoFallback
                // mirror (RunCargoFallbackGuardTests: no bare LocalItemModel consume here). When the
                // FirstFleet is docked at the homestead the material shortfall is drawn from its 선창
                // (cargo), exactly like Facility.Buy; not docked ⇒ cargo is not counted, so InvSpends ==
                // needByNo and the result is byte-identical to the old itemstore-only build. Gold (Money)
                // is never in cargo, so it always resolves itemstore-only. Insufficient TOTAL (itemstore
                // + docked cargo) → the SAME InsufficientItem reject (go witem.ValidateOptionalDiff →
                // CodeInsufficientItem; no new code). Validated against the Secure* models, NEVER the Store.
                Dictionary<int, long> needByNo = itemWorld.FoldMaterialNeeds(
                    shipRow.MaterialItemNos, shipRow.MaterialItemAmounts);

                bool docked = fleetWorld.IsFirstFleetDockedAtHomestead();
                fleetModel.TryGetFirstEntry(out FleetModelEntry fleet); // null-safe; split guards null
                CargoFallbackSplit split =
                    itemWorld.ConsumeWithCargoFallback(needByNo, docked, fleet, fleetModel);
                if (!split.Ok)
                {
                    return RejectBuild(EErrorCode.InsufficientItem, onError);
                }

                long nowSec = clock.GetUnixSec();
                int fleetIdx = fleet != null ? fleet.FleetIdx : 0;

                // (6) Persist (the FIRST persisting await) — DB-owned tx: deduct the itemstore part
                // (split.InvSpends — NOT the full need; the cargo part is drawn from fleets.cargo) +
                // materialize the shipyard row (building slot + start), AND — when cargo was drawn —
                // write the FirstFleet's new cargo column in the SAME tx (items → shipyards → fleets;
                // the SaveFacilityBuy cross-domain pattern). On a throw, reject InvalidState (both
                // models untouched — mutate-after-commit → model == DB).
                try
                {
                    await db.SaveBuildShipAsync(
                        userId, (int)model.Level, (int)model.Exp, (int)shipNo, nowSec, split.InvSpends,
                        fleetIdx, split.NewCargoJson, split.CargoChanged);
                }
                catch
                {
                    return RejectBuild(EErrorCode.InvalidState, onError);
                }

                // (7) After commit: spend the ITEMSTORE materials (invPart) in the items model + build
                // the negative item-diff (cargo was consumed in place in fleets.cargo, so it is NOT in
                // this diff — it rides the Fleet publish below, server parity), mirror the cargo
                // decrement into the fleet model, mutate the shipyard model, refresh the backup, then
                // publish. The localbackend item-diff bridge: publish ItemDiffEvent ourselves so
                // ItemStore applies the deltas (online DispatchResponseEffects does that from
                // FleetBuildShip.ItemDiff, but a localbackend publish on the bus bypasses it —
                // LOCALBACKEND.md §6 GOTCHA).
                List<Item> itemDiff = itemWorld.ConsumeStackItemToDiff(split.InvSpends);

                // Mirror the cargo decrement into the fleet model (mutate-after-commit — the DB tx
                // already wrote the same JSON to fleets.cargo). Only when cargo was drawn.
                if (split.CargoChanged && fleet != null)
                {
                    fleetModel.ApplyCargo(fleet, split.CargoSlots);
                }

                model.ApplyBuildShip((int)shipNo, nowSec);
                await backend.BackupVerifiedAsync(backend.OpenedSteamId.Value);

                var result = new FleetBuildShip
                {
                    Shipyard = model.ToWireDto(),
                    ItemDiff = itemDiff,
                };
                // When the docked 선창 covered part of the materials, carry the updated FirstFleet so
                // FleetStore refreshes its cached 선창 (a localbackend publish bypasses
                // DispatchResponseEffects — §6 GOTCHA; FleetStore.HandleFleetBuildShip reads data.Fleet).
                // A build only ever draws cargo from a DOCKED (stationary) fleet, so ToWireDto takes the
                // stationary short-circuit and never touches the tilemap — null is safe. Skipped when no
                // cargo changed (regression-safe: an itemstore-only build carries no Fleet, mirror of buy.go).
                if (split.CargoChanged && fleet != null)
                {
                    result.Fleet = fleetModel.ToWireDto(fleet, null, cms);
                }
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
