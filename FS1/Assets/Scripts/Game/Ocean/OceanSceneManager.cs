using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Core.Assets;
using FS1.Core.Config;
using FS1.Factories;
using FS1.Game.Ocean.Rendering;
using FS1.Models;
using FS1.Models.Application;
using FS1.Network;
using FS1.Network.Clients;
using FS1.Network.Core;
using FS1.ViewModels.Ocean;
using UnityEngine;
using VContainer;

namespace FS1.Game.Ocean
{
    [DefaultExecutionOrder(-100)]
    public sealed class OceanSceneManager : MonoBehaviour
    {
        [Header("Scene References")]
        [SerializeField]
        private ShipController shipController;

        [SerializeField]
        private OceanCamera oceanCamera;

        [SerializeField]
        private ShaderRenderer shaderRenderer;

        [SerializeField]
        private PortMarkerManager portMarkerManager;

        [SerializeField]
        private ShipRenderer shipRenderer;

        private const string GameConfigAddress = "GameConfig";
        private const string WorldTilemapAddress = "worldTilemap";
        private const string WindsCurrentAddress = "windsCurrent";
        private const string WorldTilesetAddress = "worldTileset";
        private const string WorldShipsAddress = "worldShips";

        // Default A* snap radius used when a port has no override in CMS.
        private const int DefaultPortSnapRadius = 20;

        // Debug-only. Do not consume from production code.
        public WorldTilemapData TilemapData => tilemapData;
        public IReadOnlyList<CmsPortRow> Ports => cmsPorts;

        private IAssetLoader assetLoader;
        private ICmsProvider cmsProvider;
        private IPortNavigationService portNavigationService;
        private ICameraFollowService cameraFollowService;
        private IFleetStore fleetStore;
        private ILobbyClient lobby;
        // Server-time-aligned clock; replaces direct DateTimeOffset.UtcNow
        // when comparing against server-issued _us timestamps.
        private IGameClock gameClock;
        private PortPopupFactory portPopupFactory;
        private IOceanConfig config;
        private WorldTilemapData tilemapData;
        private OceanCollision collision;
        private IReadOnlyList<CmsPortRow> cmsPorts;
        private CmsPortRow pendingPort;
        private bool fleetSeeded;

        // Console-toggled (`unlockmove`). When false, world / port clicks do
        // nothing — production behaviour. When true, clicks emit a
        // ReqFleetTarget against the player's single fleet. DEVELOPMENT_BUILD
        // gating happens at the console layer; this flag itself is benign in
        // production because no UI exposes it.
        public bool IsManualMoveUnlocked { get; set; }

        [Inject]
        public void Construct(IAssetLoader assetLoader, ICmsProvider cmsProvider,
            IPortNavigationService portNavigationService,
            ICameraFollowService cameraFollowService,
            IFleetStore fleetStore, ILobbyClient lobby,
            IGameClock gameClock,
            PortPopupFactory portPopupFactory)
        {
            this.assetLoader = assetLoader;
            this.cmsProvider = cmsProvider;
            this.portNavigationService = portNavigationService;
            this.cameraFollowService = cameraFollowService;
            this.fleetStore = fleetStore;
            this.lobby = lobby;
            this.gameClock = gameClock;
            this.portPopupFactory = portPopupFactory;
        }

        private async UniTaskVoid Start()
        {
            CancellationToken ct = this.GetCancellationTokenOnDestroy();
            try
            {
                var (cfg, tilemapAsset, windsAsset, tileset, shipSprite) =
                    await UniTask.WhenAll(
                        assetLoader.LoadCachedAsync<GameConfig>(GameConfigAddress, ct),
                        assetLoader.LoadCachedAsync<TextAsset>(WorldTilemapAddress, ct),
                        assetLoader.LoadCachedAsync<TextAsset>(WindsCurrentAddress, ct),
                        assetLoader.LoadCachedAsync<Texture2D>(WorldTilesetAddress, ct),
                        assetLoader.LoadCachedAsync<Texture2D>(WorldShipsAddress, ct));

                config = cfg ?? throw new InvalidOperationException(
                    "[OceanSceneManager] GameConfig not found at Addressables address 'GameConfig'.");
                if (tilemapAsset == null)
                {
                    throw new InvalidOperationException("worldTilemap not found at Addressables address 'worldTilemap'.");
                }
                if (windsAsset == null)
                {
                    throw new InvalidOperationException("windsCurrent not found at Addressables address 'windsCurrent'.");
                }
                if (tileset == null)
                {
                    throw new InvalidOperationException("Tileset not found at Addressables address 'worldTileset'.");
                }
                if (shipSprite == null)
                {
                    throw new InvalidOperationException("Ship sprite not found at Addressables address 'worldShips'.");
                }

                cmsPorts = new List<CmsPortRow>(cmsProvider.GetAllPortRows());
                if (cmsPorts.Count == 0)
                {
                    Debug.LogWarning("[OceanSceneManager] CmsPortTable returned 0 rows. Port markers will be empty.");
                }

                // Fill inland water (disconnected from the ocean) with land bytes so
                // unreachable lakes render as land and A* never picks them as targets.
                byte[] cleanedBytes = OceanReachability.MarkInlandWaterAsLand(tilemapAsset.bytes);
                tilemapData = new WorldTilemapData(cleanedBytes);
                var windData = new WindCurrentData(windsAsset.bytes);
                collision = new OceanCollision(tilemapData);

                IShipSpeedStrategy speedStrategy = config.OceanSpeedMode == OceanSpeedMode.Fixed
                    ? (IShipSpeedStrategy)new FixedSpeedStrategy(config)
                    : new WindCurrentSystem(windData);

                // ShipController and OceanCamera need to be wired before the
                // renderer driver / port markers depend on them. Position is
                // a no-op (Update guards on `collision == null`) until
                // SeedFleet runs, so an arbitrary zero start is harmless —
                // the visible ship position arrives via SeedFleet → SetPosition.
                shipController.Init(Vector2.zero, collision, speedStrategy);
                oceanCamera.Init(shipController, config.MinZoom, config.MaxZoom);
                oceanCamera.OnWorldTileClicked += HandleWorldClick;

                shaderRenderer.Init(tilemapData, tileset);
                IWorldRenderer activeRenderer = shaderRenderer;

                var driver = GetComponent<WorldTilemapRendererDriver>()
                          ?? gameObject.AddComponent<WorldTilemapRendererDriver>();
                driver.Init(activeRenderer, oceanCamera);

                portMarkerManager.Init(oceanCamera, cmsPorts);
                portMarkerManager.PortClicked += HandlePortClicked;
                shipRenderer.Init(shipController, oceanCamera, shipSprite);
                shipController.PathCompleted += HandleShipArrived;
                portNavigationService.NavigateRequested += HandleNavigateRequested;
                cameraFollowService.RecenterFleetRequested += HandleRecenterFleetRequested;
                fleetStore.FleetTargetUpdated += HandleFleetTargetUpdated;

                // Seed the fleet now if FleetStore is already populated.
                // Otherwise wait for FleetStatus to arrive and replay once.
                if (fleetStore.Fleets.Count > 0)
                {
                    SeedFleet(fleetStore.Fleets[0]);
                }
                else
                {
                    fleetStore.Loaded += HandleFleetStoreLoaded;
                }
            }
            catch (OperationCanceledException)
            {
            }
        }

        private void SeedFleet(Fleet fleet)
        {
            ApplyFleetMovement(fleet, lockCameraToShip: true);
            fleetSeeded = true;
        }

        private void HandleFleetStoreLoaded()
        {
            // Only react once — subsequent FleetStatus refreshes go through
            // the FleetTargetUpdated path or are no-ops here.
            if (fleetSeeded || fleetStore.Fleets.Count == 0)
            {
                return;
            }
            SeedFleet(fleetStore.Fleets[0]);
            fleetStore.Loaded -= HandleFleetStoreLoaded;
        }

        private void HandleFleetTargetUpdated()
        {
            if (fleetStore.Fleets.Count == 0) return;
            // FleetTarget / FleetArrive responses must not re-snap the camera
            // to the ship — that would undo a user-initiated drag-off. Mid-
            // flight retarget and arrival ACK both flow through here.
            ApplyFleetMovement(fleetStore.Fleets[0], lockCameraToShip: false);
        }

        private void ApplyFleetMovement(Fleet fleet, bool lockCameraToShip)
        {
            // Server-anchored "now" so the elapsed-since-MoveStartUs math in
            // FleetMovementCalculator stays correct even if the local device
            // clock is wrong.
            long now = gameClock.GetUnixSec();
            FleetMovementResult r = FleetMovementCalculator.Calculate(
                fleet, config.OceanFixedSpeed, tilemapData, now);

            shipController.SetPosition(r.CurrentPos);

            // The calculator returns an empty array for stationary results,
            // which clears the active path on SetPath.
            List<Vector2> waypoints = r.RemainingWaypoints as List<Vector2>
                                   ?? new List<Vector2>(r.RemainingWaypoints);
            shipController.SetPath(waypoints);

            if (lockCameraToShip)
            {
                oceanCamera.ResetToShipFollow();
            }

            TryEmitArrivalAck(fleet, r);
        }

        private void TryEmitArrivalAck(Fleet fleet, FleetMovementResult r)
        {
            // Only ACK when the calculator reports an actual arrival (walked
            // the full path). Calculator returns IsMoving=false in three other
            // cases that must NOT ACK: stationary state (PosXY==TargetXY),
            // MoveStartUs<=0 fallback, and pathfinder failure. Without the
            // IsArrived guard, a path failure would let this ACK snap server
            // PosXY to TargetXY → response → ship teleports to target.
            if (!r.IsArrived) return;
            bool serverThinksMoving = fleet.PosX != fleet.TargetPosX || fleet.PosY != fleet.TargetPosY;
            if (!serverThinksMoving) return;

            lobby.ReqFleetArrive().Forget();
        }

        private void HandleWorldClick(Vector2 worldPos)
        {
            // Default behaviour: clicking the sea does not move the fleet.
            // The dev console toggle `unlockmove` flips this gate for manual
            // testing — clicks then translate into a server fleet/target call
            // and the L2C.FleetTarget response drives the actual movement
            // through the FleetStore → ApplyFleetMovement pipeline.
            if (!IsManualMoveUnlocked)
            {
                return;
            }

            Vector2 goal = worldPos;

            if (config.OceanOnlyCanMoveToPort)
            {
                if (cmsPorts == null || cmsPorts.Count == 0) return;
                goal = FindNearestPortPosition(worldPos);
            }

            int gx = Mathf.RoundToInt(goal.x);
            int gy = Mathf.RoundToInt(goal.y);
            if (gy < 0 || gy >= WorldTilemapData.Rows || tilemapData.IsLand(gx, gy))
            {
                goal = FindNearestSeaPosition(goal);
            }

            pendingPort = null;
            // Snap the ship's parked position onto a navigable tile FindPath
            // can expand from — defensive against a stale land position from
            // a prior broken row.
            Vector2 curPos = shipController.Position;
            if (OceanPathfinder.TrySnapToNavigable(curPos, tilemapData, out Vector2 snappedCur))
            {
                curPos = snappedCur;
            }
            int curX = Mathf.RoundToInt(curPos.x);
            int curY = Mathf.RoundToInt(curPos.y);
            int gX = Mathf.RoundToInt(goal.x);
            int gY = Mathf.RoundToInt(goal.y);
            lobby.ReqFleetTarget(curX, curY, gX, gY).Forget();
        }

        private void HandlePortClicked(CmsPortRow port, bool fromTray)
        {
            if (port == null) return;

            PortPopupButtonMode mode = PortPopupButtonMode.Disabled;
            int? etaSeconds = null;

            if (fleetStore.Fleets.Count > 0)
            {
                // Live visual position — NOT fleet.PosX/Y, which is the
                // server-recorded start of the current move and stays frozen
                // until /fleet/arrive. Using the stale value would teleport
                // the ship back to its previous origin on mid-flight retarget
                // and would mis-classify "ship is at this port" when the ship
                // is actually mid-leg.
                Vector2 fleetPos = GetCurrentFleetPos();

                // Wrap-aware Euclidean distance for Move/Enter threshold (2 tiles).
                float dx = OceanCoordConverter.GetWrapAround(fleetPos.x, port.PosX);
                float dy = port.PosY - fleetPos.y;
                float dist = Mathf.Sqrt(dx * dx + dy * dy);
                mode = dist <= 2.0f ? PortPopupButtonMode.Enter : PortPopupButtonMode.Move;

                // ETA is only meaningful for Move. Enter mode means "you are
                // here" — ETA = 0, and FindPath(p, p) returns an empty list
                // which PortEtaCalculator treats as failure (null), so calling
                // it would only produce the misleading "예상 항해 시간 -" label.
                if (mode == PortPopupButtonMode.Move)
                {
                    etaSeconds = PortEtaCalculator.Calculate(
                        fleetPos,
                        new Vector2(port.PosX, port.PosY),
                        tilemapData,
                        config.OceanFixedSpeed);
                }
            }

            // Stash port-entry context for HandleShipArrived.
            pendingPort = port;

            // Popup is the production path. IsManualMoveUnlocked no longer gates port
            // clicks — only HandleWorldClick still respects that dev toggle.
            // Pass the closure (not a snapshot) so MoveCommand reads the live
            // position at click time, not popup-open time.
            portPopupFactory.Open(port, etaSeconds, mode, GetCurrentFleetPos);
        }

        // Returns the ship's live visual position, snapped to the nearest
        // navigable sea tile. The snap is defensive — ShipController.Position
        // is normally already on sea, but a stale server row or a focus-resume
        // re-evaluation could leave it on land. Used by HandlePortClicked
        // both for the popup-open snapshot (distance/ETA) and as the closure
        // that PortPopupViewModel re-invokes at Move click time.
        private Vector2 GetCurrentFleetPos()
        {
            Vector2 p = shipController.Position;
            if (OceanPathfinder.TrySnapToNavigable(p, tilemapData, out Vector2 snapped))
            {
                p = snapped;
            }
            return p;
        }

        private void HandleShipArrived()
        {
            // The client visually finished the path. If the server still
            // records the fleet as moving, call /fleet/arrive so the server
            // snaps PosXY = TargetXY and stamps MoveStartTime — the
            // FleetArrive response then satisfies serverThinksMoving=false
            // on the next ApplyFleetMovement pass, terminating the ACK chain.
            //
            // Distance guard: /fleet/arrive unconditionally sets PosXY =
            // TargetXY. ACK only when the ship is actually close to that
            // target, so an off-path PathCompleted (e.g. ShipController quirk)
            // cannot teleport the ship to a tile it never reached.
            if (fleetStore.Fleets.Count > 0)
            {
                Fleet fleet = fleetStore.Fleets[0];
                bool serverThinksMoving = fleet.PosX != fleet.TargetPosX || fleet.PosY != fleet.TargetPosY;
                if (serverThinksMoving)
                {
                    Vector2 shipPos = shipController != null ? shipController.Position : Vector2.zero;
                    float dx = OceanCoordConverter.GetWrapAround(shipPos.x, fleet.TargetPosX);
                    float dy = shipPos.y - fleet.TargetPosY;
                    if (Mathf.Sqrt(dx * dx + dy * dy) <= 2f)
                    {
                        lobby.ReqFleetArrive().Forget();
                    }
                }
            }

            pendingPort = null;
        }

        private Vector2 FindNearestSeaPosition(Vector2 pos, int searchRadius = 15)
        {
            int x = Mathf.RoundToInt(pos.x);
            int y = Mathf.RoundToInt(pos.y);

            if (!collision.IsBlocked(new Vector2(x, y))) return pos;

            for (int r = 1; r <= searchRadius; r++)
            {
                for (int dy = -r; dy <= r; dy++)
                {
                    for (int dx = -r; dx <= r; dx++)
                    {
                        if (Mathf.Abs(dx) != r && Mathf.Abs(dy) != r) continue;
                        int nx = ((x + dx) % WorldTilemapData.Columns + WorldTilemapData.Columns)
                               % WorldTilemapData.Columns;
                        int ny = y + dy;
                        if (ny < 0 || ny >= WorldTilemapData.Rows) continue;
                        if (!collision.IsBlocked(new Vector2(nx, ny)))
                            return new Vector2(nx, ny);
                    }
                }
            }

            Debug.LogWarning($"[OceanSceneManager] No navigable tile found within {searchRadius} tiles of {pos}");
            return pos;
        }

        private Vector2 FindNearestPortPosition(Vector2 worldPos)
        {
            float bestDist = float.MaxValue;
            Vector2 best = worldPos;
            int halfCols = WorldTilemapData.Columns / 2;

            foreach (var port in cmsPorts)
            {
                float dx = worldPos.x - port.PosX;
                if (dx > halfCols) dx -= WorldTilemapData.Columns;
                else if (dx < -halfCols) dx += WorldTilemapData.Columns;
                float dy = worldPos.y - port.PosY;
                float dist = Mathf.Sqrt(dx * dx + dy * dy);
                if (dist < bestDist)
                {
                    bestDist = dist;
                    best = new Vector2(port.PosX, port.PosY);
                }
            }

            return best;
        }

        private void HandleNavigateRequested(CmsPortRow port)
        {
            if (port == null) return;
            oceanCamera.CenterPortAt(new Vector2(port.PosX, port.PosY), 0.92f);
            portMarkerManager.RaisePortClicked(port, fromTray: true);
        }

        private void HandleRecenterFleetRequested()
        {
            if (oceanCamera == null)
            {
                Debug.LogWarning("[Ocean] Recenter requested before OceanCamera was initialized.");
                return;
            }
            oceanCamera.ResetToShipFollow();
        }

        // Editor "Run In Background" is off (ProjectSettings.runInBackground=0)
        // so the game pauses on focus loss; on mobile the OS suspends the app
        // when backgrounded. Real time keeps advancing during the pause while
        // client time stalls, so on resume we must re-evaluate the fleet
        // against the new wall clock — otherwise the ship would render at the
        // stale pre-pause position. Treat resume like scene entry: snap to
        // calculator output and re-frame the camera on the ship (teleport is
        // intentional here per spec — fast-forward, not animation).
        //
        // Both Focus(true) and Pause(false) fire on Editor/Android resume; the
        // `wasPaused` latch ensures ApplyFleetMovement runs ONCE per pause
        // cycle. Without the debounce, the second apply would re-set ship
        // position after one frame of ShipController.Update had already
        // walked it forward — a visible micro-snap backwards.
        private bool wasPaused;

        private void OnApplicationFocus(bool hasFocus)
        {
            if (!hasFocus)
            {
                wasPaused = true;
            }
            else if (wasPaused)
            {
                wasPaused = false;
                ResumeFleetState();
            }
        }

        private void OnApplicationPause(bool pauseStatus)
        {
            if (pauseStatus)
            {
                wasPaused = true;
            }
            else if (wasPaused)
            {
                wasPaused = false;
                ResumeFleetState();
            }
        }

        private void ResumeFleetState()
        {
            // Skip while the scene has not completed its first SeedFleet pass —
            // the focus/pause callbacks fire during initial play-mode entry
            // before Start() finishes loading assets, and ApplyFleetMovement
            // would crash on null tilemapData.
            if (!fleetSeeded) return;
            if (fleetStore == null || fleetStore.Fleets.Count == 0) return;
            ApplyFleetMovement(fleetStore.Fleets[0], lockCameraToShip: true);
        }

        private void OnDestroy()
        {
            if (oceanCamera != null)
                oceanCamera.OnWorldTileClicked -= HandleWorldClick;
            if (portMarkerManager != null)
                portMarkerManager.PortClicked -= HandlePortClicked;
            if (shipController != null)
                shipController.PathCompleted -= HandleShipArrived;
            if (portNavigationService != null)
                portNavigationService.NavigateRequested -= HandleNavigateRequested;
            if (cameraFollowService != null)
                cameraFollowService.RecenterFleetRequested -= HandleRecenterFleetRequested;
            if (fleetStore != null)
            {
                fleetStore.FleetTargetUpdated -= HandleFleetTargetUpdated;
                fleetStore.Loaded -= HandleFleetStoreLoaded;
            }

            // PortPopupFactory caches a DontDestroyOnLoad view; without this,
            // a popup left open during a scene unload would survive into the
            // next scene with a VM whose getCurrentFleetPos closure captured
            // *this* (now-destroyed) OceanSceneManager's shipController.
            // Closing here disposes the VM and releases the closure.
            if (portPopupFactory != null)
                portPopupFactory.Close();
        }
    }
}
