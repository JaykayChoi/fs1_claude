#if FS1_INCLUDE_LOCALBACKEND
using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Backend;
using FS1.Backend.Local.World;
using FS1.Cms;
using FS1.Core.Ocean;
using FS1.Models.Application;
using FS1.Network;
using FS1.Network.Core;
using FS1.Network.Errors;
using FS1.Network.L2C;
using UnityEngine;

namespace FS1.Backend.Local
{
    // SERVER-PARITY: go/lobbyd/route/fleet/fleet.go#handleStatus — change both sides
    // SERVER-PARITY (INTENTIONAL DIVERGENCE): nav pathfinding reuses the client's own
    // OceanPathfinder / FleetMovementCalculator over the cleaned tilemap instead of porting go's
    // genv pathfinder (see the LOCALBACKEND OCEAN MATH REUSE note below); PathAsync is the site.
    // Fleet domain localbackend (the "API/business" half of the domain's two-class
    // split: LocalFleetDatabase = DB queries, this = API processing). This class is the
    // localbackend authority for the Fleet domain (LOCALBACKEND.md §4 Layer 3 / the go server's
    // route/fleet/fleet.go): it implements BOTH
    //   - ILocalStatusLoader (the LOAD half: assemble the L2C FleetStatus from the database
    //     and publish it) with Order => 4 (the Fleet slot, matching
    //     RemotePostLoginGameStateLoader's Item 0 -> Crew 1 -> Facility 2 -> Shipyard 3 -> Fleet 4 ->
    //     Mail 5 -> Port 6 -> Track 7 order; Shipyard 3 loads before Fleet so its Secure* model is
    //     stamped before this backend composes FleetStatus.Shipyard from it), and
    //   - IFleetBackend (the MUTATION half: Target / Path / Arrive, faithful mirrors of go's
    //     handleTarget / handleFleetPath / handleArrive).
    //
    // SINGLE shared instance (the cheat-defense load-bearing invariant): the loader role
    // populates the in-memory Secure* model, and the mutation role validates against THAT
    // same model — so both roles MUST run on one object. The DI registration enforces this
    // (one Lifetime.Singleton registered As<ILocalStatusLoader>().AsSelf(), injected into
    // FleetBackendResolverForDev as the concrete LocalFleetBackend). Two instances would let
    // Target validate a model the loader never filled → every mutation rejects InvalidState.
    //
    // LOCALBACKEND OCEAN MATH REUSE: the localbackend fleet path reuses the CLIENT'S OWN
    // OceanPathfinder / FleetMovementCalculator (relocated to FS1.Core.Ocean) over the SAME
    // cleaned tilemap the Ocean scene renders/paths against (IWorldTilemapProvider) — there
    // is no go-server-style pathfinder. The provider runs OceanReachability.MarkInlandWaterAsLand,
    // which collapses every inland-water pocket into land, so on the cleaned tilemap
    // `!IsLand(t)` is EXACTLY equivalent to go's reach.IsReachableMainSea(t): every remaining
    // sea tile IS the single main reachable component. That is why the Target reachability
    // gate is a single `tilemap.IsLand(goal)` check (NOT a FindPath — go does not call A* at
    // target time; a FindPath-null on a far-but-reachable goal is a budget/snap false-negative
    // that would wrongly reject a legal target).
    //
    // UNIT: the localbackend fleet path is Unix SECONDS end-to-end (move_start is seconds despite
    // the `move_start_unix_sec` column name; FleetMovementCalculator treats it as nowUnixSec). `now`
    // is read from IGameClock.GetUnixSec() so the elapsed-time math is server-aligned.
    public sealed class LocalFleetBackend : IFleetBackend, ILocalStatusLoader
    {
        // The number of ship slots one fleet exposes (1함대 grid = 10). Mirror of go
        // change_fleet.go fleetMaxSlots.
        private const int FleetMaxSlots = 10;

        // FleetSlotUnlockLevels[i] is the captain (user) level that unlocks fleet slot (i+2).
        // Slot 1 is always open, so this 9-entry table covers slots 2..10. Hardcoded by design —
        // there is no CMS row for it yet; a ship joining a fleet takes the next free slot, and
        // that slot's required level gates the move (ChangeFleetAsync's slot-lock).
        // SERVER-PARITY: go/lobbyd/route/fleet/change_fleet.go#fleetSlotUnlockLevels — the go copy
        // MUST match value-for-value; go and C# cannot share a literal, so the two copies are kept
        // in sync by this reciprocal comment.
        private static readonly int[] FleetSlotUnlockLevels = { 5, 10, 15, 20, 25, 30, 35, 40, 45 };

        private readonly LocalBackend backend;
        private readonly ILocalFleetDatabase db;
        private readonly NetworkEventBus eventBus;
        private readonly IWorldTilemapProvider tilemapProvider;
        private readonly IGameClock clock;

        // The SHARED crew model + crews DB (the cross-domain mutation pattern —
        // fleet/assignCrew writes ONLY crews rows; see LocalFacilityBackend.AssignCrew).
        private readonly LocalCrewModel crewModel;
        private readonly ILocalCrewDatabase crewDb;

        // The single sanctioned derived-view helper (the go RebuildDerivedAssignments
        // mirror): force-loads the crew model if needed and refills every facility/ship
        // derived assignment field — run before every assignment-showing emission.
        private readonly LocalAssignmentRebuilder rebuilder;

        // CMS — Ship.MaxAssignableCrew cap + crew_assign_type partition checks.
        private readonly ICmsProvider cms;

        // The localbackend wfleet mirror — the shared thin fleet-domain logic (the go world/wfleet
        // twin): FirstFleet resolution, the dock gates, RoughPortDistance, and the ship-roster
        // derive. A DI singleton over the SAME shared LocalFleetModel this backend loads, so
        // FirstFleet/dock verdicts read the very Secure* state the loader fills. This backend
        // keeps its OWN movement math (Target/Arrive/Path — go keeps voyage math in route/genv,
        // NOT wfleet); it resolves the FirstFleet through the world for go grep-fidelity.
        private readonly LocalFleetWorld fleetWorld;

        // The SHARED in-memory shipyard model (the LocalShipyardBackend authority's model, a DI
        // singleton). Read-only here: LocalFleetBackend is the SOLE publisher of shipyard state —
        // there is NO shipyard status event on the go wire; shipyard rides FFleetStatus.Shipyard.
        // LocalShipyardBackend (Order 3, BEFORE this backend's Order 4) STAMPS this model in its
        // publish-nothing loader half, so at fleet-emit time it is already loaded and this backend
        // composes FleetStatus.Shipyard from it — mirroring how it reads LocalCrewModel for ship
        // rosters. This backend NEVER mutates the shipyard model (only LocalShipyardBackend does).
        private readonly LocalShipyardModel shipyardModel;

        // The in-memory authoritative fleet model (the genv mirror; LOCALBACKEND.md §3/§4),
        // which ALSO owns the ship entries (ships ride the fleet domain — no standalone ship
        // model). A SHARED DI singleton (like LocalFacilityModel): this backend is its sole
        // loader/mutator, and LocalAssignmentRebuilder READS its ship rosters (clearing +
        // refilling ShipEntries). It MUST be the same instance the rebuilder is injected with —
        // the rebuilder fills the very ship rosters this backend's fleet/assignCrew validates
        // against and ToShipStatusDtos publishes; two instances would publish empty rosters and
        // reject every assignCrew. The 4 fleet positions are SecureInt and move_start is
        // SecureLong (the cheat-relevant numerics); the load stamps the active save id for the
        // mutation freshness guard (one stamp shared by the fleet and ship surfaces).
        private readonly LocalFleetModel model;

        // The SHARED Secure* item model (the LocalItemBackend loader's model, a DI singleton;
        // NOT new'd here). Read-only here: ChangeFleetAsync's fleet-slot-unlock gate derives the
        // user level from cumulative Exp = the Exp vault item's total amount (CmsEx.ExpItemNo /
        // UserLevelFromExp), read from this model — the localbackend analog of the go server's
        // witem.MeetsUserLevel(s.Store().Inven, lv). This backend never mutates the item model.
        private readonly LocalItemModel itemModel;

        // The SHARED in-memory track model (the LocalTrackBackend authority's model, a DI
        // singleton). Read-only here: ArriveAsync reads MainQuestNo to detect an MQ5/9
        // fast-travel leg and skip the too-early gate, mirroring the go server's
        // route/fleet.handleArrive (which reads s.Store().Track.MainQuest.Row.No). This
        // backend never mutates the track model — only the LocalTrackBackend does.
        private readonly LocalTrackModel trackModel;

        // Serializes the WHOLE of Target + Arrive (validate -> tx -> mutate -> publish) on
        // this instance, exactly like LocalFacilityBackend.mutationLock. Both mutations
        // validate against the in-memory model BEFORE their first await (the tx) and mutate
        // AFTER commit, so without this lock two overlapping calls (e.g. a rapid double-click
        // while the first awaits its tx) could both validate the same pre-mutation state and
        // both commit. Online the go server serializes every request per session; in localbackend
        // this lock plays that role. Path is a PURE READ (no model mutation, no persist), so
        // it does NOT take the lock — matching go handleFleetPath, which only reads.
        private readonly System.Threading.SemaphoreSlim mutationLock =
            new System.Threading.SemaphoreSlim(1, 1);

        public LocalFleetBackend(
            LocalBackend backend, ILocalFleetDatabase db, NetworkEventBus eventBus,
            IWorldTilemapProvider tilemapProvider, IGameClock clock,
            LocalFleetModel model, LocalTrackModel trackModel,
            LocalCrewModel crewModel, ILocalCrewDatabase crewDb,
            LocalAssignmentRebuilder rebuilder, ICmsProvider cms,
            LocalFleetWorld fleetWorld, LocalShipyardModel shipyardModel,
            LocalItemModel itemModel)
        {
            this.backend = backend;
            this.db = db;
            this.eventBus = eventBus;
            this.tilemapProvider = tilemapProvider;
            this.clock = clock;
            this.model = model;
            this.trackModel = trackModel;
            this.itemModel = itemModel;
            this.shipyardModel = shipyardModel;
            this.crewModel = crewModel;
            this.crewDb = crewDb;
            this.rebuilder = rebuilder;
            this.cms = cms;
            this.fleetWorld = fleetWorld;
        }

        public int Order => 4;

        // The single in-memory model, shared by the load (populates it) and the mutations
        // (validate/mutate it) on this same backend instance. Exposed internal for the
        // editor test runner to drive the load/mutate sequence through the public surface.
        internal LocalFleetModel Model => model;

        // The SHARED crew model — exposed public so RunBootDiSmoke can assert reference
        // equality between the DI-resolved LocalCrewModel singleton and the instance
        // injected here (the cheat-defense invariant: one model, two backends).
        public LocalCrewModel CrewModel => crewModel;

        // The SHARED shipyard model — exposed public so RunBootDiSmoke can assert reference
        // equality between the LocalShipyardBackend's authority model (which the Shipyard
        // loader/mutations populate) and the instance injected here (which this backend READS
        // to compose FleetStatus.Shipyard, F2). One model, two backends: if they diverged,
        // FleetStatus.Shipyard would publish a model the Shipyard loader never stamped.
        public LocalShipyardModel ShipyardModel => shipyardModel;

        // SERVER-PARITY: go/lobbyd/route/fleet/fleet.go#handleStatus — change both sides
        // (mirrors handleStatus's repairStuckPositionsIfNeeded on-load stuck-position snap+persist).
        public async UniTask LoadAndPublishAsync()
        {
            // Load the raw rows into the authoritative model (clear-then-replace), stamping
            // the active save id for the mutation freshness guard, then publish the WIRE
            // L2C status (ToWireDto = go toProtoFleet parity: moving fleets carry real
            // EtaArrivalUnixSec + WaypointCount, stationary fleets the all-zero short-circuit).
            // LoadAndPublishAsync only runs with an active save context (the post-login
            // orchestrator runs after a save is loaded). The published FleetStatus is
            // indistinguishable from a server response, so FleetStore AND every eta
            // consumer behave identically across modes.
            List<FleetRow> rows = await db.GetActiveSaveFleetRowsAsync();
            model.LoadFrom(rows, backend.ActiveSaveId);

            // The tilemap is needed for a mid-leg fleet's eta/waypoint derivation AND for the
            // on-load stuck-position repair below (probing EVERY fleet's stored pos for on-land).
            // go's handleStatus ALWAYS runs repairStuckPositionsIfNeeded, so localbackend loads the
            // tilemap whenever any fleet exists — the all-stationary login no longer skips it (the
            // deliberate ~300ms cost of save-integrity parity, Decision 1). A null provider result
            // (missing addressable) degrades to the unreachable shape inside ToWireDto + skips repair.
            WorldTilemapData tilemap = null;
            if (model.Entries.Count > 0)
            {
                tilemap = await tilemapProvider.GetAsync();
            }

            // On-load stuck-position repair — the localbackend mirror of go repairStuckPositionsIfNeeded
            // (route/fleet/fleet.go:120-167). Any fleet whose PERSISTED pos sits on land (CMS-seed
            // drift, a tilemap update across versions, a legacy migration) is snapped to the nearest
            // navigable sea tile within the repair radius and PERSISTED as stationary there
            // (pos == target == snapped, via SetFleetArriveAsync = go SetFleetStationary), so the
            // corruption self-heals once on load instead of leaving a fleet stuck on land until the
            // user retargets through it. Runs BEFORE the ship load + status build so the published
            // FleetStatus already reflects the repaired positions. A fleet that cannot be snapped (no
            // sea within radius) is left as-is (best effort, like go). ApplyArrive mutates only the
            // entry's fields (not the list), so iterating model.Entries here is safe.
            if (tilemap != null)
            {
                long repairUserId = backend.ActiveSaveId.Value.Value;
                long repairNowSec = clock.GetUnixSec();
                foreach (FleetModelEntry entry in model.Entries)
                {
                    int px = (int)entry.PosX;
                    int py = (int)entry.PosY;
                    if (!tilemap.IsLand(px, py))
                    {
                        continue;
                    }
                    if (!OceanPathfinder.TrySnapToNavigable(
                            new Vector2(px, py), tilemap, out Vector2 snapped,
                            OceanConstants.NavigableTileSnapSearchRadiusForRepair))
                    {
                        continue;
                    }
                    int snapX = Mathf.RoundToInt(snapped.x);
                    int snapY = Mathf.RoundToInt(snapped.y);
                    await db.SetFleetArriveAsync(repairUserId, entry.FleetIdx, snapX, snapY, repairNowSec);
                    model.ApplyArrive(entry, snapX, snapY, repairNowSec);
                }
            }

            // Ships ride the fleet status surface (the go fleet/status mirror): load the
            // ship rows into the SHARED fleet model's ship entries, then rebuild the derived
            // rosters — the rebuilder force-loads the crew model if needed, so assigned_crew_nos
            // is correct regardless of ILocalStatusLoader ordering. The crew loader now runs
            // FIRST (Order 1 < fleet 3), so at fleet-emit time the crew model is ALREADY loaded
            // by the sweep and this rebuild derives the ship-scoped rosters straight from it
            // (the rebuilder's force-load is a no-op here).
            List<ShipRow> shipRows = await db.GetActiveSaveShipRowsAsync();
            model.LoadShipsFrom(shipRows, backend.ActiveSaveId);
            await rebuilder.EnsureRebuiltAsync();

            // Shipyard rides the fleet-status surface (F2 single-publisher): read the SHARED
            // LocalShipyardModel (stamped by LocalShipyardBackend at Order 3, before this Order 4)
            // into FleetStatus.Shipyard — the localbackend mirror of the go handleStatus setting
            // out.Shipyard = ToProtoShipyard(...). ToWireDto gates building_start on
            // BuildingShipNo == 0 (F4). Same cross-domain read as LocalCrewModel for rosters.
            var status = new FleetStatus
            {
                Fleets = model.ToWireStatusDtos(tilemap, cms),
                Ships = model.ToShipStatusDtos(),
                Shipyard = shipyardModel.ToWireDto(),
            };
            eventBus.Publish<FleetStatus>(status);
        }

        // The localbackend Fleet-Target authority — a faithful mirror of go's fleet.go
        // handleTarget. The client sends only (targetX, targetY); the localbackend authority
        // derives the new leg's START itself (OCEAN_SYSTEM.md server-authoritative flow).
        // All read/validate/decide runs BEFORE the persist await, against the in-memory
        // Secure* model (NEVER FleetStore); the DB tx is the first persisting await; the
        // model mutation + BackupVerified + Publish run AFTER the tx commits, on the main
        // thread (UniTask resumes the continuation on the captured SyncContext — the
        // established LocalFacilityBackend pattern). On a tx throw the model is still
        // untouched (we mutate only after commit), so the reject leaves model == DB.
        //
        // Reject codes mirror go: fleet-not-found / target-on-land(-or-unreachable) ->
        // InvalidParam (handleTarget rejects both with CodeInvalidParam); stale/never-loaded
        // model / tx throw -> InvalidState (the localbackend freshness guard + the established
        // localbackend tx-throw reject; go's fleet==nil session-corruption case is also
        // CodeInvalidState).
        //
        // SERVER-PARITY: go/lobbyd/route/fleet/fleet.go#handleTarget — change both sides
        public async UniTask<NetworkResponse<FleetTarget>> TargetAsync(
            int targetPosX, int targetPosY,
            Action<FleetTarget> onSuccess = null,
            Action<Proto> onError = null)
        {
            await mutationLock.WaitAsync();
            try
            {
                // (1) Freshness guard (LOCALBACKEND.md G1): the model must have been loaded
                // for the currently active save. null = never loaded; a mismatch = a stale
                // model from a different save.
                if (model.LoadedForSaveId == null || model.LoadedForSaveId != backend.ActiveSaveId)
                {
                    return RejectTarget(EErrorCode.InvalidState, onError);
                }

                long userId = backend.ActiveSaveId.Value.Value;

                // (2) Resolve the SINGLE active fleet. The IFleetBackend.TargetAsync contract
                // carries no fleet id (single active fleet in localbackend), so target the first
                // loaded fleet — its FleetIdx is the natural key the DB write needs. No
                // fleet loaded = session corruption (status never ran) -> InvalidParam
                // (go handleTarget's MapByIdx miss is CodeInvalidParam). Resolved through the
                // wfleet world (FirstFleet) — a thin delegate to the same shared model entry.
                if (!fleetWorld.TryFirstFleet(out FleetModelEntry entry))
                {
                    return RejectTarget(EErrorCode.InvalidParam, onError);
                }

                // (3) Resolve the cleaned tilemap (the SAME one the Ocean scene paths
                // against — see class doc). This is an await, but it is read-only (no model
                // mutation yet) so the freshness/exists checks above stay valid.
                WorldTilemapData tilemap = await tilemapProvider.GetAsync();

                // The provider logs + returns null when the worldTilemap addressable is
                // missing (OceanSceneManager depends on that contract). Guard it here so a
                // missing asset rejects InvalidState cleanly instead of NRE'ing mid-mutation
                // on tilemap.IsLand below (the model is still untouched, so model == DB holds).
                if (tilemap == null)
                {
                    return RejectTarget(EErrorCode.InvalidState, onError);
                }

                // (4) Reachability + land gate — a SINGLE `IsLand(goal)` check on the cleaned
                // tilemap (≡ go's `IsLand || !IsReachableMainSea`, see class doc). Reject the
                // click on land or an unreachable pocket with InvalidParam (go handleTarget's
                // CodeInvalidParam, NOT the close-the-game CodeInvalidState). FindPath is NOT
                // used here — it is reserved for Path (waypoints) and Arrive (length +
                // self-repair).
                if (tilemap.IsLand(targetPosX, targetPosY))
                {
                    return RejectTarget(EErrorCode.InvalidParam, onError);
                }

                // (5) Derive the new leg's START = the fleet's CURRENT interpolated position
                // on the OLD leg (go handleTarget's ExpectedPosition(item, now)). Round each
                // component with Mathf.RoundToInt — bare truncation accumulates ~0.5
                // tile/retarget inward drift (go fleet.go:213).
                long nowSec = clock.GetUnixSec();
                Vector2 currentPos = model.CurrentInterpolatedPos(entry, tilemap, nowSec, cms);
                int startX = Mathf.RoundToInt(currentPos.x);
                int startY = Mathf.RoundToInt(currentPos.y);

                // (6) Persist (the FIRST persisting await) — DB-owned tx. move_start = now in
                // Unix SECONDS (see LocalFleetDatabase unit note; no *1e6). On a DB throw,
                // reject InvalidState — the model is still untouched (mutated only after the
                // await returns = after commit), so model == DB holds.
                try
                {
                    await db.SetFleetTargetAsync(
                        userId, entry.FleetIdx,
                        startX, startY, targetPosX, targetPosY, nowSec);
                }
                catch
                {
                    return RejectTarget(EErrorCode.InvalidState, onError);
                }

                // (7) After commit (main thread via the resumed SyncContext): mutate the
                // model (ApplyTarget also invalidates the leg path cache), refresh the
                // write-driven backup once per committed tx, build the WIRE DTO (the new
                // leg's eta + waypoint count, exactly like go handleTarget's
                // toProtoFleet(item) reply), publish the L2C FleetTarget so FleetStore
                // ingests it exactly like a server response, then fire onSuccess.
                model.ApplyTarget(entry, startX, startY, targetPosX, targetPosY, nowSec);
                await backend.BackupVerifiedAsync(backend.OpenedSteamId.Value);

                Fleet dto = model.ToWireDto(entry, tilemap, cms);
                var target = new FleetTarget { Fleet = dto };
                eventBus.Publish<FleetTarget>(target);
                onSuccess?.Invoke(target);

                return new NetworkResponse<FleetTarget> { IsSuccess = true, Data = target };
            }
            finally
            {
                mutationLock.Release();
            }
        }

        // The localbackend Fleet-Path authority — a faithful mirror of go's fleet.go
        // handleFleetPath. PURE READ: no lock, no persist, no model mutation. Returns the
        // server-authoritative waypoint list for the fleet's active leg, which FleetStore
        // overlays (OCEAN_SYSTEM.md /fleet/path overlay). The response is byte-shape
        // identical to the go server's (FleetPath { Path = FleetWaypoints { No, PathX, PathY }}).
        //
        // Reject codes mirror go: stale/never-loaded model -> InvalidState (go's fleet==nil
        // is CodeInvalidState); fleet-not-found -> InvalidParam (go's MapByIdx miss — a NOT
        // an empty success path). A stationary fleet (pos == target) returns SUCCESS with an
        // empty waypoint list (no leg to enumerate, go handleFleetPath's pos==target branch).
        //
        // SERVER-PARITY: go/lobbyd/route/fleet/fleet.go#handleFleetPath — change both sides
        // SERVER-PARITY (INTENTIONAL DIVERGENCE): the waypoint list comes from the client
        // OceanPathfinder.FindPath over the cleaned tilemap, NOT go's genv pathfinder (the class-header
        // OCEAN MATH REUSE divergence — the localbackend has no go-server-style pathfinder to port).
        public UniTask<NetworkResponse<FleetPath>> PathAsync(
            DefaultFleetNo fleetIdx,
            Action<FleetPath> onSuccess = null,
            Action<Proto> onError = null)
        {
            return PathAsyncImpl((int)fleetIdx, onSuccess, onError);
        }

        private async UniTask<NetworkResponse<FleetPath>> PathAsyncImpl(
            int fleetIdx, Action<FleetPath> onSuccess, Action<Proto> onError)
        {
            // Freshness guard (no lock — this is a read, and the guard only reads state).
            if (model.LoadedForSaveId == null || model.LoadedForSaveId != backend.ActiveSaveId)
            {
                return RejectPath(EErrorCode.InvalidState, onError);
            }

            // Look up the fleet by the requested index — NOT-found is a reject, never an
            // empty success path (the plan's explicit byte-shape requirement; go's MapByIdx
            // miss is CodeInvalidParam).
            if (!model.TryGetEntry(fleetIdx, out FleetModelEntry entry))
            {
                return RejectPath(EErrorCode.InvalidParam, onError);
            }

            WorldTilemapData tilemap = await tilemapProvider.GetAsync();

            // Missing worldTilemap addressable -> provider logs + returns null. Guard it so
            // the OceanPathfinder.FindPath(..., tilemap) below cannot NRE; reject InvalidState
            // (Path is a pure read, so there is no model state to leave consistent).
            if (tilemap == null)
            {
                return RejectPath(EErrorCode.InvalidState, onError);
            }

            int posX = (int)entry.PosX;
            int posY = (int)entry.PosY;
            int targetX = (int)entry.TargetPosX;
            int targetY = (int)entry.TargetPosY;

            var pathX = new List<int>();
            var pathY = new List<int>();

            // Stationary fleets never have a leg to enumerate (go handleFleetPath's
            // pos==target short-circuit) -> empty waypoints, success. A moving fleet runs the
            // client A* over the cleaned tilemap; a null/empty result (unreachable — should
            // not happen on the cleaned single-component map) also yields empty waypoints.
            if (posX != targetX || posY != targetY)
            {
                List<Vector2> waypoints = OceanPathfinder.FindPath(
                    new Vector2(posX, posY), new Vector2(targetX, targetY), tilemap);
                if (waypoints != null)
                {
                    foreach (Vector2 w in waypoints)
                    {
                        pathX.Add(Mathf.RoundToInt(w.x));
                        pathY.Add(Mathf.RoundToInt(w.y));
                    }
                }
            }

            var path = new FleetPath
            {
                Path = new FleetWaypoints
                {
                    No = (DefaultFleetNo)entry.FleetIdx,
                    PathX = pathX,
                    PathY = pathY,
                },
            };
            eventBus.Publish<FleetPath>(path);
            onSuccess?.Invoke(path);

            return new NetworkResponse<FleetPath> { IsSuccess = true, Data = path };
        }

        // The localbackend Fleet-Arrive authority — a faithful FULL-PARITY mirror of go's
        // fleet.go handleArrive. ArriveAsync carries no fleet id (single active fleet
        // in localbackend). All read/validate/decide runs BEFORE the persist await; the DB tx is the
        // first persisting await; the model mutation + BackupVerified + Publish run AFTER the
        // tx commits.
        //
        // Anti-hack parity (go handleArrive):
        //   - too-early gate: `elapsed*speed >= pathLen - max(2, 0.5*speed)` else reject
        //     ArriveTooEarly (Handle.None — recoverable, NOT close-the-game). pathLen is the
        //     FleetMovementResult.PathLength (there is no standalone OceanPathfinder length).
        //   - self-repair: if FindPath cannot route to the target, snap to the nearest
        //     navigable tile within the repair radius (TrySnapToNavigable) and arrive there; if the
        //     snap budget exhausts, reject PathUnreachable (Handle.None).
        //
        // Reject codes mirror go: fleet-not-found -> InvalidParam; too-early ->
        // ArriveTooEarly; unreachable-and-unsnappable -> PathUnreachable; stale/never-loaded
        // model / tx throw -> InvalidState.
        //
        // SERVER-PARITY: go/lobbyd/route/fleet/fleet.go#handleArrive — change both sides
        public async UniTask<NetworkResponse<FleetArrive>> ArriveAsync(
            Action<FleetArrive> onSuccess = null,
            Action<Proto> onError = null)
        {
            await mutationLock.WaitAsync();
            try
            {
                // (1) Freshness guard.
                if (model.LoadedForSaveId == null || model.LoadedForSaveId != backend.ActiveSaveId)
                {
                    return RejectArrive(EErrorCode.InvalidState, onError);
                }

                long userId = backend.ActiveSaveId.Value.Value;

                // (2) The single active fleet (no id in the contract) — resolved through the
                // wfleet world (FirstFleet), a thin delegate to the same shared model entry.
                if (!fleetWorld.TryFirstFleet(out FleetModelEntry entry))
                {
                    return RejectArrive(EErrorCode.InvalidParam, onError);
                }

                WorldTilemapData tilemap = await tilemapProvider.GetAsync();
                // Missing worldTilemap addressable -> provider logs + returns null. Guard it so
                // the OceanPathfinder.FindPath / FleetMovementCalculator below cannot NRE;
                // reject InvalidState before any model mutation (model == DB still holds).
                if (tilemap == null)
                {
                    return RejectArrive(EErrorCode.InvalidState, onError);
                }

                long nowSec = clock.GetUnixSec();

                int posX = (int)entry.PosX;
                int posY = (int)entry.PosY;
                int targetX = (int)entry.TargetPosX;
                int targetY = (int)entry.TargetPosY;
                // Per-fleet speed (avg member-ship Knot × FleetSpeedPerKnot) — the SAME value the
                // wire DTO carries, so the too-early gate below bounds arrival against the exact
                // speed the client sailed at. An empty fleet's 0 speed makes pathLen/tol degenerate,
                // but a shipless fleet never sails, so it never reaches this gate in practice.
                float speed = model.FleetSpeed(entry.FleetIdx, cms);

                // (3) Self-repair branch (go handleArrive's `path == nil`): if the client A*
                // cannot route from pos to target, snap the fleet's CURRENT position to the
                // nearest navigable sea tile within the repair radius and arrive STATIONARY there. If
                // the snap also fails, reject PathUnreachable (Handle.None).
                //
                // Snap from (posX, posY) — the fleet's CURRENT pos — mirroring go
                // (route/fleet/fleet.go TrySnapToNavigable with NavigableTileSnapSearchRadiusForRepair). The
                // arrival then persists pos == target == the snapped CURRENT pos (go
                // SetFleetStationary, which writes BOTH pos and target to the
                // snapped tile). Snapping the TARGET instead would teleport the fleet to its
                // unreachable destination; arriving at the snapped current pos with target left
                // at the old unreachable value would break the stationary invariant (pos==target)
                // and silently re-launch the fleet at the next session boundary (go's "C1"
                // divergence). CommitArriveAsync -> SetFleetArriveAsync writes target = pos, and
                // ApplyArrive sets the model's target = pos, so the snapped tile becomes both.
                List<Vector2> path = OceanPathfinder.FindPath(
                    new Vector2(posX, posY), new Vector2(targetX, targetY), tilemap);
                if (path == null)
                {
                    if (!OceanPathfinder.TrySnapToNavigable(
                            new Vector2(posX, posY), tilemap, out Vector2 snapped,
                            OceanConstants.NavigableTileSnapSearchRadiusForRepair))
                    {
                        return RejectArrive(EErrorCode.PathUnreachable, onError);
                    }

                    int snapX = Mathf.RoundToInt(snapped.x);
                    int snapY = Mathf.RoundToInt(snapped.y);
                    return await CommitArriveAsync(
                        userId, entry, snapX, snapY, nowSec, tilemap, onSuccess, onError);
                }

                // (4) Anti-hack too-early gate (go handleArrive): the distance the fleet
                // could have walked since move_start must be within tolerance of the full A*
                // path length. pathLen comes from FleetMovementResult.PathLength (Calculate
                // over the SAME leg). A stationary fleet (no move_start / pos==target) yields
                // pathLength 0, so the gate passes trivially (an already-arrived fleet may
                // ACK arrival). elapsed is clamped to >= 0.
                Fleet dto = model.ToDto(entry, cms);
                FleetMovementResult result = FleetMovementCalculator.Calculate(
                    dto, speed, tilemap, nowSec);
                float pathLen = result.PathLength;
                long moveStart = entry.MoveStartUnixSec.HasValue ? (long)entry.MoveStartUnixSec.Value : 0L;
                long elapsedSec = Math.Max(0L, nowSec - moveStart);
                float tol = Mathf.Max(2f, 0.5f * speed);

                // MQ5/9 fast-travel: while one of those tutorial quests is the active main
                // quest, the client sails the fleet at MainQuestNos.FastTravelFleetSpeed while this
                // backend keeps the eta math at the fleet's normal per-fleet speed — so the fleet
                // arrives sooner than the too-early gate would allow. SKIP the gate for these
                // quests, EXACTLY mirroring the go server's route/fleet.handleArrive (which
                // reads s.Store().Track.MainQuest.Row.No and skips on wtrack.IsFastTravelQuest).
                // Only this time check is skipped; the self-repair / path-resolution checks
                // above still bound the arrival to a reachable tile.
                //
                // AUTHORITY READ (deliberate — do NOT swap for the display Store): the active
                // MQ is read from the SHARED LocalTrackModel — the secure genv-mirror AUTHORITY
                // (the localbackend analog of the go server's s.Store().Track.MainQuest.Row.No),
                // NOT the client ITrackStore display cache that OceanSceneManager uses for the
                // cosmetic fleet SPEED. This gate is an anti-cheat decision, so it must read the
                // authority, never a display cache (CLIENT_RULE / STEAM_BUILD_MODE). MainQuestNo
                // is 0 for a lazy/rowless user, which IsFastTravelQuest treats as non-fast-travel.
                bool fastTravel = MainQuestNos.IsFastTravelQuest(trackModel.MainQuestNo);
                if (!fastTravel && elapsedSec * speed < pathLen - tol)
                {
                    return RejectArrive(EErrorCode.ArriveTooEarly, onError);
                }

                // (5) Arrive at the target (go handleArrive's normal branch: pos = target).
                return await CommitArriveAsync(
                    userId, entry, targetX, targetY, nowSec, tilemap, onSuccess, onError);
            }
            finally
            {
                mutationLock.Release();
            }
        }

        // Shared arrival commit for both the normal and self-repair branches of ArriveAsync:
        // persist (pos = arrival tile, move_start = now) in the DB-owned tx, then after
        // commit mutate the model, refresh the backup, and publish the L2C FleetArrive. On a
        // tx throw reject InvalidState (model still untouched). Called with the mutationLock
        // already held.
        private async UniTask<NetworkResponse<FleetArrive>> CommitArriveAsync(
            long userId, FleetModelEntry entry,
            int arriveX, int arriveY, long nowSec, WorldTilemapData tilemap,
            Action<FleetArrive> onSuccess, Action<Proto> onError)
        {
            try
            {
                await db.SetFleetArriveAsync(userId, entry.FleetIdx, arriveX, arriveY, nowSec);
            }
            catch
            {
                return RejectArrive(EErrorCode.InvalidState, onError);
            }

            model.ApplyArrive(entry, arriveX, arriveY, nowSec);
            await backend.BackupVerifiedAsync(backend.OpenedSteamId.Value);

            // The fleet is now stationary (pos == target), so the wire DTO takes the
            // all-zero short-circuit — including MoveStartUnixSec=0, exactly like go's arrive
            // reply (toProtoFleet on a just-arrived item). The tilemap is threaded only
            // for shape-consistency; the stationary branch never touches it.
            Fleet dto = model.ToWireDto(entry, tilemap, cms);
            var arrive = new FleetArrive { Fleet = dto };
            eventBus.Publish<FleetArrive>(arrive);
            onSuccess?.Invoke(arrive);

            return new NetworkResponse<FleetArrive> { IsSuccess = true, Data = arrive };
        }

        // Typed reject helpers — thin wrappers over the shared LocalReject.Create, one per
        // L2C payload (NetworkResponse is generic on the payload). LocalReject resolves the
        // code's Handle and publishes the Proto on the bus so ServerErrorService toasts it,
        // matching the online HandleError path. The Fleet-specific None-mapped codes
        // (ArriveTooEarly / PathUnreachable) publish nothing — their callers handle them
        // contextually via onError, same as online (localbackend Handle policy: see LocalReject).
        // The localbackend Fleet-AssignCrew authority — a faithful mirror of go's fleet.go
        // handleAssignCrew. crewNos is the ship's NEW FULL ROSTER, order preserved:
        // crew_nos[i] is written with ship_cabin_idx = i+1 (cabins are 1-BASED; cabin 1 =
        // the CAPTAIN's cabin). Declarative last-write-wins: roster members absent from
        // the list reset to (0,0); crews currently on ANOTHER ship are pulled off it
        // automatically (the CrewAssignType partition — a ship crew only ever sits on
        // ships); an empty list clears the whole roster. The whole change-set commits in
        // ONE tx (crewDb.UpdateAssignmentsAsync — the go SaveCrewAssignments single-batch
        // mirror; assignCrew touches ONLY crews rows).
        //
        // The roster validate + change-set build (dup / capacity / member type +
        // last-write-wins diff) is shared with ChangeFleetAsync via BuildRosterChanges — the
        // localbackend mirror of go's extracted buildRosterChanges. Order mirrors go
        // handleAssignCrew exactly (freshness → force-load → ship lookup → buildRosterChanges),
        // so the dup/capacity/member rejects are evaluated AFTER the ship is resolved (a
        // deliberate reorder from the pre-extraction inline form, for go parity + one code path).
        //
        // Reject codes: malformed roster / ship-not-found → InvalidParam. Freshness / tx-throw
        // → InvalidState (the established localbackend convention).
        //
        // NOTE — assignCrew stays the UNGUARDED crew backdoor (no fleet_idx / slot-lock check).
        // ALL client fleet-ship roster edits route through ChangeFleetAsync, which owns the
        // "fleet_idx>=1 ⇒ >=1 crew" + slot-unlock invariants; this method only ever mutates the
        // roster, never a ship's fleet_idx (go handleAssignCrew parity).
        //
        // SERVER-PARITY: go/lobbyd/route/fleet/fleet.go#handleAssignCrew — change both sides
        public async UniTask<NetworkResponse<FleetAssignCrew>> AssignCrewAsync(
            ShipId shipId, List<CrewNo> crewNos,
            Action<FleetAssignCrew> onSuccess = null,
            Action<Proto> onError = null)
        {
            await mutationLock.WaitAsync();
            try
            {
                // (1) Freshness guard (LOCALBACKEND.md G1) on the fleet model (which owns the
                // ship entries — ships ride the fleet domain); a never-loaded/stale model
                // rejects like the other mutations. The fleet and ship surfaces share one
                // LoadedForSaveId stamp.
                if (model.LoadedForSaveId == null ||
                    model.LoadedForSaveId != backend.ActiveSaveId)
                {
                    return RejectAssign(EErrorCode.InvalidState, onError);
                }

                long userId = backend.ActiveSaveId.Value.Value;

                // (2) Force-load the crew model + bring every derived roster current — the
                // change-set diffs against the target's CURRENT roster. The await before
                // the remaining validations is safe under mutationLock (the TargetAsync
                // tilemap-await precedent).
                await rebuilder.EnsureRebuiltAsync();

                // (3) Ship exists — not-found rejects InvalidParam (go MapById miss).
                if (!model.TryGetShipEntry((ulong)shipId, out ShipModelEntry target))
                {
                    return RejectAssign(EErrorCode.InvalidParam, onError);
                }

                // (4) Roster validation (dup / capacity / member type) + change-set build,
                // shared with ChangeFleetAsync (the go buildRosterChanges mirror). ok=false =
                // a malformed roster → InvalidParam (the same schema-level reject the inline
                // checks produced before the extraction).
                if (!BuildRosterChanges(
                        target, crewNos,
                        out List<CrewAssignChange> changes,
                        out List<ShipModelEntry> affectedShips,
                        out List<CrewModelEntry> affectedCrews))
                {
                    return RejectAssign(EErrorCode.InvalidParam, onError);
                }

                // (5) Persist — ONE tx for the whole change-set. On a DB throw, reject
                // InvalidState (models untouched — mutate-after-commit).
                try
                {
                    await crewDb.UpdateAssignmentsAsync(userId, changes);
                }
                catch
                {
                    return RejectAssign(EErrorCode.InvalidState, onError);
                }

                // (6) After commit: mirror the changes into the crew model, refresh every
                // derived roster through the single sanctioned helper (pure in-memory),
                // refresh the backup, publish the SAME L2C FleetAssignCrew an online
                // response carries (FleetStore upserts every ship; CrewStore every crew).
                foreach (CrewAssignChange change in changes)
                {
                    if (crewModel.TryGetEntry(change.CrewNo, out CrewModelEntry changed))
                    {
                        crewModel.ApplyAssignment(changed, change.AssignedId, change.ShipCabinIdx);
                    }
                }
                rebuilder.Rebuild();
                await backend.BackupVerifiedAsync(backend.OpenedSteamId.Value);

                var assign = new FleetAssignCrew
                {
                    Ships = new List<Ship>(affectedShips.Count),
                    Crews = new List<Crew>(affectedCrews.Count),
                };
                foreach (ShipModelEntry s in affectedShips)
                {
                    assign.Ships.Add(model.ToShipDto(s));
                }
                foreach (CrewModelEntry crewItem in affectedCrews)
                {
                    assign.Crews.Add(crewModel.ToDto(crewItem));
                }
                eventBus.Publish<FleetAssignCrew>(assign);
                onSuccess?.Invoke(assign);

                return new NetworkResponse<FleetAssignCrew> { IsSuccess = true, Data = assign };
            }
            finally
            {
                mutationLock.Release();
            }
        }

        // The localbackend Fleet-ChangeFleet authority — a faithful mirror of go's
        // change_fleet.go handleChangeFleet. Moves a ship between the DOCK (fleetIdx 0) and a
        // FLEET (fleetIdx>=1):
        //   - dock→fleet (fleetIdx>=1): requires crewNos.Count>=1 AND an unlocked target slot;
        //     assigns that roster AND sets the ship's fleet_idx.
        //   - fleet→dock (fleetIdx==0): clears the ship's roster (crewNos ignored) AND sets
        //     fleet_idx=0.
        //
        // ATOMICITY (the whole point of this endpoint): the ship's fleet_idx change AND the
        // crew-roster changes commit in ONE SQLite transaction (db.SaveChangeFleetAsync), so the
        // "fleet_idx>=1 ⇒ >=1 crew" invariant is NEVER half-applied — a crash between the two
        // writes can never leave a fleet-slotted ship with an empty roster (or vice versa). The
        // roster validate + diff is shared with AssignCrewAsync via BuildRosterChanges. The
        // response carries the moved ship + every affected crew (a crew pulled off ANOTHER ship
        // rides the crews[] array; the client re-derives that ship, so a single Ship suffices —
        // go handleChangeFleet's contract).
        //
        // INVARIANT — assignCrew stays the UNGUARDED crew backdoor (no fleet_idx / slot-lock
        // check), so ALL client fleet-ship roster edits MUST route through changeFleet to keep
        // the invariant intact (mirroring go handleChangeFleet's NOTE). The client also pre-guards
        // empty-crew / slot-lock / cross-ship steal, so reaching those rejects here means a
        // crafted request → InvalidParam (schema-level, matching AssignCrew's roster rejects).
        //
        // Reject codes mirror go (a specific reason per rejection): ship-not-found / empty-crew on
        // a join / locked-or-out-of-range slot / malformed roster → InvalidParam. Freshness
        // (stale/never-loaded fleet OR item model) / tx-throw → InvalidState (the localbackend-only
        // guards with no go analogue).
        //
        // SERVER-PARITY: go/lobbyd/route/fleet/change_fleet.go#handleChangeFleet — change both sides
        public async UniTask<NetworkResponse<FleetChangeFleet>> ChangeFleetAsync(
            DefaultFleetNo fleetIdx, int formationIdx, ShipId shipId, List<CrewNo> crewNos,
            Action<FleetChangeFleet> onSuccess = null,
            Action<Proto> onError = null)
        {
            await mutationLock.WaitAsync();
            try
            {
                // (1) Freshness guard on the fleet model (owns the ship entries).
                if (model.LoadedForSaveId == null ||
                    model.LoadedForSaveId != backend.ActiveSaveId)
                {
                    return RejectChangeFleet(EErrorCode.InvalidState, onError);
                }

                long userId = backend.ActiveSaveId.Value.Value;

                // (2) Force-load the crew model + bring every derived roster current — the
                // change-set diffs against the target's CURRENT roster.
                await rebuilder.EnsureRebuiltAsync();

                // (3) Ship exists — not-found rejects InvalidParam (go MapById miss).
                if (!model.TryGetShipEntry((ulong)shipId, out ShipModelEntry target))
                {
                    return RejectChangeFleet(EErrorCode.InvalidParam, onError);
                }

                int targetFleetIdx = (int)fleetIdx;

                // The in-fleet formation position the ship will occupy. Dock ships (fleet 0) always
                // sit at position 0 (the client-sent value is IGNORED for the dock); a fleet join
                // uses the client-sent slot index (validated below). Mirrors go handleChangeFleet's
                // `formationIdx := int32(0)` default that only the fleet branch overwrites.
                int resolvedFormationIdx = 0;

                // (4) Direction split (go handleChangeFleet). Joining a fleet uses the requested
                // roster and gates the target slot; moving to the dock clears the roster
                // (rosterNos = null → BuildRosterChanges unassigns the whole current roster) and
                // forces formation 0.
                List<CrewNo> rosterNos = crewNos;
                if (targetFleetIdx == 0)
                {
                    rosterNos = null;
                }
                else
                {
                    // dock→fleet: at least one crew is mandatory (the invariant).
                    if (crewNos == null || crewNos.Count == 0)
                    {
                        return RejectChangeFleet(EErrorCode.InvalidParam, onError);
                    }

                    // Item-model freshness guard: the slot-unlock gate reads the shared Secure*
                    // item model for the user level, so a stale/never-loaded model must reject
                    // rather than gate against another save's Exp. Mirrors ExpandTileAsync's guard.
                    if (itemModel.LoadedForSaveId == null ||
                        itemModel.LoadedForSaveId != backend.ActiveSaveId)
                    {
                        return RejectChangeFleet(EErrorCode.InvalidState, onError);
                    }

                    resolvedFormationIdx = formationIdx;

                    // Slot-lock (go handleChangeFleet): fleet_formation_idx IS the 1-based slot
                    // number (slot 1 = formation 1, matching the CMS DefaultShip seed). The target
                    // slot must be an UNLOCKED slot in range [1, FleetMaxSlots] AND <= the user's
                    // unlocked slot count. The client only ever offers the lowest empty unlocked
                    // slot; this covers a crafted/race request. A locked/out-of-range slot is a
                    // routine player-actionable rejection, so it uses the specific handle:toast
                    // FleetSlotLocked — NOT InvalidParam (handle:close), which would force-quit the
                    // online client on an ordinary compose. Mirrors the go handler's
                    // CodeFleetSlotLocked (this method's SERVER-PARITY anchor above). The client
                    // also guards this pre-flight (FleetPopupViewModel.TryGetComposeBlockKey).
                    if (resolvedFormationIdx < 1 || resolvedFormationIdx > FleetMaxSlots ||
                        resolvedFormationIdx > UnlockedFleetSlotCount())
                    {
                        return RejectChangeFleet(EErrorCode.FleetSlotLocked, onError);
                    }

                    // No two ships in the same fleet may share a formation slot (they would collide
                    // in the grid). Excludes the target itself so re-issuing the same fleet for a
                    // ship already in it does not self-collide. A crafted collision → InvalidParam
                    // (go handleChangeFleet's schema-level reject; the client never offers an
                    // occupied slot).
                    foreach (ShipModelEntry sh in model.ShipEntries)
                    {
                        if (sh.ShipId != target.ShipId && sh.FleetIdx == targetFleetIdx &&
                            sh.FleetFormationIdx == resolvedFormationIdx)
                        {
                            return RejectChangeFleet(EErrorCode.InvalidParam, onError);
                        }
                    }
                }

                // (5) Roster validate + change-set build (shared with AssignCrewAsync). The
                // affectedShips set is unused here — changeFleet's response carries only the
                // single moved Ship (the go contract); other ships re-derive from crews[].
                if (!BuildRosterChanges(
                        target, rosterNos,
                        out List<CrewAssignChange> changes,
                        out List<ShipModelEntry> _,
                        out List<CrewModelEntry> affectedCrews))
                {
                    return RejectChangeFleet(EErrorCode.InvalidParam, onError);
                }

                // (6) Persist the fleet move + roster changes in ONE tx (the atomicity guarantee).
                // On a DB throw, reject InvalidState (models untouched — mutate-after-commit).
                try
                {
                    await db.SaveChangeFleetAsync(
                        userId, target.ShipId, targetFleetIdx, resolvedFormationIdx, changes);
                }
                catch
                {
                    return RejectChangeFleet(EErrorCode.InvalidState, onError);
                }

                // (7) After commit: mirror crew changes into the crew model, set the ship's
                // fleet_idx, re-derive every roster (pure in-memory), refresh the backup, then
                // publish the SAME L2C FleetChangeFleet an online response carries (FleetStore
                // upserts the moved ship's fleet_idx + roster; CrewStore upserts every crew).
                foreach (CrewAssignChange change in changes)
                {
                    if (crewModel.TryGetEntry(change.CrewNo, out CrewModelEntry changed))
                    {
                        crewModel.ApplyAssignment(changed, change.AssignedId, change.ShipCabinIdx);
                    }
                }
                model.ApplyShipFleetPlacement(target, targetFleetIdx, resolvedFormationIdx);
                rebuilder.Rebuild();
                await backend.BackupVerifiedAsync(backend.OpenedSteamId.Value);

                var result = new FleetChangeFleet
                {
                    Ship = model.ToShipDto(target),
                    Crews = new List<Crew>(affectedCrews.Count),
                };
                foreach (CrewModelEntry crewItem in affectedCrews)
                {
                    result.Crews.Add(crewModel.ToDto(crewItem));
                }
                eventBus.Publish<FleetChangeFleet>(result);
                onSuccess?.Invoke(result);

                return new NetworkResponse<FleetChangeFleet> { IsSuccess = true, Data = result };
            }
            finally
            {
                mutationLock.Release();
            }
        }

        // The shared roster validate + change-set builder — the localbackend mirror of the go
        // server's buildRosterChanges (route/fleet/roster_change.go), extracted so BOTH
        // AssignCrewAsync and ChangeFleetAsync apply the SAME roster rules instead of duplicating
        // them. requestedCrewNos is `target`'s NEW FULL ROSTER, order preserved (crewNos[i] →
        // cabin i+1, 1-BASED; [0] = captain).
        //
        // PURE: no DB write, no model mutation — the caller persists (crewDb.UpdateAssignmentsAsync
        // or db.SaveChangeFleetAsync) and mirrors memory. A null/empty list is VALID: it clears
        // the whole roster (ChangeFleetAsync's fleet→dock direction uses it). Declarative
        // last-write-wins: old roster members absent from the list reset to (0,0); a crew on
        // ANOTHER ship is pulled off it (that ship joins affectedShips so its shrunken roster is
        // re-emitted by callers that publish it).
        //
        // Returns false on a malformed roster (duplicate crew_no, unknown crew, non-Ship assign
        // type, over cabin capacity) — the caller rejects InvalidParam. Requires the crew model +
        // derived rosters to already be current (the caller runs rebuilder.EnsureRebuiltAsync).
        private bool BuildRosterChanges(
            ShipModelEntry target, List<CrewNo> requestedCrewNos,
            out List<CrewAssignChange> changes,
            out List<ShipModelEntry> affectedShips,
            out List<CrewModelEntry> affectedCrews)
        {
            changes = new List<CrewAssignChange>();
            affectedShips = new List<ShipModelEntry> { target };
            affectedCrews = new List<CrewModelEntry>();

            // Duplicate crew_no in the roster is a malformed request (go checks before any store
            // access). A null list is treated as empty (clear).
            var requested = new List<int>(requestedCrewNos != null ? requestedCrewNos.Count : 0);
            var seen = new HashSet<int>();
            if (requestedCrewNos != null)
            {
                foreach (CrewNo no in requestedCrewNos)
                {
                    int value = (int)no;
                    if (!seen.Add(value))
                    {
                        return false;
                    }
                    requested.Add(value);
                }
            }

            // Roster size cap — cms.Ship[ship_no].MaxAssignableCrew. A ship_no absent from CMS
            // rejects like go's `!exists`.
            CmsShipRow shipRow = cms.GetShip((ShipNo)target.ShipNo);
            if (shipRow == null || requested.Count > shipRow.MaxAssignableCrew)
            {
                return false;
            }

            // Validate EVERY roster member before building any change (all-or-nothing): exists in
            // the user's crews + ship-assignable.
            foreach (int no in requested)
            {
                if (!crewModel.TryGetEntry(no, out _))
                {
                    return false;
                }
                CmsCrewRow crewRow = cms.GetCrew((CrewNo)no);
                if (crewRow == null || crewRow.CrewAssignType != ECrewAssignType.Ship)
                {
                    return false;
                }
            }

            // Old roster members absent from the new list → fully unassigned (0,0).
            if (target.AssignedCrewNos != null)
            {
                foreach (int oldNo in target.AssignedCrewNos)
                {
                    if (seen.Contains(oldNo))
                    {
                        continue;
                    }
                    changes.Add(new CrewAssignChange { CrewNo = oldNo });
                    if (crewModel.TryGetEntry(oldNo, out CrewModelEntry removed))
                    {
                        affectedCrews.Add(removed);
                    }
                }
            }

            // New roster: crew_nos[i] → cabin i+1 (1-BASED; [0] = captain). A crew arriving from
            // another ship pulls that ship into the affected set so its shrunken roster is
            // re-emitted.
            for (int i = 0; i < requested.Count; i++)
            {
                int no = requested[i];
                crewModel.TryGetEntry(no, out CrewModelEntry crewEntry);
                long oldShipId = crewEntry.AssignedId;
                if (oldShipId != 0 && oldShipId != target.ShipId &&
                    model.TryGetShipEntry((ulong)oldShipId, out ShipModelEntry otherShip) &&
                    !affectedShips.Contains(otherShip))
                {
                    affectedShips.Add(otherShip);
                }
                changes.Add(new CrewAssignChange
                {
                    CrewNo = no,
                    AssignedId = target.ShipId,
                    ShipCabinIdx = i + 1,
                });
                affectedCrews.Add(crewEntry);
            }

            return true;
        }

        // How many of a fleet's slots are open at the user's current level: slot 1 is always
        // open, plus one per FleetSlotUnlockLevels threshold met — the localbackend mirror of go
        // change_fleet.go unlockedFleetSlotCount. User level derives from cumulative Exp = the Exp
        // vault item's total amount (CmsEx.ExpItemNo / UserLevelFromExp), read from the shared
        // Secure* item model — the localbackend analog of go's witem.MeetsUserLevel(inven, lv).
        // When no Exp item is defined (CmsEx.ExpItemNo == 0) there is no Exp to gate on and every
        // threshold passes (go's cms.ExpItemNo.IsInvalid() skip), so all 10 slots are unlocked.
        private int UnlockedFleetSlotCount()
        {
            int expItemNo = CmsEx.ExpItemNo;
            int userLevel = int.MaxValue; // No Exp item → every threshold passes (go's skip).
            if (expItemNo != 0)
            {
                long totalExp = itemModel.OwnedAmount(expItemNo);
                userLevel = CmsEx.UserLevelFromExp(totalExp);
            }
            int count = 1;
            foreach (int lv in FleetSlotUnlockLevels)
            {
                if (userLevel >= lv)
                {
                    count++;
                }
            }
            return count;
        }

        private NetworkResponse<FleetAssignCrew> RejectAssign(
            EErrorCode code, Action<Proto> onError)
        {
            return LocalReject.Create<FleetAssignCrew>(eventBus, code, onError);
        }

        private NetworkResponse<FleetChangeFleet> RejectChangeFleet(EErrorCode code, Action<Proto> onError)
        {
            return LocalReject.Create<FleetChangeFleet>(eventBus, code, onError);
        }

        private NetworkResponse<FleetTarget> RejectTarget(EErrorCode code, Action<Proto> onError)
        {
            return LocalReject.Create<FleetTarget>(eventBus, code, onError);
        }

        private NetworkResponse<FleetPath> RejectPath(EErrorCode code, Action<Proto> onError)
        {
            return LocalReject.Create<FleetPath>(eventBus, code, onError);
        }

        private NetworkResponse<FleetArrive> RejectArrive(EErrorCode code, Action<Proto> onError)
        {
            return LocalReject.Create<FleetArrive>(eventBus, code, onError);
        }
    }
}
#endif
