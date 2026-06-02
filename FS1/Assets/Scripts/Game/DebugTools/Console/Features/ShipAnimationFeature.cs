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
    /// Implements the <c>shipani</c> ship-arrival cinematic — a dev test harness over
    /// the real <see cref="ShipApproachAnimator"/>. It computes the dock's start/dest
    /// world positions (its own scene <c>Grid</c> lookup — a persistent singleton cannot
    /// inject the scene-scoped grid service), sets an arrival time of "now + duration" on
    /// the server-aligned sub-second clock, and ticks the animator each frame until docked.
    ///
    /// Because the arrival time is absolute (not frame-accumulated), backgrounding or
    /// pausing the editor mid-run resolves to the wall-clock-correct position/state — the
    /// same property the live binder relies on.
    /// </summary>
    public sealed class ShipAnimationFeature : IShipAnimationFeature, IConsoleSceneObserver
    {
        // CMS DefaultFacility row "No" of the docked ship (FacilityNo 20 =
        // Facility_Ship, grid 97,38). The adjacent pier is no 2.
        private const int ShipDefaultFacilityNo = 3;

        // Addressables address (= filename) of the moving-ship sprite. Already
        // auto-registered into the Art_Facility group; loaded via IAssetLoader.
        private const string MovingShipSpriteAddress = "Facility_Ship_2";

        private readonly IAssetLoader assetLoader;
        private readonly IGameClock clock;

        private bool isRunning;
        private ShipApproachAnimator animator;
        private SpriteRenderer dockRenderer;
        private HomesteadShipArrivalBinder suspendedBinder;
        private CancellationTokenSource cts;

        public ShipAnimationFeature(IAssetLoader assetLoader, IGameClock clock)
        {
            this.assetLoader = assetLoader;
            this.clock = clock;
        }

        public bool IsRunning => isRunning;

        public async UniTask PlayAsync(float durationSeconds, Action<string> log)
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

            if (!spawner.TryGetDefaultFacilityObject(ShipDefaultFacilityNo, out GameObject dockedShip)
                || dockedShip == null)
            {
                log?.Invoke($"shipani: DefaultFacility no {ShipDefaultFacilityNo} (ship) is not spawned.");
                return;
            }

            SpriteRenderer dock = dockedShip.GetComponentInChildren<SpriteRenderer>();
            if (dock == null)
            {
                log?.Invoke("shipani: docked ship has no SpriteRenderer.");
                return;
            }

            // Start = the SAME grid row as the dock (cellY fixed), StartCellOffsetX tiles
            // further out along +cellX, so the ship sails straight down one water lane
            // into the dock, camera-independent. The Grid keeps the iso math in one place
            // (CLIENT_RULE: no manual iso formulae). The singleton Feature does its own
            // Grid lookup rather than injecting the scene-scoped IGridCoordinateService.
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
            Vector3Int startCell = new Vector3Int(
                destCell.x + ShipApproachAnimator.StartCellOffsetX, destCell.y, destCell.z);
            Vector3 startPos = grid.CellToWorld(startCell);
            startPos.z = destPos.z;

            isRunning = true;
            cts = new CancellationTokenSource();
            CancellationToken ct = cts.Token;
            dockRenderer = dock;

            // Inverted dev gate (Finding 2): suspend the live arrival binder (if present)
            // so we own the dock ship for the test run; restore in cleanup. Null when the
            // binder isn't in the scene, keeping this cheat standalone.
            suspendedBinder = UnityObject.FindAnyObjectByType<HomesteadShipArrivalBinder>();
            if (suspendedBinder != null)
            {
                suspendedBinder.SuspendForDev(true);
            }

            try
            {
                // Load the moving-ship sprite before hiding anything, so a load failure
                // leaves the scene untouched.
                Sprite movingSprite =
                    await assetLoader.TryLoadCachedAsync<Sprite>(MovingShipSpriteAddress, ct);
                if (movingSprite == null)
                {
                    log?.Invoke($"shipani: sprite '{MovingShipSpriteAddress}' failed to load.");
                    return; // finally restores state
                }

                float window = Mathf.Max(0.01f, durationSeconds);
                // Absolute-time window: arrive `window` seconds from now on the
                // server-aligned sub-second clock.
                double arrival = clock.GetUnixSecondsPrecise() + window;

                // ShipApproachAnimator takes the moving sprite via SetMovingSprite,
                // mirroring the live binder which creates the animator before its async
                // sprite load. EnsureMovingShip no-ops until the sprite is set, so the
                // approach is driven only after this assignment.
                animator = new ShipApproachAnimator();
                animator.SetMovingSprite(movingSprite);
                log?.Invoke($"shipani: sailing in over {window:0.#}s...");

                ShipApproachAnimator.Phase phase = ShipApproachAnimator.Phase.Approaching;
                while (phase != ShipApproachAnimator.Phase.Docked)
                {
                    ct.ThrowIfCancellationRequested();
                    phase = animator.Tick(
                        dockRenderer, startPos, destPos,
                        clock.GetUnixSecondsPrecise(), arrival, window);
                    await UniTask.Yield(PlayerLoopTiming.Update, ct);
                }

                log?.Invoke("shipani: docked.");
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

        // Restores state after a run completes OR is cancelled mid-flight: re-shows the
        // docked ship and removes the temp ship. Fake-null safe (scene-change path).
        private void Cleanup()
        {
            if (animator != null)
            {
                animator.SetDocked(dockRenderer);
                animator.Dispose();
            }
            animator = null;
            dockRenderer = null;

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
