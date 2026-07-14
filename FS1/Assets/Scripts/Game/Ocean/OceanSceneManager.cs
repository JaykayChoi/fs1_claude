using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Core.Assets;
using FS1.Core.Config;
using FS1.Core.Navigation;
using FS1.Factories;
using FS1.Core.Ocean;
using FS1.Game.Ocean.Rendering;
using FS1.Models;
using FS1.Models.Application;
using FS1.Network;
using FS1.Network.Clients;
using FS1.Backend;
using FS1.Network.Core;
using FS1.Network.Errors;
using FS1.ViewModels.Ocean;
using UnityEngine;
using UnityEngine.Localization.Settings;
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
        // WorldTilemapAddress removed — the tilemap is now loaded by IWorldTilemapProvider.
        private const string WindsCurrentAddress = "windsCurrent";
        private const string WorldTilesetAddress = "worldTileset";
        private const string WorldShipsAddress = "worldShips";

        // Debug-only. Do not consume from production code.
        public WorldTilemapData TilemapData => tilemapData;
        public IReadOnlyList<CmsPortRow> Ports => cmsPorts;

        private IAssetLoader assetLoader;
        private ICmsProvider cmsProvider;
        private IPortNavigationService portNavigationService;
        private ICameraFollowService cameraFollowService;
        private IFleetStore fleetStore;
        private IFleetBackend fleetBackend;
        // Read-only access to the active main quest, used to detect MQ5/9 fast-travel legs
        // in ApplyFleetMovement (the fleet then sails at MainQuestNos.FastTravelFleetSpeed).
        private ITrackStore trackStore;
        // Server-time-aligned clock; replaces direct DateTimeOffset.UtcNow
        // when comparing against server-issued _unix_sec timestamps.
        private IGameClock gameClock;
        private PortPopupFactory portPopupFactory;
        // Shared 귀항-style confirm popup (ungated singleton). Used for the homestead
        // (port No.1) selection, which opens no port popup and instead confirms before
        // sailing home — mirroring the Ocean HUD return-home button.
        private ConfirmPopupFactory confirmPopupFactory;
        private IGameSceneService gameScene;
        private IInputBoundaryService inputBoundary;
        // Shared singleton that lazily loads, cleans (MarkInlandWaterAsLand),
        // and caches the WorldTilemapData so both OceanSceneManager and
        // LocalFleetBackend (Phase 2) share a single tilemap instance.
        private IWorldTilemapProvider tilemapProvider;

        // Scene-readiness gate (ProjectLifetimeScope singleton, spans the transition
        // boundary). The pending token is registered SYNCHRONOUSLY in
        // OceanLifetimeScope's build callback (BeginReadiness) so it exists before the
        // coordinator awaits the gate; MarkReady fires once after the local-ready point.
        private ISceneReadinessGate gate;
        private object oceanToken;

        // Idempotence guard so MarkReady fires EXACTLY once even though the seed-decision
        // has two branches (fleet present vs zero-fleet). Decoupled from any fleet
        // existing — "ready" means "the scene is visually built and the seed decision is
        // made", NOT "a fleet exists" (the zero-fleet trap: pinning MarkReady inside
        // SeedFleet would hang the gate 15s on every fleet-less Ocean entry).
        private bool readinessMarked;
        private IOceanConfig config;
        private WorldTilemapData tilemapData;
        private OceanCollision collision;
        private IReadOnlyList<CmsPortRow> cmsPorts;
        private CmsPortRow pendingPort;
        private bool fleetSeeded;

        // Per-leg counter capping the arrival-rejection recovery loop in
        // HandleArriveError. The server can reject /fleet/arrive with
        // EErrorCode.ArriveTooEarly when its A* path is longer than the
        // client's local A* — we re-fetch the server-authoritative path
        // via /fleet/path and the ship animates the longer route, then
        // re-fires arrival. Capped at 3 attempts so a stuck fleet cannot
        // loop indefinitely. Resets on success and on every new leg via
        // HandleFleetTargetUpdated.
        private const int MaxArriveRejectAttempts = 3;
        private int arriveRejectCount;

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
            IFleetStore fleetStore, IFleetBackend fleetBackend,
            ITrackStore trackStore,
            IGameClock gameClock,
            PortPopupFactory portPopupFactory,
            ConfirmPopupFactory confirmPopupFactory,
            IGameSceneService gameScene,
            IInputBoundaryService inputBoundary,
            IWorldTilemapProvider tilemapProvider,
            ISceneReadinessGate gate)
        {
            this.assetLoader = assetLoader;
            this.cmsProvider = cmsProvider;
            this.portNavigationService = portNavigationService;
            this.cameraFollowService = cameraFollowService;
            this.fleetStore = fleetStore;
            this.fleetBackend = fleetBackend;
            this.trackStore = trackStore;
            this.gameClock = gameClock;
            this.portPopupFactory = portPopupFactory;
            this.confirmPopupFactory = confirmPopupFactory;
            this.gameScene = gameScene;
            this.inputBoundary = inputBoundary;
            this.tilemapProvider = tilemapProvider;
            this.gate = gate;
        }

        // Registers the Ocean readiness pending token. Called SYNCHRONOUSLY from
        // OceanLifetimeScope's build callback (after VContainer injection, so `gate` is
        // non-null) and BEFORE the coordinator awaits the gate. NOT called from Awake —
        // this manager is [DefaultExecutionOrder(-100)] so Awake runs before injection
        // (gate null → silent no-op gating → pop-in). See OceanLifetimeScope.
        public void BeginReadiness()
        {
            if (gate != null)
            {
                oceanToken = gate.RegisterPending("Ocean");
            }
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            else
            {
                // Fail LOUD in dev builds. A null gate here means injection ordering regressed —
                // BeginReadiness MUST run from OceanLifetimeScope's build callback (after VContainer
                // injection), NOT from Awake (this manager is [DefaultExecutionOrder(-100)], so Awake
                // runs before injection → null gate). With no token registered the gate has zero
                // Ocean pending, so the coordinator's WaitUntilReadyAsync completes immediately on an
                // empty gate → silent world/ship pop-in. Surface it instead of degrading silently.
                Debug.LogError(
                    "[OceanSceneManager] BeginReadiness: gate is null — Ocean readiness token NOT "
                    + "registered. Injection order regressed; reveal will not wait for Ocean (pop-in). "
                    + "BeginReadiness must be called from OceanLifetimeScope.RegisterBuildCallback.");
            }
#endif
        }

        private async UniTaskVoid Start()
        {
            CancellationToken ct = this.GetCancellationTokenOnDestroy();
            try
            {
                // Load the tilemap via the shared provider (handles Addressables load,
                // MarkInlandWaterAsLand cleaning, caching, and concurrent-first-load
                // serialization). The other assets are loaded in parallel alongside it.
                var (cfg, loadedTilemap, windsAsset, tileset, shipSprite) =
                    await UniTask.WhenAll(
                        assetLoader.LoadCachedAsync<GameConfig>(GameConfigAddress, ct),
                        tilemapProvider.GetAsync(),
                        assetLoader.LoadCachedAsync<TextAsset>(WindsCurrentAddress, ct),
                        assetLoader.LoadCachedAsync<Texture2D>(WorldTilesetAddress, ct),
                        assetLoader.LoadCachedAsync<Texture2D>(WorldShipsAddress, ct));

                config = cfg ?? throw new InvalidOperationException(
                    "[OceanSceneManager] GameConfig not found at Addressables address 'GameConfig'.");
                if (loadedTilemap == null)
                {
                    throw new InvalidOperationException("IWorldTilemapProvider returned null WorldTilemapData.");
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

                // The provider has already run MarkInlandWaterAsLand internally, producing
                // a cleaned WorldTilemapData byte-identical to the previous local clean.
                // OceanCollision is built here from the cleaned data (scene responsibility).
                tilemapData = loadedTilemap;
                collision = new OceanCollision(tilemapData);

                // ShipController and OceanCamera need to be wired before the
                // renderer driver / port markers depend on them. Position is
                // a no-op (Update guards on `collision == null`) until
                // SeedFleet runs, so an arbitrary zero start is harmless —
                // the visible ship position arrives via SeedFleet → SetPosition.
                // Initial speed is a cosmetic seed (no server counterpart — the authority
                // computes speed per-fleet and carries it on the wire DTO); ApplyFleetMovement
                // overrides it with the real `(float)fleet.Speed` on the first reply.
                shipController.Init(Vector2.zero, collision, FleetStore.OceanFleetSpeedDefault);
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
                portNavigationService.ReturnHomeRequested += HandleReturnHomeRequested;
                cameraFollowService.FleetFocusRequested += HandleFleetFocusRequested;
                fleetStore.FleetTargetUpdated += HandleFleetTargetUpdated;
                fleetStore.FleetPathReceived += HandleFleetPathReceived;

                // Seed the fleet now if FleetStore is already populated.
                // Otherwise wait for FleetStatus to arrive and replay once.
                Fleet firstFleet = fleetStore.FirstFleet;
                if (firstFleet != null)
                {
                    SeedFleet(firstFleet);
                }
                else
                {
                    fleetStore.Loaded += HandleFleetStoreLoaded;
                }

                // LOCAL-ready point reached: renderer/landmask built (shaderRenderer.Init),
                // port markers placed (portMarkerManager.Init), and the seed DECISION made
                // (both branches above). Mark the gate ready ONCE here — DECOUPLED from a
                // fleet existing, so the zero-fleet `else` branch ALSO marks ready and the
                // gate never hangs 15s on a fleet-less Ocean entry. NOT placed inside
                // SeedFleet (which runs only when Fleets.Count > 0). The deferred
                // HandleFleetStoreLoaded → SeedFleet path is a late-fleet POSITION update,
                // not the readiness trigger. Reveal does NOT wait on /fleet/path (AC6) —
                // CheckEtaDiffAndMaybeFallback runs post-reveal, unchanged.
                MarkReadyOnce();
            }
            catch (OperationCanceledException)
            {
                // Scene destroyed mid-load — silent, NO MarkReady (the transition was
                // cancelled; the gate is Reset() by the coordinator anyway).
                return;
            }
            catch (System.Exception ex)
            {
                // Hard asset/catalog throw (the InvalidOperationExceptions above) would
                // otherwise fault this UniTaskVoid unobserved. Route it through the gate instead so
                // the coordinator's pre-reveal catch fires (manual → toast+retry; automatic
                // → proceed-after-timeout) rather than the load silently hanging until the
                // 15s timeout.
                if (gate != null && oceanToken != null)
                {
                    gate.MarkFailed(oceanToken, ex);
                }
                return;
            }
        }

        // Fires gate.MarkReady exactly once for the Ocean pending token. Idempotent via
        // readinessMarked AND the gate's own double-MarkReady guard, so calling it from
        // either seed-decision branch (or twice) is safe.
        private void MarkReadyOnce()
        {
            if (readinessMarked)
            {
                return;
            }
            readinessMarked = true;
            if (gate != null && oceanToken != null)
            {
                gate.MarkReady(oceanToken);
            }
        }

        private void SeedFleet(Fleet fleet)
        {
            ApplyFleetMovement(fleet, lockCameraToShip: true);
            fleetSeeded = true;
            TryRestoreTutorialArrivalIntent();
        }

        // Relogin-mid-voyage recovery for the fast-travel ArrivePort tutorials (MQ5 → 마데이라/Port,
        // MQ9 → 정착지/Homestead). The on-arrival scene transition (Ocean → Port / Homestead) is
        // normally driven by `pendingPort`, which a 이동 / port-popup click sets. Across a relogin
        // that click never happened, so `pendingPort` is null and HandleShipArrived silently no-ops
        // on arrival — leaving the FleetTraveling guide (input fully blocked) stuck forever. (A LATER
        // or repeated relogin works because by then the fleet is parked AT the port, and the
        // Homestead ocean button routes straight to PortScene via the EnterablePort path — never
        // through Ocean.) If the fleet is heading to / parked at THIS quest's target port, restore
        // `pendingPort` so the existing arrival machinery transitions exactly as the click-flow would.
        //
        // A fast-travel seed can also place the ship STRAIGHT at the dock with no remaining waypoints
        // (FleetMovementCalculator returns the goal + empty path when elapsed×speed overshoots the
        // short leg → ShipController.SetPath(empty) fires NO PathCompleted). So when the ship is
        // already at the dock on seed, drive the arrival explicitly — deferred one frame so the
        // transition does not run inside the Ocean scene's own build/reveal.
        private void TryRestoreTutorialArrivalIntent()
        {
            if (pendingPort != null)
            {
                return;
            }
            if (!TryResolveActiveFastTravelArrivePort(out CmsPortRow targetPort))
            {
                return;
            }
            Fleet fleet = fleetStore.FirstFleet;
            if (fleet == null
                || !OceanPortProximity.IsWithinDockRadius(
                    fleet.TargetPosX, fleet.TargetPosY, targetPort.PosX, targetPort.PosY))
            {
                return;
            }
            // Restore the lost 이동 intent. The en-route case now transitions when ShipController
            // fires PathCompleted → HandleShipArrived (pendingPort != null).
            pendingPort = targetPort;

            // Already AT the dock on seed (overshoot / relogin past the leg eta): no PathCompleted
            // will fire, so drive the arrival ourselves next frame.
            Vector2 shipPos = shipController != null ? shipController.Position : Vector2.zero;
            if (OceanPortProximity.IsWithinDockRadius(
                Mathf.RoundToInt(shipPos.x), Mathf.RoundToInt(shipPos.y),
                targetPort.PosX, targetPort.PosY))
            {
                DriveSeedArrivalNextFrameAsync().Forget();
            }
        }

        private async UniTaskVoid DriveSeedArrivalNextFrameAsync()
        {
            // One frame out of Start()/SeedFleet so the transition does not run inside the Ocean
            // scene's own readiness/reveal. pendingPort is already restored; HandleShipArrived
            // consumes it, sends the /fleet/arrive ACK (so the server commits the ArrivePort), and
            // transitions. Cancelled if the scene is torn down first (then we are no longer stuck).
            try
            {
                await UniTask.NextFrame(this.GetCancellationTokenOnDestroy());
            }
            catch (OperationCanceledException)
            {
                return;
            }
            HandleShipArrived();
        }

        // The active main quest is a fast-travel ArrivePort tutorial (MQ5 SailToPort / MQ9
        // FastTravelMq9) in its guidable window, and its CMS ConditionValue1 resolves to a port.
        // IsFastTravelQuest is exactly {MQ5, MQ9}, both ArrivePort — a sufficient, CMS-light predicate.
        private bool TryResolveActiveFastTravelArrivePort(out CmsPortRow port)
        {
            port = null;
            MainQuest mq = trackStore.MainQuest;
            if (mq == null
                || mq.Rewarded
                || (mq.State != EQuestState.Ready && mq.State != EQuestState.InProgress)
                || !MainQuestNos.IsFastTravelQuest(mq.No.Value))
            {
                return false;
            }
            CmsMainQuestRow row = cmsProvider.GetMainQuest(mq.No);
            if (row == null)
            {
                return false;
            }
            port = cmsProvider.GetPort(row.ConditionValue1);
            return port != null;
        }

        private void HandleFleetStoreLoaded()
        {
            // Only react once — subsequent FleetStatus refreshes go through
            // the FleetTargetUpdated path or are no-ops here.
            Fleet firstFleet = fleetStore.FirstFleet;
            if (fleetSeeded || firstFleet == null)
            {
                return;
            }
            SeedFleet(firstFleet);
            fleetStore.Loaded -= HandleFleetStoreLoaded;
        }

        private void HandleFleetTargetUpdated()
        {
            Fleet firstFleet = fleetStore.FirstFleet;
            if (firstFleet == null) return;
            // FleetTarget / FleetArrive responses must not re-snap the camera
            // to the ship — that would undo a user-initiated drag-off. Mid-
            // flight retarget and arrival ACK both flow through here. A new
            // leg also resets the arrival-rejection retry counter — each leg
            // gets its own MaxArriveRejectAttempts budget.
            arriveRejectCount = 0;
            ApplyFleetMovement(firstFleet, lockCameraToShip: false);
        }

        private void ApplyFleetMovement(Fleet fleet, bool lockCameraToShip)
        {
            // Server-authority + elapsed-aware position sync.
            //
            // fleet.PosX/Y is the LEG-START — the fixed origin of the current
            // movement leg. The server emits the stored leg-start, NOT an
            // interpolated "current" position (see go fleet.go toProtoFleet),
            // paired with MoveStartUnixSec (the leg's start time). So the live
            // position is the leg-start advanced by the elapsed time since
            // MoveStartUnixSec, and that holds no matter how late the snapshot is
            // consumed:
            //   - Editor focus loss / pause-resume cycles (`OnApplicationFocus`
            //     / `OnApplicationPause`) reuse the cached snapshot many seconds
            //     after it was received.
            //   - Game-quit → re-launch loads a fleet/status response, and a
            //     mid-voyage scene re-entry seeds a snapshot whose leg began
            //     long ago.
            //   - Even fresh /fleet/target responses can lag by sub-second
            //     network latency.
            //
            // Calling SetPosition(fleet.PosX/Y) directly would pin the ship at
            // the leg origin (behind its true position), then SetPath() would
            // re-walk the whole leg — the visible "ship snaps back to a
            // previous position and re-walks" bug.
            //
            // Fix: drive both SetPosition and SetPath from the same
            // FleetMovementResult, whose CurrentPos is the leg-start advanced
            // by (gameClock.now − MoveStartUnixSec) × speed along the A* path
            // (gameClock is server-aligned). That mirrors the server-side
            // ExpectedPosition math exactly, so a fresh /fleet/target sync
            // still produces sub-pixel corrections while resume / cold-boot /
            // mid-voyage re-entry no longer rubber-band or double-count.
            float speed = (float)fleet.Speed;

            // MQ5/9 fast-travel: while one of those tutorial quests is the active main
            // quest, the fleet sails at MainQuestNos.FastTravelFleetSpeed (3) instead of the
            // authority-asserted per-fleet fleet.Speed. The override is applied HERE, at the consumer,
            // so FleetMovementCalculator stays pure (it takes speed as a parameter and is
            // shared verbatim with the localbackend LocalFleetBackend). The same overridden speed
            // drives both the visible ShipController and the position/path math below, so the
            // ship and its expected position stay consistent.
            //
            // trackStore.MainQuest is null before the first TrackStatus arrives — a null
            // active quest is simply not a fast-travel quest.
            //
            // AUTHORITY ASYMMETRY (deliberate — do NOT unify onto the Store): this read is the
            // ITrackStore DISPLAY cache, and that is correct HERE because the only thing it
            // drives is the COSMETIC fleet render speed. The anti-cheat counterpart — the
            // arrive-too-early SKIP — must NOT read this Store: LocalFleetBackend.ArriveAsync
            // reads the secure LocalTrackModel genv-mirror AUTHORITY instead (which in turn
            // mirrors the server's s.Store().Track.MainQuest.Row.No). Hard rule (CLIENT_RULE /
            // STEAM_BUILD_MODE): never trust a display cache for an authority decision. The two
            // reads are intentionally separate surfaces — keep them that way.
            bool fastTravel = false;
            if (trackStore.MainQuest != null)
            {
                fastTravel = MainQuestNos.IsFastTravelQuest(trackStore.MainQuest.No.Value);
            }
            if (fastTravel)
            {
                speed = MainQuestNos.FastTravelFleetSpeed;
            }

            shipController.SetSpeed(speed);

            // Server-anchored "now" so the elapsed-since-MoveStartUnixSec math in
            // FleetMovementCalculator stays correct even if the local device
            // clock is wrong.
            long now = gameClock.GetUnixSec();
            FleetMovementResult r = FleetMovementCalculator.Calculate(
                fleet, speed, tilemapData, now);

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

            // The eta-divergence /fleet/path fallback compares the client localEta
            // (computed at `speed`) against the server's fleet.EtaArrivalUnixSec (always computed
            // at the server's speed 1). When fast-travel overrode the local speed to 3, that
            // comparison diverges by design — it is an intentional speed mismatch, NOT an A*
            // corridor disagreement — so running the check would false-fire /fleet/path every
            // frame (spamming LogError + useless round-trips). Skip it; the corridor itself is
            // still the same deterministic A* path, just walked faster.
            if (!fastTravel)
            {
                CheckEtaDiffAndMaybeFallback(fleet, r, speed);
            }
        }

        // Apples-to-apples eta-diff check: both sides compute the absolute
        // Unix-second arrival timestamp as `MoveStartUnixSec + ceil(PathLength /
        // Speed)`. A divergence over 5s means the client A* found a
        // materially different path than the server's — fetch the server's
        // canonical waypoints via /fleet/path and overlay them on top of
        // the local path. Stationary fleets are skipped because the server's
        // eta arithmetic collapses to 0 and there's no divergence to detect.
        private void CheckEtaDiffAndMaybeFallback(Fleet fleet, FleetMovementResult r, float speed)
        {
            if (!ShouldFallback(fleet, r, speed, out long localEtaArrivalUnixSec,
                out long etaDiff, out int localWaypointCount,
                out int serverWaypointCount, out int countDiff))
            {
                return;
            }
            // LogError 인 이유: 이 분기가 실제로 발화한다는 건 서버와 클라이언트의
            // A* 가 같은 (start, goal) 에 대해 다른 결과를 냈다는 뜻이다. 정상
            // 운영에서는 일어나면 안 되는 결정성 차이이며, /fleet/path fallback 은
            // 어디까지나 비상 복구 경로다. 로그를 Warning 보다 강하게 잡아 두면
            // QA / 운영 대시보드에서 이 event 의 빈도를 추적해 회귀를 조기에
            // 잡을 수 있다.
            Debug.LogError(
                $"[Ocean] /fleet/path fallback triggered (server↔client A* diverged): fleet={fleet.No.Value}, " +
                $"localEta={localEtaArrivalUnixSec}, serverEta={fleet.EtaArrivalUnixSec.Value}, etaDiff={etaDiff}s, " +
                $"localCount={localWaypointCount}, serverCount={serverWaypointCount}, countDiff={countDiff}");
            fleetBackend.PathAsync(fleet.No).Forget();
        }

        // Pure divergence-detection logic, factored out of
        // CheckEtaDiffAndMaybeFallback so Editor tests can drive it with
        // hand-built fleet snapshots. Returns true when the local view
        // disagrees with the server view by more than 5 seconds of
        // predicted absolute arrival time.
        //
        // localEta uses `MoveStartUnixSec + ceil(PathLength/speed)` — the SAME
        // inputs the server uses for EtaArrivalUnix(item) = MoveStart +
        // ceil(fullLeg/speed). r.PathLength is the FULL leg length (leg
        // origin → goal), NOT the remaining tail — see
        // FleetMovementResult.PathLength's contract and the
        // TestPathLengthFieldComputedOverFullPath regression guard. Anchoring
        // localEta to MoveStartUnixSec therefore makes etaDiff a PURE comparison of
        // the two A* full-path lengths: it is 0 whenever client and server
        // agree on the corridor, regardless of how long the leg has been in
        // flight or whether the client clock is aligned with the server.
        //
        // Do NOT anchor this to a `now` timestamp. A `now + PathLength/speed`
        // formula only equals the server's eta when PathLength is the
        // REMAINING distance (now + remaining == MoveStart + full). With the
        // full-leg PathLength the calculator actually produces, that formula
        // yields etaDiff = now − MoveStart = seconds-elapsed-since-leg-start,
        // which exceeds the 5s tolerance for any in-flight leg and false-fires
        // /fleet/path on every Ocean re-entry mid-voyage.
        //
        // Waypoint-count comparison is not part of the decision. Server's
        // WaypointCount is frozen at len(path) for `leg-origin → goal`, while
        // the client's FullPathWaypointCount is len(path) for
        // `current expected_pos → goal`. Those quantities are inherently
        // different mid-leg, so the comparison generated false positives
        // proportional to elapsed time. Count out-params are still computed
        // for diagnostic logging.
        //
        // Out parameters echo intermediate values so callers can include
        // them in diagnostic logs without recomputing. Stationary fleets
        // (PosXY==TargetXY or EtaArrivalUnixSec==0) and zero-PathLength results
        // (pathfinder failed locally) short-circuit to false — the server's
        // own eta math collapses to 0 in those cases, so any divergence
        // would be spurious and trigger a useless /fleet/path round-trip.
        //
        // Public so the Editor test in Assembly-CSharp-Editor can call it.
        // Not part of the runtime contract — do not consume from gameplay
        // code; CheckEtaDiffAndMaybeFallback is the only intended caller.
        public static bool ShouldFallback(
            Fleet fleet, FleetMovementResult r, float speed,
            out long localEtaArrivalUnixSec, out long etaDiff,
            out int localWaypointCount, out int serverWaypointCount, out int countDiff)
        {
            localEtaArrivalUnixSec = 0;
            etaDiff = 0;
            localWaypointCount = r.FullPathWaypointCount;
            serverWaypointCount = fleet.WaypointCount;
            countDiff = localWaypointCount - serverWaypointCount;

            long etaArrivalUnixSec = fleet.EtaArrivalUnixSec.Value;
            bool stationary =
                etaArrivalUnixSec == 0 ||
                (fleet.PosX == fleet.TargetPosX && fleet.PosY == fleet.TargetPosY);
            if (stationary) return false;

            if (speed <= 0f || r.PathLength <= 0f) return false;

            // Mirror the server's EtaArrivalUnix exactly: MoveStart +
            // ceil(fullLeg/speed). Both sides anchor to the same server-issued
            // MoveStartUnixSec and the same full-leg PathLength, so etaDiff is a
            // pure A* path-length comparison — independent of elapsed time and
            // client/server clock alignment.
            long moveStartUnixSec = fleet.MoveStartUnixSec.Value;
            localEtaArrivalUnixSec = moveStartUnixSec + (long)Math.Ceiling(r.PathLength / speed);
            etaDiff = localEtaArrivalUnixSec - etaArrivalUnixSec;

            return Math.Abs(etaDiff) > 5L;
        }

        // Overlays server-authoritative waypoints on top of the locally-
        // animated path. The server returns the FULL leg path (from the
        // leg's original start tile to its goal tile), while the ship's
        // current position is the elapsed-aware expected_pos mid-leg.
        // Feeding the raw full path into SetPath would rewind the ship to
        // the leg-start waypoint and re-walk the whole leg from scratch —
        // the visible "ship spawns at homestead end and walks back toward
        // Seville" cold-boot / focus-resume bug. Trim the path to the
        // segment ahead of the ship by skipping every waypoint at or
        // before the one closest to shipController.Position.
        private void HandleFleetPathReceived(FleetWaypoints path)
        {
            if (path == null || path.PathX == null || path.PathY == null) return;
            int len = Math.Min(path.PathX.Count, path.PathY.Count);
            if (len == 0)
            {
                shipController.SetPath(new List<Vector2>(0));
                return;
            }

            Vector2 shipPos = shipController.Position;
            int nearestIdx = 0;
            float nearestSqr = float.PositiveInfinity;
            for (int i = 0; i < len; i++)
            {
                float dx = path.PathX[i] - shipPos.x;
                float dy = path.PathY[i] - shipPos.y;
                float sqr = dx * dx + dy * dy;
                if (sqr < nearestSqr)
                {
                    nearestSqr = sqr;
                    nearestIdx = i;
                }
            }

            // Start from the waypoint AFTER the nearest one so the ship
            // doesn't briefly reverse toward a waypoint it has effectively
            // already passed. If the nearest is the final waypoint we still
            // include it — that's the goal tile and the ship hasn't reached
            // it yet (otherwise the leg would be stationary and /fleet/path
            // wouldn't have been requested).
            int startIdx = (nearestIdx < len - 1) ? nearestIdx + 1 : nearestIdx;

            var waypoints = new List<Vector2>(len - startIdx);
            for (int i = startIdx; i < len; i++)
            {
                waypoints.Add(new Vector2(path.PathX[i], path.PathY[i]));
            }
            shipController.SetPath(waypoints);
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

            // OceanOnlyCanMoveToPort is intentionally bypassed here: this code
            // path only runs when the dev toggle is active, and the purpose of
            // unlockmove is to let the tester navigate to ANY sea tile. With the
            // config enabled, every click would snap to the nearest port —
            // identical to just clicking a port marker — making the toggle useless.
            Vector2 goal = worldPos;

            int gx = Mathf.RoundToInt(goal.x);
            int gy = Mathf.RoundToInt(goal.y);
            if (gy < 0 || gy >= WorldTilemapData.Rows || tilemapData.IsLand(gx, gy))
            {
                // Snap the clicked goal to the nearest navigable sea tile — the same
                // navigable-snap the pathfinder uses (server re-validates anyway).
                if (OceanPathfinder.TrySnapToNavigable(goal, tilemapData, out Vector2 snappedGoal))
                {
                    goal = snappedGoal;
                }
                else
                {
                    Debug.LogWarning(
                        "[OceanSceneManager] No navigable tile within " +
                        $"{OceanConstants.NavigableTileSnapToOceanSearchRadius} tiles of clicked goal {goal}");
                }
            }

            pendingPort = null;
            // Server is now authoritative for the leg's start (derives it
            // from the previous leg's expected_pos), so the client only
            // sends the target. Server-side reachability/land validation
            // closes the gap removed by dropping the local TrySnapToNavigable.
            int gX = Mathf.RoundToInt(goal.x);
            int gY = Mathf.RoundToInt(goal.y);
            fleetBackend.TargetAsync(gX, gY).Forget();
        }

        private void HandlePortClicked(CmsPortRow port, bool fromTray)
        {
            if (port == null) return;

            PortPopupButtonMode mode = PortPopupButtonMode.Disabled;
            int? etaSeconds = null;

            // Live visual position — NOT fleet.PosX/Y, which is the
            // server-recorded start of the current move and stays frozen
            // until /fleet/arrive. Using the stale value would
            // mis-classify "ship is at this port" when the ship is
            // actually mid-leg.
            Vector2 fleetPos = shipController != null ? shipController.Position : Vector2.zero;

            // Port markers can sit on a tile the server rejects as the move
            // target (Santiago: port.PosX/Y is sea by byte threshold but is
            // the port tile itself — sending it leaves TargetPos==PosX/Y and
            // the server creates no waypoints). FindPortDockTile snaps off the
            // port tile with strict orthogonal-first priority and a
            // fleet-bias tie-break; see that method for rationale.
            Vector2 navTarget = FindPortDockTile(port, fleetPos);
            int navX = Mathf.RoundToInt(navTarget.x);
            int navY = Mathf.RoundToInt(navTarget.y);

            Fleet firstFleet = fleetStore.FirstFleet;
            if (firstFleet != null)
            {
                // Wrap-aware Euclidean distance for Move/Enter threshold (2 tiles).
                // Distance is measured against navTarget — the tile the fleet
                // actually arrives at — so the popup never says "이동" while
                // the fleet is already parked at the resolved dock tile.
                float dx = OceanCoordConverter.GetWrapAround(fleetPos.x, navTarget.x);
                float dy = navTarget.y - fleetPos.y;
                float dist = Mathf.Sqrt(dx * dx + dy * dy);
                mode = dist <= 2.0f ? PortPopupButtonMode.Enter : PortPopupButtonMode.Move;

                // ETA is only meaningful for Move. Enter mode means "you are
                // here" — ETA is 0 by definition and the popup hides the
                // label. The server's fleet.EtaArrivalUnixSec is the absolute
                // arrival timestamp for the current leg; subtract gameClock
                // (server-aligned) to get the user-visible remaining seconds.
                // Math.Max(0L, ...) clamp prevents a tick of negative ETA when
                // gameClock briefly runs ahead of the server snapshot.
                if (mode == PortPopupButtonMode.Move)
                {
                    long etaUnixSec = firstFleet.EtaArrivalUnixSec.Value;
                    if (etaUnixSec > 0)
                    {
                        etaSeconds = (int)Math.Max(0L, etaUnixSec - gameClock.GetUnixSec());
                    }
                }
            }

            // The homestead. Enter → transition immediately;
            // Move → sail there without showing the port popup.
            if (port.No == PortNoHomestead.Value)
            {
                if (mode == PortPopupButtonMode.Enter)
                {
                    // AUTOMATIC port-entry trigger — gated Ocean→Home with overlay cover.
                    // ProceedAfterTimeout: this fires once with no UI to re-tap, so on a
                    // gate timeout/throw the destination is revealed anyway (AC8).
                    gameScene.LoadHomesteadFromGameAsync(
                        TransitionFailureMode.ProceedAfterTimeout).Forget();
                    return;
                }

                // Move: the homestead opens NO port popup, so it also performs no
                // camera-center (CenterPortAt is tied to the popup-open path below).
                // Instead show the same confirm popup as the Ocean HUD 귀항 button and,
                // on 확인, run the identical return-home flow (RequestReturnHome →
                // HandleReturnHomeRequested: dock-resolve + TargetAsync + FocusFleet =
                // the "현재 위치" behavior). No toast.
                string prompt = LocalizationSettings.StringDatabase.GetLocalizedString(
                    "CommonUI", "Loc_ReturnHome_Prompt");
                confirmPopupFactory.Open(prompt, onConfirm: portNavigationService.RequestReturnHome);
                return;
            }

            // Fleet is already at the dock — skip the popup and enter the port
            // immediately. The popup's only Enter-mode payload is the 입장 button,
            // so showing it just to require one extra click is pure friction.
            // No pendingPort stash here: arrival has already happened, so there
            // is no /fleet/arrive round-trip whose error handler would consult it.
            // Non-homestead port entry now SWAPS to the dedicated PortScene (UI-only,
            // Port HUD as its root) instead of opening the Port HUD overlay over Ocean.
            // LoadPortAsync seeds the port into PortHudState + runs the gated swap.
            if (mode == PortPopupButtonMode.Enter)
            {
                gameScene.LoadPortAsync(port).Forget();
                return;
            }

            // Stash port-entry context for HandleShipArrived (Move path only).
            pendingPort = port;

            // Camera-center is reserved for selecting a port from the port LIST (the
            // bottom-tray port list → NavigateRequested → RaisePortClicked(fromTray:true)).
            // A direct click on a port marker placed in the Ocean scene (fromTray==false)
            // opens the same popup but must NOT pan the camera — the user is already
            // looking at that spot, so yanking the camera to it is disorienting.
            // (The homestead never reaches here: it opens no popup, handled above.)
            // Popup is the production path. IsManualMoveUnlocked no longer gates port
            // clicks — only HandleWorldClick still respects that dev toggle.
            if (fromTray)
            {
                // Tray-list selection is a UI Toolkit button press — no world gesture to overlap —
                // so open directly (and pan the camera to the chosen port).
                oceanCamera.CenterPortAt(new Vector2(port.PosX, port.PosY), 0.92f);
                portPopupFactory.Open(port, etaSeconds, mode, navX, navY);
            }
            else
            {
                // A direct port-marker click is a UGUI gesture sharing the physical pointer with
                // UI Toolkit. Claim the gesture and defer the open past this frame's input flush so
                // the click can't leak into the freshly-shown port popup (see IInputBoundaryService).
                inputBoundary.ClaimWorldReleaseGesture();
                inputBoundary.OpenUiAfterInputFlush(
                    () => portPopupFactory.Open(port, etaSeconds, mode, navX, navY));
            }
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
            Fleet fleet = fleetStore.FirstFleet;
            if (fleet != null)
            {
                bool serverThinksMoving = fleet.PosX != fleet.TargetPosX || fleet.PosY != fleet.TargetPosY;
                if (serverThinksMoving)
                {
                    Vector2 shipPos = shipController != null ? shipController.Position : Vector2.zero;
                    float dx = OceanCoordConverter.GetWrapAround(shipPos.x, fleet.TargetPosX);
                    float dy = shipPos.y - fleet.TargetPosY;
                    if (Mathf.Sqrt(dx * dx + dy * dy) <= 2f)
                    {
                        // Pass an onError callback so server-side anti-hack
                        // rejects route into HandleArriveError instead of
                        // being silently dropped. The outer `.Forget()` keeps
                        // the UniTask itself fire-and-forget — only the
                        // server-error branch is handled.
                        fleetBackend.ArriveAsync(onError: HandleArriveError).Forget();
                    }
                }
            }

            // Arrived at port 1 (homestead) — transition to HomesteadScene
            // after sending the arrive ACK above. AUTOMATIC fleet-arrival trigger:
            // gated Ocean→Home with overlay cover, ProceedAfterTimeout so a gate
            // timeout/throw still reveals Homestead rather than stranding the player.
            if (pendingPort != null && pendingPort.No == 1)
            {
                pendingPort = null;
                gameScene.LoadHomesteadFromGameAsync(
                    TransitionFailureMode.ProceedAfterTimeout).Forget();
                return;
            }

            // Arrived at a foreign (enterable, No != 1) port after a Move — load PortScene,
            // mirroring the homestead arm above. Without this arm a foreign-port arrival fell
            // through to the `pendingPort = null;` dead-end below and no scene transition
            // occurred (the bug: only the homestead auto-loaded on arrive). pendingPort was
            // stashed on the Move branch of HandlePortClicked, so it holds the clicked port
            // here. Capture it before clearing, then LoadPortAsync that port — the same call
            // the immediate-Enter branch (HandlePortClicked) and the popup-Enter button use.
            // LoadPortAsync internally uses StayAndToast (its hardcoded failure mode); unlike
            // the homestead arm it does NOT use ProceedAfterTimeout, by design — on a load
            // failure the player is left on a usable OceanScene with a retry toast rather than
            // having the source scene torn down.
            if (pendingPort != null && pendingPort.No != 1)
            {
                CmsPortRow capturedPort = pendingPort;
                pendingPort = null;
                gameScene.LoadPortAsync(capturedPort).Forget();
                return;
            }

            pendingPort = null;
        }

        // Server-side anti-hack rejects on /fleet/arrive route here.
        // EErrorCode.ArriveTooEarly: server's A* path was longer than
        // client's local A*, so the client's PathCompleted fired before
        // the ship was actually far enough. Re-fetch server waypoints via
        // /fleet/path and let HandleFleetPathReceived overlay them on the
        // ShipController — when the longer server path completes,
        // PathCompleted re-fires and we re-issue ReqFleetArrive. Capped
        // at MaxArriveRejectAttempts to bound a stuck-fleet loop.
        //
        // EErrorCode.PathUnreachable: server self-repair exhausted its snap
        // budget (radius 50). Terminal log; do NOT retry — that would loop
        // until the cap. Pending-port and rejection counter both reset so
        // the user can retarget via a normal click.
        private void HandleArriveError(Proto error)
        {
            if (error == null) return;
            switch (error.Code)
            {
                case EErrorCode.ArriveTooEarly:
                    arriveRejectCount++;
                    Fleet firstFleet = fleetStore.FirstFleet;
                    if (firstFleet == null) return;
                    DefaultFleetNo fleetNo = firstFleet.No;
                    if (arriveRejectCount <= MaxArriveRejectAttempts)
                    {
                        Debug.LogWarning(
                            $"[Ocean] arrive rejected (ArriveTooEarly): fleet={fleetNo.Value}, " +
                            $"attempt={arriveRejectCount}/{MaxArriveRejectAttempts}");
                        fleetBackend.PathAsync(fleetNo).Forget();
                    }
                    else
                    {
                        Debug.LogError(
                            $"[Ocean] arrive recovery exhausted after {MaxArriveRejectAttempts} attempts: " +
                            $"fleet={fleetNo.Value}");
                        pendingPort = null;
                    }
                    break;
                case EErrorCode.PathUnreachable:
                    Debug.LogError(
                        $"[Ocean] fleet position unrepairable: " +
                        $"fleet={(fleetStore.FirstFleet?.No.Value ?? 0)}");
                    pendingPort = null;
                    arriveRejectCount = 0;
                    break;
                default:
                    Debug.LogWarning($"[Ocean] unexpected arrive error: code={error.Code}");
                    break;
            }
        }

        // Port-click navTarget snap. Picks a sea tile near the port using a
        // lexicographic sort: first by squared Euclidean distance from the
        // PORT (so straight-out tiles beat diagonal-out tiles at the same
        // Chebyshev ring — (dx=0,dy=2) has d²=4 while (dx=1,dy=2) has d²=5),
        // then by squared distance from the FLEET (so among equally-ranked
        // candidates the one on the ship's side is picked).
        //
        // The port tile itself is excluded so the fleet always has a target
        // that differs from its current position — Santiago's port tile is
        // sea by byte threshold but is the marker tile itself; sending it
        // leaves TargetPos==PosX/Y and the server creates no waypoints.
        //
        // The scan itself lives in Core/Ocean (PortDockTileResolver.Find), scene-free
        // and unit-testable; this wrapper only adds the scene-side diagnostic when no
        // navigable tile exists within the radius.
        private Vector2 FindPortDockTile(CmsPortRow port, Vector2 fleetPos)
        {
            if (!PortDockTileResolver.TryFind(
                    port.PosX, port.PosY, fleetPos, tilemapData,
                    out Vector2 dockTile))
            {
                Debug.LogWarning($"[OceanSceneManager] No dock tile within {OceanConstants.PortDockTileSearchRadius} of port {port.No} at ({port.PosX},{port.PosY})");
            }
            return dockTile;
        }

        private void HandleNavigateRequested(CmsPortRow port)
        {
            if (port == null) return;
            // Camera-center is NOT issued here — it is coupled to the port-popup-open
            // path in HandlePortClicked, so the popup-less homestead does not pan the
            // camera to the home base.
            portMarkerManager.RaisePortClicked(port, fromTray: true);
        }

        // "귀항" (return-home) from the Ocean HUD button, after the confirm popup.
        // Unlike a port-1 marker click (HandlePortClicked), this ALWAYS issues a move
        // toward the home port's dock tile — never the Enter-mode homestead scene
        // transition — so "already at home" is a harmless no-op move, matching the
        // chosen behavior. Mirrors the port-1 Move branch of HandlePortClicked: snap
        // off the (possibly land) port marker to a navigable dock tile, stash
        // pendingPort so arrival routing still fires, toast, send the target, and
        // refocus the camera on the fleet so the player sees it set sail.
        private void HandleReturnHomeRequested()
        {
            CmsPortRow home = cmsProvider.GetPort(PortNoHomestead.Value);
            if (home == null)
            {
                Debug.LogWarning(
                    "[OceanSceneManager] Return-home requested but home port "
                    + $"(No={PortNoHomestead.Value}) is missing from the CMS port table.");
                return;
            }

            Vector2 fleetPos = shipController != null ? shipController.Position : Vector2.zero;
            Vector2 navTarget = FindPortDockTile(home, fleetPos);
            int navX = Mathf.RoundToInt(navTarget.x);
            int navY = Mathf.RoundToInt(navTarget.y);

            pendingPort = home;
            fleetBackend.TargetAsync(navX, navY).Forget();
            cameraFollowService.FocusFleet();
        }

        private void HandleFleetFocusRequested()
        {
            if (oceanCamera == null)
            {
                Debug.LogWarning("[Ocean] Fleet focus requested before OceanCamera was initialized.");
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
            if (fleetStore == null) return;
            Fleet firstFleet = fleetStore.FirstFleet;
            if (firstFleet == null) return;
            ApplyFleetMovement(firstFleet, lockCameraToShip: true);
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
            {
                portNavigationService.NavigateRequested -= HandleNavigateRequested;
                portNavigationService.ReturnHomeRequested -= HandleReturnHomeRequested;
            }
            if (cameraFollowService != null)
                cameraFollowService.FleetFocusRequested -= HandleFleetFocusRequested;
            if (fleetStore != null)
            {
                fleetStore.FleetTargetUpdated -= HandleFleetTargetUpdated;
                fleetStore.FleetPathReceived -= HandleFleetPathReceived;
                fleetStore.Loaded -= HandleFleetStoreLoaded;
            }

            // PortPopupFactory caches a DontDestroyOnLoad view; without this,
            // a popup left open during a scene unload would survive into the
            // next scene over the dying OceanSceneManager. Closing here
            // disposes the VM and re-resets the popup state for re-entry.
            if (portPopupFactory != null)
                portPopupFactory.Close();
        }
    }
}
