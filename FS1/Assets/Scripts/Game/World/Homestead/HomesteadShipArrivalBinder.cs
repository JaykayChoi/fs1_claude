using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using VContainer;
using FS1.Cms;
using FS1.Core.Assets;
using FS1.Core.Ocean;
using FS1.Game.World.Coords;
using FS1.Models;
using FS1.Models.Application;
using FS1.Network;
using FS1.Network.Core;

namespace FS1.Game.World.Homestead
{
    /// <summary>
    /// Scene Binder: reflects the player's primary fleet homecoming on the dock ship
    /// (DefaultFacility no 3 = Facility_Ship, homestead cell 97,38) using absolute
    /// server-aligned time, so the visual is correct across app background/pause —
    /// re-entering Homestead (or resuming) after the arrival time shows the docked
    /// state; resuming mid-approach snaps to the wall-clock-correct position.
    ///
    /// Per frame it maps (primary fleet state, now) to one of:
    ///   - fleet parked at Port 1 (home)                  -> docked (static ship shown)
    ///   - fleet parked away / pure transit               -> dock empty (ship at sea)
    ///   - moving toward Port 1, T-N &lt;= now &lt; T+H        -> arrival: slide-in + settle hold
    ///   - moving, just left Port 1 (origin near home, target away)
    ///                                                     -> departure: hold + slide-out
    ///   - after the window end (T+H arrival / D+H+N departure) -> docked / empty
    /// where Port 1 is the homestead settlement (정착지) on the Ocean map, T is the arrival
    /// time, D is the departure leg start (MoveStartUs), N = ShipArrivalSeconds (slide window),
    /// and H = ShipDockHoldSeconds (the symmetric settle hold bridging the moving↔static swap).
    /// Arrival T is resolved EVENT-DRIVEN (on FleetTargetUpdated / on init) and memoized per
    /// leg — never recomputed per frame — so Update stays cheap (no A*). Online T =
    /// fleet.EtaArrivalUs; offline (EtaArrivalUs==0) it is computed once from MoveStartUs +
    /// path length via the shared ocean math (needs the tilemap, async). Departure needs no T
    /// (no ETA/tilemap) — it is driven directly off MoveStartUs.
    ///
    /// Visual-only: it reads FleetStore + clock + config and writes the dock ship; it
    /// never mutates fleet state and never calls ArriveAsync (the fleet system owns
    /// finalization — "docked" is derived purely from now &gt;= T or pos==Port1).
    /// </summary>
    public sealed class HomesteadShipArrivalBinder : MonoBehaviour
    {
        // CMS Facility "No" of the dock ship (Facility_Ship). The DefaultFacility row is
        // resolved by THIS FacilityNo at Construct, not by a hardcoded DefaultFacility row
        // "No" — DefaultFacility rows are renumbered when CMS data is edited (the dock ship
        // moved row 3 → 2 in one such edit, starving the readiness gate for 15 s and failing
        // every login), while the FacilityNo is the stable identity of the ship facility.
        private const int ShipFacilityNo = 20;
        // CMS Port "No" of the homestead settlement (정착지) on the Ocean map.
        private const int HomesteadPortNo = 1;
        private const string MovingShipSpriteAddress = "Facility_Ship_2";
        // Pennant-wave Animator controller for the moving ship. Deliberately NOT named
        // "Facility_Ship_2": IAssetLoader's cached-handle table is keyed by address alone,
        // so a same-address controller would collide with the sprite load above.
        private const string MovingShipControllerAddress = "Facility_Ship_2_Pennant";

        // The fleet rests at / targets a navigable DOCK TILE a couple cells off the port
        // marker (Ocean FindPortDockTile), not Port 1's exact coords — e.g. (415,417) for
        // Port 1 at (415,415). So "home" is proximity to the port, not an exact match. 4
        // tiles (squared 16) covers the dock offset with margin; ports are far apart so it
        // never matches another port. Port 1 is mid-map, far from the X wrap seam, so plain
        // (non-wrapped) squared distance is correct here.
        private const int HomeRadiusSqTiles = 16;

        private IFleetStore fleetStore;
        private IGameClock clock;
        private IWorldTilemapProvider tilemapProvider;
        private IHomesteadShipArrivalConfig config;
        private IGridCoordinateService grid;
        private IAssetLoader assetLoader;
        private ISceneReadinessGate gate;

        private FacilitySpawner facilitySpawner;
        private ShipApproachAnimator animator;
        private SpriteRenderer dockRenderer;
        private Vector3 startWorldPos;
        private Vector3 destWorldPos;
        private Vector3 exitWorldPos;
        private bool positionsReady;
        private bool subscribed;
        private bool suspendedForDev;

        // SceneReadinessGate token for the dock-ship state. Registered in BeginReadiness (the
        // build-callback window) and released ONCE the dock is resolved and its situation-correct
        // at-rest state (docked / empty / online-arrival) has been applied — so a gated transition
        // keeps the cover up until the ship is in its correct visible state (no docked-ship pop-in
        // after reveal). The offline-arrival ETA (~300ms BFS) and the moving-ship sprite are NOT
        // gated: they drive the transient slide-in animation, not the at-rest state, so blocking
        // reveal on them would slow every entry for no visible benefit.
        private object shipToken;
        private bool readinessMarked;

        // DefaultFacility row "No" hosting the dock ship, resolved from CMS by ShipFacilityNo
        // in Construct. -1 = no DefaultFacility row spawns the ship; the binder then has no
        // dock to manage and releases its readiness token immediately (fail-safe: a missing
        // CMS row must degrade to "no dock ship", never to a 15 s gate timeout on every login).
        private int shipDefaultFacilityNo = -1;

        // True once the dock GO was found WITHOUT a usable SpriteRenderer (broken prefab /
        // visual setup) — the second deterministic-unrecoverable state besides the missing
        // CMS row. Update's fail-safe releases the readiness token and skips all ship work
        // for the rest of the scene. Set only in EnsureDockResolved.
        private bool dockVisualsBroken;

        // Homestead port (정착지) ocean-map coordinates, cached from CMS.
        private int homesteadPortX;
        private int homesteadPortY;
        private bool portKnown;

        // Memoized arrival time for the current homeward leg (server-aligned Unix sec).
        private double arrivalUnixSec;
        private bool hasArrival;

        [Inject]
        public void Construct(
            IFleetStore fleetStore,
            IGameClock clock,
            IWorldTilemapProvider tilemapProvider,
            IHomesteadShipArrivalConfig config,
            IGridCoordinateService grid,
            IAssetLoader assetLoader,
            ISceneReadinessGate gate,
            FacilitySpawner facilitySpawner)
        {
            this.fleetStore = fleetStore;
            this.clock = clock;
            this.tilemapProvider = tilemapProvider;
            this.config = config;
            this.grid = grid;
            this.assetLoader = assetLoader;
            this.gate = gate;
            this.facilitySpawner = facilitySpawner;

            // Create the animator now (plain object; the moving-ship sprite is loaded async
            // and assigned in InitAsync) so the static docked/empty dock states work from the
            // first Update without waiting on the Facility_Ship_2 load.
            animator = new ShipApproachAnimator();

            // Resolve which DefaultFacility row spawns the dock ship by its stable
            // FacilityNo (CMS is initialized at Bootstrap, so available here). Then
            // register it to spawn HIDDEN. Construct runs during the container build,
            // BEFORE the post-build FacilitySpawner.SpawnAll, so the facility is created
            // already-hidden — zero visible frames before the fleet is confirmed home
            // (otherwise it flashes visible on scene load when away).
            foreach (CmsDefaultFacilityRow row in CmsManager.GetAllDefaultFacilityRows())
            {
                if (row != null && row.FacilityNo == ShipFacilityNo)
                {
                    shipDefaultFacilityNo = row.No;
                    break;
                }
            }
            if (shipDefaultFacilityNo >= 0)
            {
                facilitySpawner.SetDefaultFacilityInitiallyHidden(shipDefaultFacilityNo);
            }
            else
            {
                Debug.LogWarning(
                    $"[HomesteadShipArrivalBinder] No DefaultFacility row with FacilityNo {ShipFacilityNo} (dock ship) — ship arrival visuals disabled.");
            }
        }

        // Registers the dock-ship readiness token in the gate's synchronous build-callback window
        // (called from HomesteadLifetimeScope.RegisterBuildCallback, after injection so `gate` is
        // non-null), alongside FacilitySpawner / PlayerController / HomesteadFenceBinder. The token
        // is released later in Update — once the dock is resolved and its at-rest state is applied
        // (MarkReadyOnce). Registering here, not in Start, keeps it inside the same synchronous
        // window as the other loaders so the gate cannot complete before the ship is accounted for.
        public void BeginReadiness()
        {
            shipToken = gate.RegisterPending("HomesteadShip");
        }

        private void Start()
        {
            InitAsync(this.GetCancellationTokenOnDestroy()).Forget();
        }

        private void Update()
        {
            if (suspendedForDev)
            {
                return;
            }
            // Fail-safes — release the readiness token immediately and do nothing else:
            //   - shipDefaultFacilityNo < 0: no DefaultFacility row spawns the ship (CMS
            //     lookup in Construct failed) — there is no dock to wait for or animate.
            //   - dockVisualsBroken: the dock GO spawned but is unusable (no
            //     SpriteRenderer, see EnsureDockResolved) — waiting cannot fix it.
            // Both degrade to "no ship visuals + warning"; a visual defect must never
            // escalate into a 15 s SceneReadinessGate timeout that blocks every login.
            if (shipDefaultFacilityNo < 0 || dockVisualsBroken)
            {
                MarkReadyOnce();
                return;
            }
            if (!EnsureDockResolved())
            {
                // Dock not spawned yet (FacilitySpawner.SpawnAll is async). It is registered to
                // spawn hidden, so nothing shows while we wait — and the readiness token stays
                // pending, so a gated transition keeps the cover up until the dock and its
                // correct at-rest state are ready.
                return;
            }

            ApplyShipState();

            // The dock is resolved and its situation-correct at-rest state was applied THIS frame
            // (above) — release the readiness token now, AFTER the state and before the MarkReady
            // that may synchronously drive the gated reveal, so the reveal shows the ship already
            // in its correct docked / empty state (no pop-in).
            MarkReadyOnce();
        }

        // Maps (primary fleet state, now) to the dock-ship visual for the current frame. See the
        // class summary for the full state table.
        private void ApplyShipState()
        {
            Fleet fleet = GetPrimaryFleet();
            if (fleet == null || !portKnown)
            {
                // No fleet data yet / port unknown — keep the dock ship HIDDEN until the
                // fleet is confirmed home. Defaulting to docked here flashed the ship
                // visible during scene-load and then vanished it once an away fleet
                // loaded (the fleet snapshot often arrives after the dock has spawned).
                animator.SetEmpty(dockRenderer);
                return;
            }

            bool stationary = fleet.PosX == fleet.TargetPosX && fleet.PosY == fleet.TargetPosY;
            if (stationary)
            {
                // Parked: docked iff parked at the home dock, else empty (away elsewhere).
                if (NearHome(fleet.PosX, fleet.PosY))
                {
                    animator.SetDocked(dockRenderer);
                }
                else
                {
                    animator.SetEmpty(dockRenderer);
                }
                return;
            }

            // Moving. Three sub-cases:
            //   1. Heading home AND T resolved -> arrival slide-in + settle hold.
            //   2. Just departed home (leg origin near the dock, target away) -> departure
            //      hold + slide-out. fleet.PosX/PosY is the LEG ORIGIN (the server sends
            //      leg-start since commit 8c6cf27), so NearHome(Pos) stays true for the whole
            //      outbound leg. The explicit !headingHome guard routes the heading-home-but-
            //      T-not-yet-resolved offline window to SetEmpty below, not to a spurious slide.
            //   3. Otherwise (pure transit, both ends away) -> dock empty.
            bool headingHome = NearHome(fleet.TargetPosX, fleet.TargetPosY);
            if (headingHome && hasArrival)
            {
                animator.TickArrival(
                    dockRenderer, startWorldPos, destWorldPos,
                    clock.GetUnixSecondsPrecise(), arrivalUnixSec,
                    config.ShipArrivalSeconds, config.ShipDockHoldSeconds);
                return;
            }
            if (!headingHome && NearHome(fleet.PosX, fleet.PosY))
            {
                // Departure is keyed purely on MoveStartUs (leg start, Unix sec) — no ETA or
                // tilemap needed. A stale row with MoveStartUs==0 makes the window [0, hold)
                // decades past, so TickDeparture returns Empty at once — visually identical to
                // transit, harmless.
                animator.TickDeparture(
                    dockRenderer, destWorldPos, exitWorldPos,
                    clock.GetUnixSecondsPrecise(), fleet.MoveStartUs.Value,
                    config.ShipArrivalSeconds, config.ShipDockHoldSeconds);
                return;
            }
            animator.SetEmpty(dockRenderer);
        }

        // Releases the readiness token exactly once, after the first frame the dock is resolved
        // and ApplyShipState has run — see the shipToken field for why the offline arrival ETA
        // and the moving-ship sprite are deliberately not waited on.
        private void MarkReadyOnce()
        {
            if (readinessMarked)
            {
                return;
            }
            readinessMarked = true;
            gate?.MarkReady(shipToken);
        }

        private void OnDestroy()
        {
            if (subscribed && fleetStore != null)
            {
                fleetStore.FleetTargetUpdated -= OnFleetDataChanged;
                fleetStore.Loaded -= OnFleetDataChanged;
            }
            animator?.Dispose();
            animator = null;
        }

        /// <summary>
        /// Dev hook (inverted gate, Finding 2): the dev-only shipani console cheat calls
        /// this to take over the dock ship while it runs, releasing it on completion.
        /// Keeping the suspend on the dev side means THIS binder has no dev-only
        /// dependency or <c>#if</c>. While suspended we drop our own moving ship so only
        /// the cheat's animation shows; on resume Update re-asserts the real fleet state.
        /// </summary>
        public void SuspendForDev(bool suspend)
        {
            suspendedForDev = suspend;
            if (suspend)
            {
                animator?.Dispose();
            }
        }

        private async UniTaskVoid InitAsync(CancellationToken ct)
        {
            try
            {
                // Cache the homestead port (정착지) ocean coords from CMS (initialized at
                // Bootstrap, so available here).
                CmsPortRow port = CmsManager.GetPort(HomesteadPortNo);
                if (port != null)
                {
                    homesteadPortX = port.PosX;
                    homesteadPortY = port.PosY;
                    portKnown = true;
                }
                else
                {
                    Debug.LogWarning(
                        $"[HomesteadShipArrivalBinder] CMS Port no {HomesteadPortNo} not found.");
                }

                // Subscribe + resolve T BEFORE loading the sprite. The docked/empty dock
                // states need only the fleet data (not the moving-ship sprite), so wiring
                // them up first means a slow or failed sprite load can neither delay nor
                // break them — only the approach animation waits on the sprite.
                //
                // Recompute T on BOTH FleetTargetUpdated (FleetTarget/FleetArrive replies)
                // AND Loaded (FleetStatus): the session-recovery/resume path re-pushes status
                // on the Loaded channel only, so FleetTargetUpdated alone would miss a fleet
                // mid-homeward-leg on resume. Both funnel into the same idempotent recompute.
                fleetStore.FleetTargetUpdated += OnFleetDataChanged;
                fleetStore.Loaded += OnFleetDataChanged;
                subscribed = true;
                RecomputeArrival();

                // Pre-warm the ocean tilemap so the first offline arrival doesn't pay the
                // one-time ~300ms BFS inside the approach window.
                tilemapProvider.GetAsync().Forget();

                // Load the moving-ship sprite and hand it to the already-created animator.
                // Only the approach animation uses it; docked/empty already work above.
                Sprite movingSprite =
                    await assetLoader.TryLoadCachedAsync<Sprite>(MovingShipSpriteAddress, ct);
                if (movingSprite == null)
                {
                    Debug.LogError(
                        $"[HomesteadShipArrivalBinder] sprite '{MovingShipSpriteAddress}' failed to load.");
                    return;
                }
                // Pennant-wave controller (optional). Set BEFORE the sprite: the animator
                // only creates the moving ship once the sprite is non-null, so ordering
                // this first means EnsureMovingShip always sees the controller — no
                // mid-slide late attach in the common path. A missing controller
                // degrades to a static (non-waving) moving ship, never an error.
                RuntimeAnimatorController movingController =
                    await assetLoader.TryLoadCachedAsync<RuntimeAnimatorController>(
                        MovingShipControllerAddress, ct);
                if (movingController != null)
                {
                    animator.SetMovingController(movingController);
                }
                animator.SetMovingSprite(movingSprite);
            }
            catch (OperationCanceledException)
            {
            }
        }

        // Resolves the dock SpriteRenderer + start/dest world positions once the facility
        // is spawned. FacilitySpawner.SpawnAll is async, so this can fail for the first
        // few frames after scene load (returns false -> Update no-ops that frame).
        private bool EnsureDockResolved()
        {
            if (positionsReady)
            {
                return dockRenderer != null;
            }
            if (facilitySpawner == null
                || !facilitySpawner.TryGetDefaultFacilityObject(shipDefaultFacilityNo, out GameObject dockGo)
                || dockGo == null)
            {
                return false;
            }
            SpriteRenderer sr = dockGo.GetComponentInChildren<SpriteRenderer>();
            if (sr == null)
            {
                // The dock GO spawned but carries no SpriteRenderer — a broken prefab /
                // visual setup. Unlike "not spawned yet" (the transient wait above), this
                // state is deterministic and unrecoverable: returning false every frame
                // would starve the readiness token into the 15 s gate timeout and block
                // every login. Surrender instead — same failure posture as the
                // missing-CMS-row branch: warn once, disable ship visuals, and let
                // Update's fail-safe release the token.
                Debug.LogWarning(
                    "[HomesteadShipArrivalBinder] dock spawned without a SpriteRenderer — ship arrival visuals disabled.");
                dockVisualsBroken = true;
                return false;
            }
            dockRenderer = sr;
            // Redundant safety net. FacilitySpawner already spawns this facility hidden —
            // Construct registered it via SetDefaultFacilityInitiallyHidden, so its renderer
            // is disabled at the spawn instant and never flashes visible. Re-assert hidden
            // here in case the dock is ever resolved through a path that did not honor that
            // registration. The per-frame fleet evaluation reveals it only when the fleet is
            // confirmed home, so there is no "visible then vanish" flash for an away fleet.
            dockRenderer.enabled = false;
            destWorldPos = dockGo.transform.position;
            // Start = same grid row (cellY fixed), +StartCellOffsetX along +cellX, mapped
            // to world via the scene grid service (the binder is scene-scoped, so it can
            // inject IGridCoordinateService directly — no manual iso math, CLIENT_RULE §9).
            Vector3Int destCell = grid.WorldToCell(destWorldPos);
            Vector3Int startCell = new Vector3Int(
                destCell.x + ShipApproachAnimator.StartCellOffsetX, destCell.y, destCell.z);
            startWorldPos = grid.CellToWorld(startCell);
            startWorldPos.z = destWorldPos.z;
            // Departure exit = the OPPOSITE side of the dock along the same grid row:
            // −StartCellOffsetX along +cellX. Arrival comes IN from +offset, departure slides
            // OUT to −offset, so the ship flows through the dock in one direction. Same z-pin
            // as the arrival start — grid.CellToWorld of an offset cell returns a grid-derived
            // world-z, not the facility's transform-z, so without this pin the departing ship
            // would render off the dock's z-plane (sort/occlusion break vs. the arrival ship).
            Vector3Int exitCell = new Vector3Int(
                destCell.x - ShipApproachAnimator.StartCellOffsetX, destCell.y, destCell.z);
            exitWorldPos = grid.CellToWorld(exitCell);
            exitWorldPos.z = destWorldPos.z;
            positionsReady = true;
            return true;
        }

        // True when ocean tile (x,y) is at/near the homestead settlement (Port 1 dock).
        private bool NearHome(int x, int y)
        {
            int dx = x - homesteadPortX;
            int dy = y - homesteadPortY;
            return dx * dx + dy * dy <= HomeRadiusSqTiles;
        }

        private Fleet GetPrimaryFleet()
        {
            // FleetStore.FirstFleetIdx is the fleet NO (not a list index). Match by No so a
            // future multi-fleet list cannot pick the wrong one.
            System.Collections.Generic.IReadOnlyList<Fleet> fleets = fleetStore.Fleets;
            for (int i = 0; i < fleets.Count; i++)
            {
                if (fleets[i].No.Value == FleetStore.FirstFleetIdx)
                {
                    return fleets[i];
                }
            }
            return null;
        }

        private void OnFleetDataChanged()
        {
            // Fires on FleetTargetUpdated (every single-fleet reply incl. FleetArrive — where
            // pos==target, EtaArrivalUs==0 -> classified as home -> clears arrival -> docks)
            // and on Loaded (FleetStatus). Recompute T from the latest fleet snapshot.
            RecomputeArrival();
        }

        // Resolve the homeward-leg arrival time T (server-aligned Unix sec) once per leg.
        private void RecomputeArrival()
        {
            hasArrival = false;
            if (!portKnown)
            {
                return;
            }
            Fleet fleet = GetPrimaryFleet();
            if (fleet == null)
            {
                return;
            }
            bool stationary = fleet.PosX == fleet.TargetPosX && fleet.PosY == fleet.TargetPosY;
            bool headingHome = !stationary && NearHome(fleet.TargetPosX, fleet.TargetPosY);
            if (!headingHome)
            {
                return;
            }

            long eta = fleet.EtaArrivalUs.Value;
            if (eta > 0)
            {
                // The authority reported an absolute arrival timestamp (both modes —
                // LocalFleetBackend emits go-parity etas).
                arrivalUnixSec = eta;
                hasArrival = true;
                return;
            }
            // No reported eta (rare in both modes: the authority's A* found no path, or a
            // legacy snapshot): compute via the tilemap (async, ~300ms cold).
            ComputeArrivalOfflineAsync(
                fleet.TargetPosX, fleet.TargetPosY, fleet.MoveStartUs.Value,
                this.GetCancellationTokenOnDestroy()).Forget();
        }

        private async UniTaskVoid ComputeArrivalOfflineAsync(
            int targetX, int targetY, long moveStartSec, CancellationToken ct)
        {
            WorldTilemapData tilemap = await tilemapProvider.GetAsync();
            // Bail if the binder was destroyed while awaiting the (cold) tilemap.
            if (ct.IsCancellationRequested || tilemap == null)
            {
                return;
            }
            // Bail if the leg changed while we awaited the (cold) tilemap — stale-leg guard.
            Fleet fleet = GetPrimaryFleet();
            if (fleet == null
                || fleet.TargetPosX != targetX || fleet.TargetPosY != targetY
                || fleet.MoveStartUs.Value != moveStartSec)
            {
                return;
            }
            FleetMovementResult result = FleetMovementCalculator.Calculate(
                fleet, OceanConstants.OceanFleetSpeed, tilemap, clock.GetUnixSec());
            if (result.PathLength <= 0f)
            {
                return;
            }
            // T = leg start + ceil(fullPathLength / speed) — matches the server's
            // EtaArrivalUs math, so online and offline agree.
            arrivalUnixSec = moveStartSec
                + Math.Ceiling(result.PathLength / OceanConstants.OceanFleetSpeed);
            hasArrival = true;
        }
    }
}
