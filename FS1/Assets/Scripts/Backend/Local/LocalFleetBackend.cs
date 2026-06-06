#if FS1_INCLUDE_LOCALBACKEND
using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Backend;
using FS1.Cms;
using FS1.Core.Ocean;
using FS1.Network;
using FS1.Network.Core;
using FS1.Network.Errors;
using FS1.Network.L2C;
using UnityEngine;

namespace FS1.Backend.Local
{
    // Fleet domain offline backend (the "API/business" half of the domain's two-class
    // split: LocalFleetDatabase = DB queries, this = API processing). This class is the
    // offline authority for the Fleet domain (LOCALBACKEND.md §4 Layer 3 / the go server's
    // route/fleet/fleet.go): it implements BOTH
    //   - ILocalStatusLoader (the LOAD half: assemble the L2C FleetStatus from the database
    //     and publish it) with Order => 3 (the Fleet slot, matching
    //     RemotePostLoginGameStateLoader's Item 0 -> Facility 1 -> Crew 2 -> Fleet 3 ->
    //     Mail 4 order), and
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
    // OFFLINE OCEAN MATH REUSE: the offline fleet path reuses the CLIENT'S OWN
    // OceanPathfinder / FleetMovementCalculator (relocated to FS1.Core.Ocean) over the SAME
    // cleaned tilemap the Ocean scene renders/paths against (IWorldTilemapProvider) — there
    // is no server-style pathfinder. The provider runs OceanReachability.MarkInlandWaterAsLand,
    // which collapses every inland-water pocket into land, so on the cleaned tilemap
    // `!IsLand(t)` is EXACTLY equivalent to go's reach.IsReachableMainSea(t): every remaining
    // sea tile IS the single main reachable component. That is why the Target reachability
    // gate is a single `tilemap.IsLand(goal)` check (NOT a FindPath — go does not call A* at
    // target time; a FindPath-null on a far-but-reachable goal is a budget/snap false-negative
    // that would wrongly reject a legal target).
    //
    // UNIT: the offline fleet path is Unix SECONDS end-to-end (move_start is seconds despite
    // the `move_start_us` column name; FleetMovementCalculator treats it as nowUnixSec). `now`
    // is read from IGameClock.GetUnixSec() so the elapsed-time math is server-aligned.
    public sealed class LocalFleetBackend : IFleetBackend, ILocalStatusLoader
    {
        private readonly LocalBackend backend;
        private readonly ILocalFleetDatabase db;
        private readonly NetworkEventBus eventBus;
        private readonly IWorldTilemapProvider tilemapProvider;
        private readonly IGameClock clock;

        // The in-memory authoritative fleet model (the genv mirror; LOCALBACKEND.md §3/§4).
        // Owned and `new`d here, NOT DI-registered: it is per-save state private to this
        // backend, and the backend is the only thing that loads/reads it. The 4 positions
        // are SecureInt and move_start is SecureLong (the cheat-relevant numerics); the load
        // stamps the active save id for the mutation freshness guard.
        private readonly LocalFleetModel model = new LocalFleetModel();

        // Serializes the WHOLE of Target + Arrive (validate -> tx -> mutate -> publish) on
        // this instance, exactly like LocalFacilityBackend.mutationLock. Both mutations
        // validate against the in-memory model BEFORE their first await (the tx) and mutate
        // AFTER commit, so without this lock two overlapping calls (e.g. a rapid double-click
        // while the first awaits its tx) could both validate the same pre-mutation state and
        // both commit. Online the go server serializes every request per session; offline
        // this lock plays that role. Path is a PURE READ (no model mutation, no persist), so
        // it does NOT take the lock — matching go handleFleetPath, which only reads.
        private readonly System.Threading.SemaphoreSlim mutationLock =
            new System.Threading.SemaphoreSlim(1, 1);

        public LocalFleetBackend(
            LocalBackend backend, ILocalFleetDatabase db, NetworkEventBus eventBus,
            IWorldTilemapProvider tilemapProvider, IGameClock clock)
        {
            this.backend = backend;
            this.db = db;
            this.eventBus = eventBus;
            this.tilemapProvider = tilemapProvider;
            this.clock = clock;
        }

        public int Order => 3;

        // The single in-memory model, shared by the load (populates it) and the mutations
        // (validate/mutate it) on this same backend instance. Exposed internal for the
        // editor test runner to drive the load/mutate sequence through the public surface.
        internal LocalFleetModel Model => model;

        public async UniTask LoadAndPublishAsync()
        {
            // Load the raw rows into the authoritative model (clear-then-replace), stamping
            // the active save id for the mutation freshness guard, then publish the WIRE
            // L2C status (ToWireDto = go toProtoFleet parity: moving fleets carry real
            // EtaArrivalUs + WaypointCount, stationary fleets the all-zero short-circuit).
            // LoadAndPublishAsync only runs with an active save context (the post-login
            // orchestrator runs after a save is loaded). The published FleetStatus is
            // indistinguishable from a server response, so FleetStore AND every eta
            // consumer behave identically across modes.
            List<FleetRow> rows = await db.GetActiveSaveFleetRowsAsync();
            model.LoadFrom(rows, backend.ActiveSaveId);

            // The tilemap is only needed for a mid-leg fleet's eta/waypoint derivation —
            // the common all-stationary save skips the await entirely (mirroring go's
            // stationary short-circuit) so login latency never pays the cold ~300ms
            // tilemap load for fleets that don't need it. A null provider result (missing
            // addressable) degrades to the unreachable shape inside ToWireDto.
            WorldTilemapData tilemap = null;
            if (model.HasMovingEntry())
            {
                tilemap = await tilemapProvider.GetAsync();
            }

            var status = new FleetStatus
            {
                Fleets = model.ToWireStatusDtos(tilemap),
            };
            eventBus.Publish<FleetStatus>(status);
        }

        // The offline Fleet-Target authority — a faithful mirror of go's fleet.go
        // handleTarget. The client sends only (targetX, targetY); the offline authority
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
        // model / tx throw -> InvalidState (the offline freshness guard + the established
        // offline tx-throw reject; go's fleet==nil session-corruption case is also
        // CodeInvalidState).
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
                // carries no fleet id (single active fleet offline), so target the first
                // loaded fleet — its FleetIdx is the natural key the DB write needs. No
                // fleet loaded = session corruption (status never ran) -> InvalidParam
                // (go handleTarget's MapByIdx miss is CodeInvalidParam).
                if (!model.TryGetFirstEntry(out FleetModelEntry entry))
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
                Vector2 currentPos = model.CurrentInterpolatedPos(entry, tilemap, nowSec);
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

                Fleet dto = model.ToWireDto(entry, tilemap);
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

        // The offline Fleet-Path authority — a faithful mirror of go's fleet.go
        // handleFleetPath. PURE READ: no lock, no persist, no model mutation. Returns the
        // server-authoritative waypoint list for the fleet's active leg, which FleetStore
        // overlays (OCEAN_SYSTEM.md /fleet/path overlay). The response is byte-shape
        // identical to the server's (FleetPath { Path = FleetWaypoints { No, PathX, PathY }}).
        //
        // Reject codes mirror go: stale/never-loaded model -> InvalidState (go's fleet==nil
        // is CodeInvalidState); fleet-not-found -> InvalidParam (go's MapByIdx miss — a NOT
        // an empty success path). A stationary fleet (pos == target) returns SUCCESS with an
        // empty waypoint list (no leg to enumerate, go handleFleetPath's pos==target branch).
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

        // The offline Fleet-Arrive authority — a faithful FULL-PARITY mirror of go's
        // fleet.go handleArrive. ArriveAsync carries no fleet id (single active fleet
        // offline). All read/validate/decide runs BEFORE the persist await; the DB tx is the
        // first persisting await; the model mutation + BackupVerified + Publish run AFTER the
        // tx commits.
        //
        // Anti-hack parity (go handleArrive):
        //   - too-early gate: `elapsed*speed >= pathLen - max(2, 0.5*speed)` else reject
        //     ArriveTooEarly (Handle.None — recoverable, NOT close-the-game). pathLen is the
        //     FleetMovementResult.PathLength (there is no standalone OceanPathfinder length).
        //   - self-repair: if FindPath cannot route to the target, snap to the nearest
        //     navigable tile within radius 50 (TrySnapToNavigable) and arrive there; if the
        //     snap budget exhausts, reject PathUnreachable (Handle.None).
        //
        // Reject codes mirror go: fleet-not-found -> InvalidParam; too-early ->
        // ArriveTooEarly; unreachable-and-unsnappable -> PathUnreachable; stale/never-loaded
        // model / tx throw -> InvalidState.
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

                // (2) The single active fleet (no id in the contract).
                if (!model.TryGetFirstEntry(out FleetModelEntry entry))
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
                float speed = OceanConstants.OceanFleetSpeed;

                // (3) Self-repair branch (go handleArrive's `path == nil`): if the client A*
                // cannot route from pos to target, snap the fleet's CURRENT position to the
                // nearest navigable sea tile within radius 50 and arrive STATIONARY there. If
                // the snap also fails, reject PathUnreachable (Handle.None).
                //
                // Snap from (posX, posY) — the fleet's CURRENT pos — mirroring go
                // (fleet.go:279 TrySnapToNavigable(item.PosX, item.PosY, 50, tilemap)). The
                // arrival then persists pos == target == the snapped CURRENT pos (go
                // SetFleetStationary at fleet.go:290, which writes BOTH pos and target to the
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
                            new Vector2(posX, posY), tilemap, out Vector2 snapped, 50))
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
                Fleet dto = model.ToDto(entry);
                FleetMovementResult result = FleetMovementCalculator.Calculate(
                    dto, speed, tilemap, nowSec);
                float pathLen = result.PathLength;
                long moveStart = entry.MoveStartUs.HasValue ? (long)entry.MoveStartUs.Value : 0L;
                long elapsedSec = Math.Max(0L, nowSec - moveStart);
                float tol = Mathf.Max(2f, 0.5f * speed);
                if (elapsedSec * speed < pathLen - tol)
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
            // all-zero short-circuit — including MoveStartUs=0, exactly like go's arrive
            // reply (toProtoFleet on a just-arrived item). The tilemap is threaded only
            // for shape-consistency; the stationary branch never touches it.
            Fleet dto = model.ToWireDto(entry, tilemap);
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
        // contextually via onError, same as online (offline Handle policy: see LocalReject).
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
