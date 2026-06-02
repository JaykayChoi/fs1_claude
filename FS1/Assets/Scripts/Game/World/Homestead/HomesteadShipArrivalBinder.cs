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
    ///   - fleet at Port 1 (home)                         -> docked (static ship shown)
    ///   - fleet targeting != Port 1, or now &lt; T-N        -> dock empty (ship at sea)
    ///   - fleet targeting Port 1, T-N &lt;= now &lt; T          -> approach animation
    ///   - now &gt;= T                                       -> docked
    /// where Port 1 is the homestead settlement (정착지) on the Ocean map, and T is the
    /// arrival time. T is resolved EVENT-DRIVEN (on FleetTargetUpdated / on init) and
    /// memoized per leg — never recomputed per frame — so Update stays cheap (no A*).
    /// Online T = fleet.EtaArrivalUs; offline (EtaArrivalUs==0) it is computed once from
    /// MoveStartUs + path length via the shared ocean math (needs the tilemap, async).
    ///
    /// Visual-only: it reads FleetStore + clock + config and writes the dock ship; it
    /// never mutates fleet state and never calls ArriveAsync (the fleet system owns
    /// finalization — "docked" is derived purely from now &gt;= T or pos==Port1).
    /// </summary>
    public sealed class HomesteadShipArrivalBinder : MonoBehaviour
    {
        // CMS DefaultFacility row "No" of the dock ship.
        private const int ShipDefaultFacilityNo = 3;
        // CMS Port "No" of the homestead settlement (정착지) on the Ocean map.
        private const int HomesteadPortNo = 1;
        private const string MovingShipSpriteAddress = "Facility_Ship_2";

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

        private FacilitySpawner facilitySpawner;
        private ShipApproachAnimator animator;
        private SpriteRenderer dockRenderer;
        private Vector3 startWorldPos;
        private Vector3 destWorldPos;
        private bool positionsReady;
        private bool subscribed;
        private bool suspendedForDev;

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
            FacilitySpawner facilitySpawner)
        {
            this.fleetStore = fleetStore;
            this.clock = clock;
            this.tilemapProvider = tilemapProvider;
            this.config = config;
            this.grid = grid;
            this.assetLoader = assetLoader;
            this.facilitySpawner = facilitySpawner;
        }

        private void Start()
        {
            InitAsync(this.GetCancellationTokenOnDestroy()).Forget();
        }

        private void Update()
        {
            if (suspendedForDev || animator == null)
            {
                return;
            }
            if (!EnsureDockResolved())
            {
                // Dock not spawned yet (FacilitySpawner.SpawnAll is async). Leave whatever
                // the spawner set (the static docked ship) — avoids a startup flicker.
                return;
            }

            Fleet fleet = GetPrimaryFleet();
            if (fleet == null || !portKnown)
            {
                // No fleet data yet / port unknown — safe default: docked.
                animator.SetDocked(dockRenderer);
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

            // Moving: animate only when bound for home AND T is resolved; otherwise the ship
            // is at sea (heading elsewhere, or T not yet resolved offline) -> dock empty.
            if (!NearHome(fleet.TargetPosX, fleet.TargetPosY) || !hasArrival)
            {
                animator.SetEmpty(dockRenderer);
                return;
            }

            animator.Tick(
                dockRenderer, startWorldPos, destWorldPos,
                clock.GetUnixSecondsPrecise(), arrivalUnixSec, config.ShipArrivalSeconds);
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

                Sprite movingSprite =
                    await assetLoader.TryLoadCachedAsync<Sprite>(MovingShipSpriteAddress, ct);
                if (movingSprite == null)
                {
                    Debug.LogError(
                        $"[HomesteadShipArrivalBinder] sprite '{MovingShipSpriteAddress}' failed to load.");
                    return;
                }
                animator = new ShipApproachAnimator(movingSprite);

                // Recompute T whenever fleet data changes — via BOTH FleetTargetUpdated
                // (FleetTarget/FleetArrive replies) AND Loaded (FleetStatus). The
                // session-recovery / resume path re-pushes status on the Loaded channel ONLY
                // (FleetStore.HandleFleetStatus), so subscribing FleetTargetUpdated alone
                // would miss a fleet that is mid-homeward-leg on resume and never play the
                // approach. Both routes funnel into the same idempotent recompute.
                fleetStore.FleetTargetUpdated += OnFleetDataChanged;
                fleetStore.Loaded += OnFleetDataChanged;
                subscribed = true;
                RecomputeArrival();

                // Pre-warm the ocean tilemap so the first offline arrival doesn't pay the
                // one-time ~300ms BFS inside the approach window.
                tilemapProvider.GetAsync().Forget();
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
                || !facilitySpawner.TryGetDefaultFacilityObject(ShipDefaultFacilityNo, out GameObject dockGo)
                || dockGo == null)
            {
                return false;
            }
            SpriteRenderer sr = dockGo.GetComponentInChildren<SpriteRenderer>();
            if (sr == null)
            {
                return false;
            }
            dockRenderer = sr;
            destWorldPos = dockGo.transform.position;
            // Start = same grid row (cellY fixed), +StartCellOffsetX along +cellX, mapped
            // to world via the scene grid service (the binder is scene-scoped, so it can
            // inject IGridCoordinateService directly — no manual iso math, CLIENT_RULE §9).
            Vector3Int destCell = grid.WorldToCell(destWorldPos);
            Vector3Int startCell = new Vector3Int(
                destCell.x + ShipApproachAnimator.StartCellOffsetX, destCell.y, destCell.z);
            startWorldPos = grid.CellToWorld(startCell);
            startWorldPos.z = destWorldPos.z;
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
                // Online: server-authoritative absolute arrival timestamp.
                arrivalUnixSec = eta;
                hasArrival = true;
                return;
            }
            // Offline (EtaArrivalUs always 0): compute via the tilemap (async, ~300ms cold).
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
