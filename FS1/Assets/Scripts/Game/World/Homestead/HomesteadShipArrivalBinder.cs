using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using VContainer;
using FS1.Cms;
using FS1.Core.Assets;
using FS1.Core.Ocean;
using FS1.Core.UI;
using FS1.Factories;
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
    /// time, D is the departure leg start (MoveStartUnixSec), N = ShipArrivalSeconds (slide window),
    /// and H = ShipDockHoldSeconds (the symmetric settle hold bridging the moving↔static swap).
    /// Arrival T is resolved EVENT-DRIVEN (on FleetTargetUpdated / on init) and memoized per
    /// leg — never recomputed per frame — so Update stays cheap (no A*). T = fleet.EtaArrivalUnixSec
    /// when the authority reported one (BOTH the go server and the localbackend LocalFleetBackend
    /// emit go-parity etas); when none is reported (EtaArrivalUnixSec==0 — rare: the authority's A*
    /// found no path, or a legacy snapshot) T is computed once client-side from MoveStartUnixSec +
    /// path length via the shared ocean math (needs the tilemap, async). Departure needs no T
    /// (no ETA/tilemap) — it is driven directly off MoveStartUnixSec.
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
        private const string MovingShipSpriteAddress = "Facility_Ship_2";
        // Pennant-wave Animator controller for the moving ship. Deliberately NOT named
        // "Facility_Ship_2": IAssetLoader's cached-handle table is keyed by address alone,
        // so a same-address controller would collide with the sprite load above.
        private const string MovingShipControllerAddress = "Facility_Ship_2_Pennant";

        // Max pointer travel (screen px) between press and release still counted as a tap on the
        // docked ship — beyond this the gesture is treated as a camera pan that began on the ship,
        // so the tap is rejected (a minimal stand-in for FacilityClickHandler's camera-move guard).
        private const float TapMoveTolerancePx = 12f;

        private IFleetStore fleetStore;
        private IGameClock clock;
        private IWorldTilemapProvider tilemapProvider;
        private IHomesteadShipArrivalConfig config;
        private IGridCoordinateService grid;
        private IAssetLoader assetLoader;
        private ISceneReadinessGate gate;
        // Docked-ship-tap deps (open the 함대 편성 popup on a tap of the parked home fleet). This
        // binder is a Scene Binder, so it MAY hold read-only Application State + designated infra
        // services directly (CLIENT_RULE §3 / §10.2). input gates the tap by the world-interaction
        // lock (dialogue / build placement / cinematic); inputBoundary defers the popup open past
        // the input flush so the opening tap can't leak into the popup backdrop.
        private IReadOnlyGameplayInputBlockState input;
        private IInputBoundaryService inputBoundary;
        private FleetPopupFactory fleetPopupFactory;
        // Read-only friend-visit state (project-scoped). While visiting a friend's homestead the
        // own-fleet dock ship must not render or animate — see the Update() guard.
        private IReadOnlyFriendVisitState friendVisitState;

        // Docked-ship press tracking. A tap = press that lands on the static docked ship sprite,
        // then a release on the sprite with < TapMoveTolerancePx of travel.
        private bool shipPressed;
        private Vector2 shipPressScreenPos;

        // The world camera, resolved lazily and re-acquired on null (including a destroyed camera's
        // "fake null"). Required because Home↔Ocean loads HomesteadScene ADDITIVELY, so a camera
        // captured in Awake could point at the Ocean camera (destroyed at reveal) — see the same
        // pattern + rationale on FacilityClickHandler.MainCamera.
        private UnityEngine.Camera mainCamera;

        private FacilitySpawner facilitySpawner;
        private ShipApproachAnimator animator;
        private SpriteRenderer dockRenderer;
        private Vector3 startWorldPos;
        private Vector3 destWorldPos;
        // World-space displacement for +1 cell along the dock lane (+cellX), captured at dock
        // resolve. Lets both the real-arrival and cinematic starts be placed at an exact float
        // cell distance from the dock (start = dest + cells·laneDirWorld) without integer-cell
        // rounding — the lane distance is now derived from speed×time, not a fixed cell count.
        private Vector3 laneDirWorld;
        // Cinematic start, recomputed per play in PlayDockedFleetArrivalCinematicAsync at the
        // SAME fixed cruise speed as the real arrival: ShipSpeed·(approach − decel/2) cells out.
        // Shorter cruise than the real arrival's lane, but identical cruise speed + decel zone.
        private Vector3 cinematicStartWorldPos;
        private Vector3 exitWorldPos;
        private bool positionsReady;
        private bool subscribed;
        private bool suspendedForDev;

        // SceneReadinessGate token for the dock-ship state. Registered in BeginReadiness (the
        // build-callback window) and released ONCE the dock is resolved and its situation-correct
        // at-rest state (docked / empty / eta-resolved arrival) has been applied — so a gated
        // transition keeps the cover up until the ship is in its correct visible state (no
        // docked-ship pop-in after reveal). The client-computed fallback arrival ETA (~300ms BFS,
        // taken only when the authority reported no eta) and the moving-ship sprite are NOT gated:
        // they drive the transient slide-in animation, not the at-rest state, so blocking reveal
        // on them would slow every entry for no visible benefit.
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

        // ── Cinematic override (MQ1 fleet-arrival tutorial presentation) ──────────────────
        // A scripted slide-in driven by the MQ1 runner, independent of the real fleet state.
        // While active, Update() renders this override INSTEAD of ApplyShipState() so the
        // real-fleet "stationary+home → SetDocked" never pops the docked ship in over the
        // cinematic. ArmedEmpty holds the dock empty pre-reveal (closes the pop-in window);
        // Playing slides the moving ship in over cinematicApproachSeconds then settles.
        private enum CinematicState
        {
            None,
            ArmedEmpty,
            Playing,
        }

        private CinematicState cinematicState = CinematicState.None;

#if UNITY_EDITOR
        // Editor-only diagnostic tripwire (plan §Verification "No pop-in"): incremented by
        // ApplyShipState if it is ever entered while a cinematic is armed/playing. The MQ1
        // cinematic diagnostic asserts this stays 0. Passive; never alters behavior.
        public static int PopInViolationCount;
#endif

        // Binder-LOCAL fake arrival time + slide/hold windows for the cinematic. INVARIANT:
        // cinematicArrivalUnixSec is NEVER written to arrivalUnixSec/hasArrival/fleet state/
        // MoveStartUnixSec/store/network — it drives ONLY the override TickArrival. The real-fleet
        // path resumes untouched once the cinematic ends (the fleet IS home, so it docks).
        private double cinematicArrivalUnixSec;
        private float cinematicApproachSeconds;
        private float cinematicHoldSeconds;

        // INVARIANT: every completion of cinematicPlayTcs MUST go through `?.TrySet*` (never the
        // non-Try SetResult/SetCanceled). It is completed from FOUR sites (OnDestroy,
        // ForceEndCinematicToDocked, EndCinematicPlay, DisarmCinematic); a non-Try call would
        // throw on the second completion. The choice of TrySetResult vs TrySetCanceled is
        // load-bearing: EndCinematicPlay (natural Phase.Docked) resolves the awaiter as SUCCESS;
        // ForceEndCinematicToDocked (scene-exit cancel) AND OnDestroy (teardown mid-play) both
        // CANCEL it so the OperationCanceledException propagates up to
        // MainQuestFlowService.RunReadyGateAsync and the MQ1 dialogue does NOT open on the (now
        // Ocean) scene — deterministic regardless of OnDestroy-vs-OnHomesteadSceneExited order.
        // ForceEnd/EndCinematicPlay still SetDocked (visual-recovery promise, decision #8).
        // DisarmCinematic (pre-reveal rollback) uses TrySetResult but the TCS is still null there.
        private UniTaskCompletionSource cinematicPlayTcs;
        private CancellationTokenRegistration cinematicCtReg;

        private ICmsProvider cms;

        [Inject]
        public void Construct(
            IFleetStore fleetStore,
            IGameClock clock,
            IWorldTilemapProvider tilemapProvider,
            IHomesteadShipArrivalConfig config,
            IGridCoordinateService grid,
            IAssetLoader assetLoader,
            ISceneReadinessGate gate,
            FacilitySpawner facilitySpawner,
            ICmsProvider cms,
            IReadOnlyGameplayInputBlockState input,
            IInputBoundaryService inputBoundary,
            FleetPopupFactory fleetPopupFactory,
            IReadOnlyFriendVisitState friendVisitState)
        {
            this.fleetStore = fleetStore;
            this.clock = clock;
            this.tilemapProvider = tilemapProvider;
            this.config = config;
            this.grid = grid;
            this.assetLoader = assetLoader;
            this.gate = gate;
            this.facilitySpawner = facilitySpawner;
            this.cms = cms;
            this.input = input;
            this.inputBoundary = inputBoundary;
            this.fleetPopupFactory = fleetPopupFactory;
            this.friendVisitState = friendVisitState;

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
            foreach (CmsDefaultFacilityRow row in cms.GetAllDefaultFacilityRows())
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
            // VISITOR READ-ONLY: in a friend's homestead the dock ship is driven STATICALLY from the
            // visit payload's FleetDockedAtHome flag — never from our own fleet, never animated, never
            // interactive. This path deliberately skips everything the owner path does EXCEPT the
            // static docked/empty decision:
            //   - No readiness token: HomesteadLifetimeScope's build callback SKIPS this binder's
            //     BeginReadiness() while visiting (the hard readiness invariant — the token is only ever
            //     released here in Update), so there is nothing to mark and we NEVER call MarkReadyOnce.
            //   - No cinematic, no arrival/departure slide (those read the OWN fleet + server clock),
            //     and no docked-ship tap (the visitor scene is read-only, non-interactive).
            // The friend's docked state comes solely from friendVisitState.Current.FleetDockedAtHome
            // (the go handler / localbackend bot computed it from the OWNER's FirstFleet position), so
            // there is no mutation and no arrival here — just show or hide the ship for this frame.
            if (friendVisitState != null && friendVisitState.IsVisiting)
            {
                // Same deterministic-unrecoverable fail-safes as the owner path, minus the readiness
                // release (there is no token): a missing CMS row or a broken dock prefab means there is
                // no dock ship to show — do nothing.
                if (shipDefaultFacilityNo < 0 || dockVisualsBroken)
                {
                    return;
                }
                // The dock DefaultFacility is spawned (hidden) in visitor mode too, so it resolves once
                // FacilitySpawner.SpawnAll finishes. Until then, poll again next frame.
                if (!EnsureDockResolved())
                {
                    return;
                }
                // Static show/hide from the visit payload: docked ship iff the friend's primary fleet
                // is parked at their homestead dock. SetDocked/SetEmpty are the same at-rest calls
                // ApplyShipState uses; no slide, no tap, no readiness token.
                if (friendVisitState.Current != null && friendVisitState.Current.FleetDockedAtHome)
                {
                    animator.SetDocked(dockRenderer);
                }
                else
                {
                    animator.SetEmpty(dockRenderer);
                }
                return;
            }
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

            // Cinematic override takes priority: while armed/playing, the scripted slide drives
            // the dock — NOT the real-fleet ApplyShipState (which would SetDocked the stationary
            // home fleet every frame and flash the docked ship over the cinematic).
            if (cinematicState != CinematicState.None)
            {
                TickCinematicOverride();
            }
            else
            {
                ApplyShipState();
                // Tap-to-open the fleet popup — only in the real-fleet path (never during a
                // cinematic) and only when ApplyShipState left the static docked ship shown.
                TryHandleDockedShipTap();
            }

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
#if UNITY_EDITOR
            // Pop-in regression guard (plan §Verification "No pop-in"): the Update branch must
            // route to TickCinematicOverride while a cinematic is armed/playing, so ApplyShipState
            // (→ SetDocked on the stationary home fleet) must NEVER run with cinematicState != None.
            // If it ever does, the docked ship would flash over the cinematic. Passive editor-only
            // tripwire — counts violations for the diagnostic and logs an error.
            if (cinematicState != CinematicState.None)
            {
                PopInViolationCount++;
                Debug.LogError(
                    "[HomesteadShipArrivalBinder] ApplyShipState entered while cinematicState="
                    + $"{cinematicState} — pop-in guard violated (the docked ship would flash).");
            }
#endif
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
            //      T-not-yet-resolved window to SetEmpty below, not to a spurious slide.
            //   3. Otherwise (pure transit, both ends away) -> dock empty.
            bool headingHome = NearHome(fleet.TargetPosX, fleet.TargetPosY);
            if (headingHome && hasArrival)
            {
                animator.TickArrival(
                    dockRenderer, startWorldPos, destWorldPos,
                    clock.GetUnixSecondsPrecise(), arrivalUnixSec,
                    config.ShipArrivalSeconds, config.ShipDockHoldSeconds,
                    config.ShipDecelerationSeconds);
                return;
            }
            if (!headingHome && NearHome(fleet.PosX, fleet.PosY))
            {
                // Departure is keyed purely on MoveStartUnixSec (leg start, Unix sec) — no ETA or
                // tilemap needed. A stale row with MoveStartUnixSec==0 makes the window [0, hold)
                // decades past, so TickDeparture returns Empty at once — visually identical to
                // transit, harmless. ShipDecelerationSeconds doubles as the mirrored ACCEL ramp
                // (0→cruise leaving the dock), so with the speed-derived exitWorldPos the
                // departure runs at the same fixed ShipSpeed as the arrival.
                animator.TickDeparture(
                    dockRenderer, destWorldPos, exitWorldPos,
                    clock.GetUnixSecondsPrecise(), fleet.MoveStartUnixSec.Value,
                    config.ShipArrivalSeconds, config.ShipDockHoldSeconds,
                    config.ShipDecelerationSeconds);
                return;
            }
            animator.SetEmpty(dockRenderer);
        }

        // ── Docked-ship tap → open 함대 편성(FleetPopup) ─────────────────────────────────────
        // The dock ship is a DefaultFacility spawned WITHOUT a FacilityClickHandler (it is not
        // IsMovable), so there is no existing click seam to reuse. This binder already owns the dock
        // renderer and the docked-state decision, so it is the natural, self-contained seam — it
        // never touches the facility-click routing, so existing facility taps are unaffected. Fires
        // only when the STATIC docked ship is actually shown (dockRenderer.enabled — SetDocked
        // enables it; SetEmpty / the arrival slide disable it), so a tap during transit or the
        // arrival animation is ignored. World-tap safety mirrors FacilityClickHandler: gated by the
        // world-interaction lock, suppressed over UI, read through the unified Pointer.current
        // (touch-safe — CLIENT_RULE §10 rule 13), and rejected when the pointer moved past a small
        // tolerance since press (a camera pan that began on the ship).
        private void TryHandleDockedShipTap()
        {
            // Not showing the static docked ship (empty / mid-slide) — nothing tappable.
            if (dockRenderer == null || !dockRenderer.enabled)
            {
                shipPressed = false;
                return;
            }
            // World interaction locked (dialogue / build placement / cinematic) — no world tap.
            if (input != null && input.IsWorldInteractionBlocked.Value)
            {
                shipPressed = false;
                return;
            }

            // Pointer.current is the unified primary pointer (Mouse in the editor Game view,
            // Touchscreen on device / Simulator). Touch is NOT synthesized onto Mouse.current, so a
            // mouse-only read would miss every touch tap.
            Pointer pointer = Pointer.current;
            if (pointer == null)
            {
                return;
            }

            if (pointer.press.wasPressedThisFrame)
            {
                Vector2 screen = pointer.position.ReadValue();
                shipPressScreenPos = screen;
                shipPressed = !IsPointerOverUi(screen) && IsPointerOverShip(screen);
            }
            else if (pointer.press.wasReleasedThisFrame)
            {
                if (shipPressed)
                {
                    Vector2 screen = pointer.position.ReadValue();
                    bool moved = (screen - shipPressScreenPos).sqrMagnitude
                        > TapMoveTolerancePx * TapMoveTolerancePx;
                    if (!moved && !IsPointerOverUi(screen) && IsPointerOverShip(screen))
                    {
                        OpenFleetForDockedShip();
                    }
                }
                shipPressed = false;
            }
        }

        // True when the pointer is over a UI Toolkit panel or a UGUI object — suppresses starting a
        // world tap (same two-source guard FacilityClickHandler uses).
        private bool IsPointerOverUi(Vector2 screenPos)
        {
            return UIToolkitHitTest.IsPointerOverUIToolkit(screenPos)
                || (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject());
        }

        // Two-phase sprite hit test against the docked ship, identical to FacilityClickHandler's tap
        // path: cheap AABB broad-phase (bounds.Contains) then the precise alpha-outline narrow-phase
        // (SpriteHitTest.Contains), which rejects taps on transparent corners of the bounding box.
        private bool IsPointerOverShip(Vector2 screenPos)
        {
            UnityEngine.Camera cam = MainCamera;
            if (cam == null || dockRenderer == null)
            {
                return false;
            }
            Vector2 worldPos = cam.ScreenToWorldPoint(screenPos);
            return dockRenderer.bounds.Contains(
                    new Vector3(worldPos.x, worldPos.y, dockRenderer.bounds.center.z))
                && SpriteHitTest.Contains(dockRenderer, worldPos);
        }

        // Open the fleet popup focused on the parked home fleet's ship. The docked visual represents
        // the primary fleet (fleet No FleetStore.FirstFleetIdx); focus its first assigned ship so the
        // popup opens on that ship's tab + selection. When the primary fleet has no ship assigned
        // (the dock visual is driven purely by fleet position), fall back to a focus-less open — the
        // popup then picks a sensible default (an accepted fallback per the wiring spec). The open is
        // deferred past the input flush so the opening tap can't leak into the popup backdrop.
        private void OpenFleetForDockedShip()
        {
            ShipId? focus = TryGetPrimaryFleetShipId(out ShipId shipId) ? shipId : (ShipId?)null;
            if (inputBoundary != null)
            {
                inputBoundary.ClaimWorldReleaseGesture();
                inputBoundary.OpenUiAfterInputFlush(() => fleetPopupFactory?.Open(focus));
            }
            else
            {
                fleetPopupFactory?.Open(focus);
            }
        }

        // The primary fleet's first assigned ship (the docked visual represents fleet
        // FleetStore.FirstFleetIdx parked at home). False when that fleet has no ship — the caller
        // then opens the popup without a focus.
        private bool TryGetPrimaryFleetShipId(out ShipId shipId)
        {
            shipId = default;
            if (fleetStore == null)
            {
                return false;
            }
            foreach (Ship ship in fleetStore.Ships)
            {
                if (ship.FleetIdx == FleetStore.FirstFleetIdx)
                {
                    shipId = ship.Id;
                    return true;
                }
            }
            return false;
        }

        // Lazily resolves the world camera, re-acquiring it when the cached reference is null
        // (including a destroyed camera's fake-null — see the mainCamera field for the additive-load
        // reason). Returns null only when no MainCamera-tagged camera exists; callers guard.
        private UnityEngine.Camera MainCamera
        {
            get
            {
                if (mainCamera == null)
                {
                    mainCamera = UnityEngine.Camera.main;
                }
                return mainCamera;
            }
        }

        // ── Cinematic override API (consumed by HomesteadMq1ArrivalCinematicRunner) ───────

        /// <summary>
        /// True when the dock is resolved and the primary fleet is parked at the home dock —
        /// i.e. the cinematic's "ship docked" precondition holds. Reuses the same predicate
        /// ApplyShipState uses to choose SetDocked (stationary + NearHome), plus the dock-resolved
        /// gate (positionsReady + dockRenderer + portKnown). Returns false until the dock spawns;
        /// the runner's pre-reveal WaitUntil covers that resolve race.
        /// </summary>
        public bool CanPlayDockedFleetArrivalCinematic()
        {
            if (!positionsReady || dockRenderer == null || !portKnown)
            {
                return false;
            }
            Fleet fleet = GetPrimaryFleet();
            // The SAME shared predicate the Ocean 귀항 button gates on, so "ship is docked
            // at home" means exactly one thing across the homestead arrival path and Ocean.
            return FleetDockStatus.IsDockedAtPort(fleet, homesteadPortX, homesteadPortY);
        }

        /// <summary>
        /// Dock-resolved docked world position (the camera SnapTo target). Exposes destWorldPos
        /// so the runner reuses the binder's dock resolution rather than re-deriving it.
        /// </summary>
        public Vector3 DockedShipWorldPos()
        {
            return destWorldPos;
        }

        /// <summary>
        /// Pre-reveal arm: hold the dock EMPTY (no docked-ship pop-in) until PlayAsync slides
        /// the ship in. From now Update() renders the override and never reaches ApplyShipState.
        /// </summary>
        public void ArmDockedFleetArrivalCinematic()
        {
            cinematicState = CinematicState.ArmedEmpty;
        }

        /// <summary>
        /// Plays the scripted slide-in: the ship slides from the at-sea start to the dock over
        /// <paramref name="approachSeconds"/> then settles for <paramref name="holdSeconds"/>,
        /// completing when TickArrival reaches Phase.Docked. <paramref name="ct"/> (the service
        /// CTS) force-ends to Docked AND cancels the awaiter on scene exit. Idempotently arms if
        /// the runner skipped the pre-reveal arm.
        /// </summary>
        public async UniTask PlayDockedFleetArrivalCinematicAsync(
            float approachSeconds, float holdSeconds, CancellationToken ct)
        {
            if (cinematicState != CinematicState.ArmedEmpty)
            {
                ArmDockedFleetArrivalCinematic();
            }
            cinematicApproachSeconds = approachSeconds;
            cinematicHoldSeconds = holdSeconds;
            // Cinematic start = the SAME fixed-cruise-speed lane as the real arrival, just sized
            // to the shorter cinematic window: ShipSpeed × (approach − decel/2) cells out (see
            // LaneStartWorldPos). Same cruise speed + same decel zone as the real arrival, so the
            // docking looks identical; only the cruise length is shorter.
            cinematicStartWorldPos = LaneStartWorldPos(approachSeconds);
            // Fake arrival = now + approach, so slideStart == now and the override is in Sliding
            // from the first tick (no Empty gap). Binder-local ONLY — never touches real fleet time.
            cinematicArrivalUnixSec =
                clock.GetUnixSecondsPrecise() + Mathf.Max(0.01f, approachSeconds);
            cinematicState = CinematicState.Playing;
            cinematicPlayTcs = new UniTaskCompletionSource();
            // Scene-exit cancel: force-end to Docked AND propagate the cancel (TrySetCanceled in
            // ForceEndCinematicToDocked) so RunReadyGateAsync's OCE branch is reached.
            cinematicCtReg = ct.Register(() => ForceEndCinematicToDocked(ct));
            await cinematicPlayTcs.Task;
        }

        /// <summary>Pre-reveal atomic-commit rollback helper: drop the override back to Docked
        /// (the fleet IS home) with no cancel. At rollback time the play has not started, so the
        /// TCS is still null and the ct registration is default — both completions are no-ops.</summary>
        public void DisarmCinematic()
        {
            cinematicState = CinematicState.None;
            animator?.SetDocked(dockRenderer);
            cinematicCtReg.Dispose();
            cinematicPlayTcs?.TrySetResult();
        }

        // Per-frame override driver while armed/playing. ArmedEmpty holds the dock empty;
        // Playing slides the moving ship in over cinematicApproachSeconds from
        // cinematicStartWorldPos (ShipSpeed × (approach − decel/2) cells out). Passing the SAME
        // config.ShipDecelerationSeconds as the real arrival makes the cruise speed and the decel
        // zone identical to a real homecoming — only the cruise length is shorter, so the docking
        // looks the same, just reached sooner. Ends on the natural Phase.Docked.
        private void TickCinematicOverride()
        {
            if (cinematicState == CinematicState.ArmedEmpty)
            {
                animator.SetEmpty(dockRenderer);
                return;
            }
            ShipApproachAnimator.Phase phase = animator.TickArrival(
                dockRenderer, cinematicStartWorldPos, destWorldPos,
                clock.GetUnixSecondsPrecise(), cinematicArrivalUnixSec,
                cinematicApproachSeconds, cinematicHoldSeconds,
                config.ShipDecelerationSeconds);
            if (phase == ShipApproachAnimator.Phase.Docked)
            {
                EndCinematicPlay();
            }
        }

        // Natural completion (TickArrival reached Phase.Docked): end as SUCCESS — resolve the
        // awaiter normally so RunReadyGateAsync proceeds to open the dialogue. Idempotent (guarded
        // on already-None; TrySetResult guards double-completion).
        private void EndCinematicPlay()
        {
            if (cinematicState == CinematicState.None)
            {
                return;
            }
            cinematicState = CinematicState.None;
            animator?.SetDocked(dockRenderer);
            cinematicCtReg.Dispose();
            cinematicPlayTcs?.TrySetResult();
        }

        // Skip path (user pressed the cinematic skip button): end as SUCCESS, exactly like a
        // natural Phase.Docked completion, but reached instantly from wherever the slide currently
        // is. Snaps the ship to docked (destroys the moving GO, enables the static dock sprite —
        // no residual cruise animation) and TrySetResult() so PlayDockedFleetArrivalCinematicAsync
        // returns normally → the pipeline proceeds → MainQuestFlowService.OpenStartDialogue() fires
        // (the SUCCESS path, NOT the scene-exit cancel). Mirrors EndCinematicPlay/
        // ForceEndCinematicToDocked exactly (guard on already-None, dispose the ct registration,
        // Try-complete) but resolves rather than cancels. Idempotent. Input-lock release is the
        // runner's responsibility — PlayAsync's finally ExitCinematicMode() releases the 6 blockers
        // once this resolves the awaiter, identical to the natural completion path.
        public void ForceEndCinematicAsSuccess()
        {
            if (cinematicState == CinematicState.None)
            {
                return;
            }
            cinematicState = CinematicState.None;
            animator?.SetDocked(dockRenderer);
            cinematicCtReg.Dispose();
            cinematicPlayTcs?.TrySetResult();
        }

        // Scene-exit cancel path: STILL SetDocked (visual-recovery promise, decision #8) but
        // TrySetCanceled(ct) so the OperationCanceledException propagates through PlayAsync →
        // pipeline.RunAsync → RunReadyGateAsync's OCE branch, which opens NO dialogue on the
        // now-Ocean scene. This is what makes that OCE branch live code, not dead code.
        private void ForceEndCinematicToDocked(CancellationToken ct)
        {
            if (cinematicState == CinematicState.None)
            {
                return;
            }
            cinematicState = CinematicState.None;
            animator?.SetDocked(dockRenderer);
            cinematicCtReg.Dispose();
            cinematicPlayTcs?.TrySetCanceled(ct);
        }

        // Releases the readiness token exactly once, after the first frame the dock is resolved
        // and ApplyShipState has run — see the shipToken field for why the client-computed
        // fallback arrival ETA and the moving-ship sprite are deliberately not waited on.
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
            // Last-resort net for a GameObject teardown mid-play. Complete the awaiter with
            // CANCELLATION (not success): on a Home→Ocean / forced-relogin scene unload, this
            // OnDestroy races HomesteadQuestEntryPoint.Dispose→OnHomesteadSceneExited→cts.Cancel
            // with NO guaranteed ordering. If OnDestroy wins and used TrySetResult, the synchronous
            // TCS continuation would resume PlayAsync→pipeline's post-loop ThrowIfCancellationRequested
            // BEFORE cts is cancelled → no throw → RunReadyGateAsync wrongly opens the MQ1 dialogue on
            // the now-Ocean scene (the exact AC-10 failure). TrySetCanceled() makes the in-flight-at-
            // teardown case deterministically cancel regardless of teardown order. On natural
            // Phase.Docked completion the TCS is already resolved, so this is a no-op there.
            cinematicCtReg.Dispose();
            cinematicPlayTcs?.TrySetCanceled();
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
                CmsPortRow port = cms.GetPort(PortNoHomestead.Value);
                if (port != null)
                {
                    homesteadPortX = port.PosX;
                    homesteadPortY = port.PosY;
                    portKnown = true;
                }
                else
                {
                    Debug.LogWarning(
                        $"[HomesteadShipArrivalBinder] CMS Port no {PortNoHomestead.Value} not found.");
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

                // Pre-warm the ocean tilemap so the first client-computed fallback arrival
                // doesn't pay the one-time ~300ms BFS inside the approach window.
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
            Vector3Int destCell = grid.WorldToCell(destWorldPos);
            // Per-cell world displacement along the dock lane (+cellX), via the scene grid service
            // (the binder is scene-scoped — no manual iso math, CLIENT_RULE §9). The grid is
            // affine, so this single delta scales to any (float) cell distance from the dock.
            laneDirWorld = grid.CellToWorld(new Vector3Int(destCell.x + 1, destCell.y, destCell.z))
                - grid.CellToWorld(destCell);
            laneDirWorld.z = 0f;
            // Real-arrival start: a FIXED-cruise-speed lane whose length is derived from
            // ShipSpeed × the slide window (see LaneStartWorldPos). With the default ShipSpeed=3
            // and ShipArrivalSeconds=20 this is 57.75 cells (the legacy 60 minus the decel
            // half-ramp) — what is preserved exactly is the cruise SPEED, now the explicit input,
            // not the legacy lane length.
            startWorldPos = LaneStartWorldPos(config.ShipArrivalSeconds);
            // Departure exit: the speed-derived mirror of the arrival start on the OPPOSITE
            // side of the dock (see LaneExitWorldPos) — so a ShipSpeed retune rescales both
            // lanes together and the departure leaves at the same fixed speed the arrival
            // enters with.
            exitWorldPos = LaneExitWorldPos(config.ShipArrivalSeconds);
            positionsReady = true;
            return true;
        }

        // Lane length (float cells) for a cruise+ramp slide of length slideSeconds at the fixed
        // ShipSpeed: cruise distance + the v↔0 ramp triangle's distance = ShipSpeed ×
        // (slide − ramp/2). The ramp (decel on arrival / the mirrored accel on departure) is
        // clamped to the slide length so the lane never goes negative (mirrors the animator's
        // r = clamp01(ramp/window)). Single source of the lane math for BOTH endpoints, so
        // arrival and departure speeds can never drift apart again.
        private float LaneCells(float slideSeconds)
        {
            float ramp = Mathf.Min(config.ShipDecelerationSeconds, slideSeconds);
            return config.ShipSpeed * (slideSeconds - ramp * 0.5f);
        }

        // World start position for a cruise-then-decelerate ARRIVAL of length slideSeconds —
        // LaneCells out on the +lane (sea) side. Both the real arrival (ShipArrivalSeconds) and
        // the cinematic (TutorialConfig seconds) call this, so they share the cruise speed and
        // the decel zone — the visible docking is identical, only the lane length differs.
        private Vector3 LaneStartWorldPos(float slideSeconds)
        {
            Vector3 pos = destWorldPos + LaneCells(slideSeconds) * laneDirWorld;
            pos.z = destWorldPos.z;
            return pos;
        }

        // World end position for an accelerate-then-cruise DEPARTURE of length slideSeconds —
        // the mirror of LaneStartWorldPos on the −lane (opposite) side, so the ship flows
        // through the dock in one direction. Same speed-derived length as the arrival lane:
        // retuning ShipSpeed rescales both, keeping the departure's on-screen speed identical
        // to the arrival's. z-pinned to the dock's plane (a grid-derived z would break
        // sort/occlusion vs. the arrival ship).
        private Vector3 LaneExitWorldPos(float slideSeconds)
        {
            Vector3 pos = destWorldPos - LaneCells(slideSeconds) * laneDirWorld;
            pos.z = destWorldPos.z;
            return pos;
        }

        // True when ocean tile (x,y) is at/near the homestead settlement (Port 1 dock).
        // The fleet rests at / targets a navigable DOCK TILE a couple cells off the port
        // marker (Ocean FindPortDockTile), not Port 1's exact coords, so "home" is proximity
        // to the port, not an exact match. Geometry is the shared OceanPortProximity primitive
        // (radius = CMS FS1.Cms.DockRadius, squared) so this and StoragePopupViewModel /
        // the Ocean 귀항 gate never disagree.
        private bool NearHome(int x, int y)
        {
            return OceanPortProximity.IsWithinDockRadius(x, y, homesteadPortX, homesteadPortY);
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
            // pos==target, EtaArrivalUnixSec==0 -> classified as home -> clears arrival -> docks)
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

            long eta = fleet.EtaArrivalUnixSec.Value;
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
            ComputeArrivalFromTilemapAsync(
                fleet.TargetPosX, fleet.TargetPosY, fleet.MoveStartUnixSec.Value,
                this.GetCancellationTokenOnDestroy()).Forget();
        }

        private async UniTaskVoid ComputeArrivalFromTilemapAsync(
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
                || fleet.MoveStartUnixSec.Value != moveStartSec)
            {
                return;
            }
            // Speed is the fleet's OWN per-fleet speed (avg member Knot × FleetSpeedPerKnot),
            // carried on the wire DTO by the authority (go server / localbackend). Using the DTO
            // Speed — not a flat constant — keeps this local fallback's arrival on the SAME speed
            // the authority's EtaArrivalUnixSec was computed from, so the two agree. A 0-speed
            // (shipless) fleet cannot sail and reports no local arrival; the authority drives it.
            float speed = (float)fleet.Speed;
            if (speed <= 0f)
            {
                return;
            }
            FleetMovementResult result = FleetMovementCalculator.Calculate(
                fleet, speed, tilemap, clock.GetUnixSec());
            if (result.PathLength <= 0f)
            {
                return;
            }
            // T = leg start + ceil(fullPathLength / speed) — matches the EtaArrivalUnixSec math the
            // authority uses, so the client-computed fallback agrees with an authority-reported eta.
            arrivalUnixSec = moveStartSec + Math.Ceiling(result.PathLength / speed);
            hasArrival = true;
        }
    }
}
