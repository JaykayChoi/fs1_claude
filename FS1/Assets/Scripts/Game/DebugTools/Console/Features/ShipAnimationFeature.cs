using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using FS1.Core.Assets;
using FS1.Network.Core;
using FS1.Game.World.Homestead;
using UnityObject = UnityEngine.Object;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
namespace FS1.Game.DebugTools.Console.Features
{
    /// <summary>
    /// Implements the <c>shipani</c> dock-ship cinematics — a dev test harness over the real
    /// <see cref="ShipApproachAnimator"/>. It resolves the dock's world positions (its own
    /// scene <c>Grid</c> lookup — a persistent singleton cannot inject the scene-scoped grid
    /// service), anchors an absolute time on the server-aligned sub-second clock, and ticks
    /// the animator each frame until the transition completes.
    ///
    /// Two cinematics share one run loop (<see cref="RunAsync"/>):
    ///   - arrival (<see cref="PlayAsync"/>): slides IN from +StartCellOffsetX to the dock and
    ///     ends docked. Passes hold=0 so it docks exactly at the window end (preserving the
    ///     original shipani-N timing).
    ///   - departure (<see cref="PlayDepartureAsync"/>): holds at the dock, then slides OUT to
    ///     −StartCellOffsetX (the opposite side) and ends empty. Passes a 1s hold to exercise
    ///     the real pre-exit settle.
    ///
    /// Because the anchor time is absolute (not frame-accumulated), backgrounding or pausing
    /// the editor mid-run resolves to the wall-clock-correct position/state — the same
    /// property the live binder relies on.
    /// </summary>
    public sealed class ShipAnimationFeature : IShipAnimationFeature, IConsoleSceneObserver
    {
        // CMS Facility "No" of the docked ship (Facility_Ship). The DefaultFacility row
        // hosting it is resolved at use by this FacilityNo — DefaultFacility row "No"s
        // are renumbered when CMS data is edited, so they must never be hardcoded
        // (mirrors HomesteadShipArrivalBinder.ShipFacilityNo).
        private const int ShipFacilityNo = 20;

        // Addressables address (= filename) of the moving-ship sprite. Already
        // auto-registered into the Art_Facility group; loaded via IAssetLoader.
        private const string MovingShipSpriteAddress = "Facility_Ship_2";

        // Pennant-wave Animator controller for the moving ship (same asset the live
        // binder uses). Distinct address — IAssetLoader's cache is keyed by address
        // alone, so a same-address controller would collide with the sprite load.
        private const string MovingShipControllerAddress = "Facility_Ship_2_Pennant";

        // Settle hold (seconds) for the departure cheat — exercises the real pre-exit hold.
        // Arrival passes 0 instead, so it still docks exactly at the window end (original
        // shipani timing); the asymmetry is intentional, not a bug.
        private const float DepartureHoldSeconds = 1f;

        private readonly IAssetLoader assetLoader;
        private readonly IGameClock clock;
        private readonly FS1.Cms.ICmsProvider cms;

        private bool isRunning;
        private bool departingRun;
        private ShipApproachAnimator animator;
        private SpriteRenderer dockRenderer;
        private HomesteadShipArrivalBinder suspendedBinder;
        private CancellationTokenSource cts;

        public ShipAnimationFeature(
            IAssetLoader assetLoader, IGameClock clock, FS1.Cms.ICmsProvider cms)
        {
            this.assetLoader = assetLoader;
            this.clock = clock;
            this.cms = cms;
        }

        public bool IsRunning => isRunning;

        public UniTask PlayAsync(float durationSeconds, Action<string> log)
        {
            return RunAsync(false, durationSeconds, log);
        }

        public UniTask PlayDepartureAsync(float durationSeconds, Action<string> log)
        {
            return RunAsync(true, durationSeconds, log);
        }

        // Shared run loop for both cinematics. depart=false slides IN to the dock and ends
        // docked; depart=true holds then slides OUT and ends empty. Resolves all scene refs up
        // front so it can fail cleanly before mutating anything, suspends the live binder for
        // the run, and restores state in finally.
        private async UniTask RunAsync(bool depart, float durationSeconds, Action<string> log)
        {
            if (isRunning)
            {
                log?.Invoke("shipani: already running.");
                return;
            }

            // Resolve scene objects up front so we can fail cleanly before mutating anything.
            FacilitySpawner spawner = UnityObject.FindAnyObjectByType<FacilitySpawner>();
            if (spawner == null)
            {
                log?.Invoke("shipani: FacilitySpawner not found (are you in HomesteadScene?).");
                return;
            }

            // Resolve the ship's DefaultFacility row by its stable FacilityNo (row "No"s
            // get renumbered by CMS edits, so they are never hardcoded).
            int shipDefaultNo = -1;
            foreach (FS1.Cms.CmsDefaultFacilityRow row in cms.GetAllDefaultFacilityRows())
            {
                if (row != null && row.FacilityNo == ShipFacilityNo)
                {
                    shipDefaultNo = row.No;
                    break;
                }
            }
            if (shipDefaultNo < 0)
            {
                log?.Invoke($"shipani: no DefaultFacility row with FacilityNo {ShipFacilityNo} (ship) in CMS.");
                return;
            }

            if (!spawner.TryGetDefaultFacilityObject(shipDefaultNo, out GameObject dockedShip)
                || dockedShip == null)
            {
                log?.Invoke($"shipani: DefaultFacility no {shipDefaultNo} (ship) is not spawned.");
                return;
            }

            SpriteRenderer dock = dockedShip.GetComponentInChildren<SpriteRenderer>();
            if (dock == null)
            {
                log?.Invoke("shipani: docked ship has no SpriteRenderer.");
                return;
            }

            // The at-sea end sits StartCellOffsetX tiles out on the dock's grid row (cellY
            // fixed), so the ship travels straight down one water lane, camera-independent.
            // Arrival slides IN from +offset; departure slides OUT to −offset (the opposite
            // side, flowing through the dock). The Grid keeps the iso math in one place
            // (CLIENT_RULE: no manual iso formulae); the singleton Feature does its own Grid
            // lookup rather than injecting the scene-scoped IGridCoordinateService.
            Grid grid = dockedShip.GetComponentInParent<Grid>();
            if (grid == null)
            {
                grid = UnityObject.FindAnyObjectByType<Grid>();
            }
            if (grid == null)
            {
                log?.Invoke("shipani: scene Grid not found.");
                return;
            }

            Vector3 destPos = dockedShip.transform.position;
            Vector3Int destCell = grid.WorldToCell(destPos);
            int offsetX = depart
                ? -ShipApproachAnimator.StartCellOffsetX
                : ShipApproachAnimator.StartCellOffsetX;
            Vector3Int atSeaCell = new Vector3Int(destCell.x + offsetX, destCell.y, destCell.z);
            Vector3 atSeaPos = grid.CellToWorld(atSeaCell);
            // Z-pin: grid.CellToWorld of an offset cell returns a grid-derived world-z, not the
            // dock's transform-z, so pin it or the moving ship renders off the dock's z-plane.
            atSeaPos.z = destPos.z;

            isRunning = true;
            departingRun = depart;
            cts = new CancellationTokenSource();
            CancellationToken ct = cts.Token;
            dockRenderer = dock;

            // Inverted dev gate: suspend the live arrival binder (if present) so we own the
            // dock ship for the test run; restore in cleanup. Null when the binder isn't in the
            // scene, keeping this cheat standalone.
            suspendedBinder = UnityObject.FindAnyObjectByType<HomesteadShipArrivalBinder>();
            if (suspendedBinder != null)
            {
                suspendedBinder.SuspendForDev(true);
            }

            try
            {
                // Load the moving-ship sprite before hiding anything, so a load failure leaves
                // the scene untouched.
                Sprite movingSprite =
                    await assetLoader.TryLoadCachedAsync<Sprite>(MovingShipSpriteAddress, ct);
                if (movingSprite == null)
                {
                    log?.Invoke($"shipani: sprite '{MovingShipSpriteAddress}' failed to load.");
                    return; // finally restores state
                }

                float window = Mathf.Max(0.01f, durationSeconds);
                // No-arg ctor + SetMovingSprite mirrors the live binder (the animator is
                // created before the async sprite load; EnsureMovingShip no-ops until set).
                animator = new ShipApproachAnimator();
                // Pennant-wave controller (optional, mirrors the live binder): set BEFORE
                // the sprite so the moving ship is created with its Animator already known.
                // Missing controller -> static (non-waving) ship, never an error.
                RuntimeAnimatorController movingController =
                    await assetLoader.TryLoadCachedAsync<RuntimeAnimatorController>(
                        MovingShipControllerAddress, ct);
                if (movingController != null)
                {
                    animator.SetMovingController(movingController);
                }
                animator.SetMovingSprite(movingSprite);

                if (depart)
                {
                    // Depart NOW: leg start = now; hold then slide out over `window`, end empty.
                    double departAt = clock.GetUnixSecondsPrecise();
                    log?.Invoke($"shipani: departing over {window:0.#}s...");
                    // Seed with a NON-terminal phase — departure's terminal IS Empty, so an
                    // Empty seed would skip the loop entirely.
                    ShipApproachAnimator.Phase phase = ShipApproachAnimator.Phase.Sliding;
                    while (phase != ShipApproachAnimator.Phase.Empty)
                    {
                        ct.ThrowIfCancellationRequested();
                        phase = animator.TickDeparture(
                            dockRenderer, destPos, atSeaPos,
                            clock.GetUnixSecondsPrecise(), departAt, window, DepartureHoldSeconds);
                        await UniTask.Yield(PlayerLoopTiming.Update, ct);
                    }
                    log?.Invoke("shipani: departed.");
                }
                else
                {
                    // Arrive `window` seconds from now; hold=0 so it docks exactly at the end.
                    double arrival = clock.GetUnixSecondsPrecise() + window;
                    log?.Invoke($"shipani: sailing in over {window:0.#}s...");
                    ShipApproachAnimator.Phase phase = ShipApproachAnimator.Phase.Sliding;
                    while (phase != ShipApproachAnimator.Phase.Docked)
                    {
                        ct.ThrowIfCancellationRequested();
                        phase = animator.TickArrival(
                            dockRenderer, atSeaPos, destPos,
                            clock.GetUnixSecondsPrecise(), arrival, window, 0f);
                        await UniTask.Yield(PlayerLoopTiming.Update, ct);
                    }
                    log?.Invoke("shipani: docked.");
                }
            }
            catch (OperationCanceledException)
            {
                // Cancelled by a scene change (OnActiveSceneChanged) or teardown.
                // Cleanup runs in finally.
            }
            finally
            {
                Cleanup();
            }
        }

        public void OnActiveSceneChanged(string fromSceneName, string toSceneName)
        {
            // The moving ship and the docked ship belonged to the unloaded scene and
            // Unity destroys them with it. Cancel the await loop so it unwinds, then drop
            // the (now fake-null) refs so the next run starts clean.
            cts?.Cancel();
            animator = null;
            dockRenderer = null;
            suspendedBinder = null;
            isRunning = false;
        }

        // Restores state after a run completes OR is cancelled mid-flight, then removes the
        // temp ship. An arrival run re-shows the docked ship; a departure run leaves the dock
        // EMPTY (forcing SetDocked there would flash the static ship for one frame before the
        // binder re-asserts empty). Fake-null safe (scene-change path).
        private void Cleanup()
        {
            if (animator != null)
            {
                if (departingRun)
                {
                    animator.SetEmpty(dockRenderer);
                }
                else
                {
                    animator.SetDocked(dockRenderer);
                }
                animator.Dispose();
            }
            animator = null;
            dockRenderer = null;
            departingRun = false;

            // Hand the dock ship back to the live binder, which re-asserts the real fleet
            // state next frame.
            if (suspendedBinder != null)
            {
                suspendedBinder.SuspendForDev(false);
            }
            suspendedBinder = null;

            if (cts != null)
            {
                cts.Dispose();
                cts = null;
            }
            isRunning = false;
        }
    }
}
#endif
