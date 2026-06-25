using System;
using UnityEngine;
using FS1.Game.World.Coords;
using UnityObject = UnityEngine.Object;

namespace FS1.Game.World.Homestead
{
    /// <summary>
    /// Fleet-agnostic, world-space, absolute-time driver for the dock-ship transition
    /// visuals: a ship sailing IN to the dock (<see cref="TickArrival"/>) and OUT of it
    /// (<see cref="TickDeparture"/>). Owns a temporary moving-ship GameObject and toggles
    /// the docked ship's SpriteRenderer based on server-aligned absolute time.
    ///
    /// It knows nothing about fleets, the camera, or the grid — callers pass world
    /// positions and absolute timestamps. That keeps it usable by BOTH the live
    /// <see cref="HomesteadShipArrivalBinder"/> (scene-scoped) and the dev shipani cheat
    /// (a persistent singleton that cannot inject the scene-scoped grid service), and lets
    /// every visual phase be a pure function of (now, anchor, window, hold) — correct across
    /// app background/pause, since callers feed it an OS-wall-clock-based "now".
    ///
    /// Both transitions share one easing/lerp kernel (<see cref="SlidePhase"/>) and run a
    /// brief dock hold that bridges the moving↔static sprite swap: arrival holds the MOVING
    /// ship at the dock after sliding in, departure holds the STATIC dock before sliding out.
    ///
    /// Occlusion: the cloud tilemap renders on the <c>CloudOverlay</c> layer which now sits
    /// BELOW <see cref="SortingLayerUtil.GameplayYSort"/> (a documented Y-sort exception, so
    /// facilities always draw above the cloud). The moving ship's sorting is keyed on the cloud
    /// overlap of its sprite with any cloud cell (see <see cref="MovingShipOverlapsCloud"/>): while
    /// any part overlaps cloud it sits on <c>CloudOverlay</c> below the cloud so it stays hidden
    /// ("emerges from the clouds"); once fully clear (incl. the dock pocket) it moves to
    /// <c>GameplayYSort</c> above the dock/pier.
    /// The static docked ship is a normal GameplayYSort facility.
    /// </summary>
    public sealed class ShipApproachAnimator : IDisposable
    {
        /// <summary>
        /// Fixed lane length (cells along +cellX of the dock's grid row) used ONLY by the dev
        /// shipani cheat's preview slide. The live HomesteadShipArrivalBinder no longer uses
        /// this: its arrival AND departure lanes are derived from the fixed cruise speed
        /// (IHomesteadShipArrivalConfig.ShipSpeed × window, see the binder's LaneStartWorldPos),
        /// so retuning ShipSpeed automatically rescales both live lanes while this cheat-only
        /// constant stays put. Arrival enters from +offset; departure exits to −offset.
        /// </summary>
        public const int StartCellOffsetX = 60;

        public enum Phase
        {
            Empty,     // outside the window — dock empty, no moving ship
            Sliding,   // moving ship in transit along the lane (either direction)
            Holding,   // brief settle hold with the moving ship pinned at the dock (arrival)
            Docked,    // static docked ship shown, no moving ship
        }

        private const string MovingShipName = "ShipApproachMovingShip";

        // Position-dependent occlusion for the moving ship (see class doc). The cloud renders on
        // CloudOverlay BELOW GameplayYSort; clouded sea and the cleared dock pocket are spatially
        // disjoint, so the ship's layer is keyed on whether its SPRITE overlaps any cloud cell:
        //   - While any part overlaps cloud: CloudOverlay, order below the cloud tilemap's (0) →
        //     the cloud occludes the ship ("emerges from the clouds"). Stays below until the whole
        //     hull (incl. the overhanging stern) clears the cloud — a single-cell test would pop
        //     the stern above the cloud at the edge.
        //   - Once fully over cleared cells (incl. the dock pocket): GameplayYSort, order above the
        //     dock/pier facilities (0) → the ship sits on top of the dock.
        private const int MovingShipSeaSortingOrder = -10;
        private const int MovingShipDockSortingOrder = 1;

        private Sprite movingSprite;

        // Optional pennant-wave controller for the moving ship (see SetMovingController).
        private RuntimeAnimatorController movingController;

        private GameObject movingShip;

        // Optional injected "is this world position clouded?" predicate (for unit tests). When
        // null, the animator lazily finds + caches the scene's HomesteadCloudOverlayController.
        private Func<Vector3, bool> cloudQuery;
        private HomesteadCloudOverlayController cloudOverlay;
        private bool cloudOverlayResolved;

        // Cruise-then-decelerate arrival state. arrivalDecelFraction is the fraction of the slide
        // window spent decelerating (decel/approach), refreshed each frame in TickArrival; the
        // cached delegate wraps CruiseDecelFraction reading that field, so SlidePhase's per-frame
        // ease call allocates nothing (the closure is built once, here in the ctor).
        private float arrivalDecelFraction;
        private readonly Func<float, float> cruiseDecelEaseCached;

        // Accelerate-then-cruise departure state — the exact time-mirror of the arrival profile:
        // the ship accelerates 0→cruise over the FIRST departAccelFraction of the window, then
        // holds cruise speed out to sea. Mirroring f(t) = 1 - CruiseDecelFraction(1 - t, r) keeps
        // a single source of truth for the motion math (same cruise speed, same ramp shape), so
        // departures leave the dock exactly as arrivals enter it, just reversed.
        private float departAccelFraction;
        private readonly Func<float, float> accelCruiseEaseCached;

        public ShipApproachAnimator()
        {
            cruiseDecelEaseCached = t => CruiseDecelFraction(t, arrivalDecelFraction);
            accelCruiseEaseCached = t => 1f - CruiseDecelFraction(1f - t, departAccelFraction);
        }

        /// <summary>
        /// The sprite for the temporary moving ship. May be assigned AFTER construction —
        /// the binder creates the animator immediately (so the static docked/empty dock
        /// states work from the first frame, without waiting on an async sprite load) and
        /// sets this once <c>Facility_Ship_2</c> finishes loading. The slide animation
        /// no-ops until it is set.
        /// </summary>
        public void SetMovingSprite(Sprite sprite)
        {
            movingSprite = sprite;
        }

        /// <summary>
        /// Optional pennant-wave Animator controller for the temporary moving ship.
        /// Like <see cref="SetMovingSprite"/> it may be assigned AFTER construction
        /// (the binder loads it async). The looping clip swaps full-canvas frames with
        /// the same size/pivot/PPU as the static sprite, so the slide/sorting logic
        /// (single SpriteRenderer) is untouched. A missing controller simply means a
        /// static (non-waving) moving ship — never an error.
        /// </summary>
        public void SetMovingController(RuntimeAnimatorController controller)
        {
            movingController = controller;
            // The moving ship may already exist (the controller load can finish
            // mid-slide), so attach now as well as at creation time.
            AttachMovingAnimatorIfReady();
        }

        /// <summary>Optional test hook: overrides the cloud lookup with a predicate. When null the
        /// animator lazily finds the scene <see cref="HomesteadCloudOverlayController"/>.</summary>
        public void SetCloudQuery(Func<Vector3, bool> isCloudedAt)
        {
            cloudQuery = isCloudedAt;
        }

        /// <summary>
        /// Drive an inbound (homecoming) leg by absolute time and return the current phase.
        /// Sequence: empty → slide-in (ease-out) → brief settle hold of the moving ship at
        /// the dock → static docked. All times are server-aligned Unix seconds (sub-second).
        /// <paramref name="approachSeconds"/> is the slide-in window ending at
        /// <paramref name="arrivalUnixSeconds"/>; <paramref name="holdSeconds"/> is the
        /// post-arrival settle that bridges the moving→static sprite swap. Idempotent — safe
        /// to call every frame; only mutates what the phase requires.
        /// </summary>
        public Phase TickArrival(
            SpriteRenderer dockRenderer,
            Vector3 atSeaWorldPos,
            Vector3 dockWorldPos,
            double nowUnixSeconds,
            double arrivalUnixSeconds,
            float approachSeconds,
            float holdSeconds,
            float decelerationSeconds = 0f)
        {
            float approach = Mathf.Max(0.01f, approachSeconds);
            float hold = Mathf.Max(0f, holdSeconds);
            double slideStart = arrivalUnixSeconds - approach;

            if (nowUnixSeconds < slideStart)
            {
                SetEmpty(dockRenderer);
                return Phase.Empty;
            }
            if (nowUnixSeconds < arrivalUnixSeconds)
            {
                // Slide in: dock hidden, moving ship moves from the at-sea start to the dock.
                // When decelerationSeconds > 0 the motion is cruise-then-decelerate: the ship
                // holds a CONSTANT cruise speed, then eases linearly to a stop over the last
                // decelerationSeconds at the dock. Both the real arrival and the MQ1 tutorial pass
                // the same decelerationSeconds, so — with the same cruise speed set by the lane
                // length the caller chose — the visible docking (the decel zone) is identical;
                // only the cruise length differs. The decel FRACTION of normalized time is
                // decel/approach; a cached delegate avoids a per-frame allocation. Callers that
                // pass 0 (the dev shipani cheat) keep the legacy full-lane EaseOut.
                Func<float, float> ease;
                if (decelerationSeconds > 0f)
                {
                    arrivalDecelFraction = Mathf.Clamp01(decelerationSeconds / approach);
                    ease = cruiseDecelEaseCached;
                }
                else
                {
                    ease = EaseOut;
                }
                SlidePhase(dockRenderer, atSeaWorldPos, dockWorldPos,
                    nowUnixSeconds, slideStart, approach, ease);
                return Phase.Sliding;
            }
            if (nowUnixSeconds < arrivalUnixSeconds + hold)
            {
                // Settle hold: the MOVING ship is pinned at the dock (the dock's static
                // sprite stays hidden), bridging the moving→static swap with a brief pause.
                // Guard on movingShip != null — the sprite loads async, so it may not exist
                // yet; until then nothing is shown and the dock stays hidden.
                SetDockVisible(dockRenderer, false);
                EnsureMovingShip();
                if (movingShip != null)
                {
                    movingShip.transform.position = dockWorldPos;
                    SetMovingShipSorting(atDock: !MovingShipOverlapsCloud());
                }
                return Phase.Holding;
            }
            SetDocked(dockRenderer);
            return Phase.Docked;
        }

        /// <summary>
        /// Drive an outbound (just-departed-home) leg by absolute time and return the current
        /// phase. Sequence: static docked hold → slide-out (ease-in) → empty.
        /// <paramref name="departUnixSeconds"/> is the leg start (the fleet's MoveStartUnixSec,
        /// server-aligned Unix seconds); <paramref name="holdSeconds"/> is the pre-exit
        /// settle that mirrors the arrival hold; <paramref name="exitSeconds"/> is the
        /// slide-out window. Idempotent — safe to call every frame.
        /// </summary>
        public Phase TickDeparture(
            SpriteRenderer dockRenderer,
            Vector3 dockWorldPos,
            Vector3 atSeaWorldPos,
            double nowUnixSeconds,
            double departUnixSeconds,
            float exitSeconds,
            float holdSeconds,
            float accelerationSeconds = 0f)
        {
            float exit = Mathf.Max(0.01f, exitSeconds);
            float hold = Mathf.Max(0f, holdSeconds);
            double slideStart = departUnixSeconds + hold;

            if (nowUnixSeconds < slideStart)
            {
                // Pre-exit hold (and the safe state for now < departUnixSeconds): static
                // docked ship shown, no moving ship — mirrors the arrival settle hold.
                SetDocked(dockRenderer);
                return Phase.Docked;
            }
            if (nowUnixSeconds < slideStart + exit)
            {
                // Slide out: dock hidden, moving ship moves from the dock to the at-sea end.
                // When accelerationSeconds > 0 the motion is the exact mirror of the arrival:
                // accelerate 0→cruise over the first accelerationSeconds, then hold the constant
                // cruise speed out — so with a speed-derived exit lane the departure leaves at the
                // SAME fixed ship speed the arrival enters with. Callers that pass 0 (the dev
                // shipani cheat) keep the legacy full-lane EaseIn.
                Func<float, float> ease;
                if (accelerationSeconds > 0f)
                {
                    departAccelFraction = Mathf.Clamp01(accelerationSeconds / exit);
                    ease = accelCruiseEaseCached;
                }
                else
                {
                    ease = EaseIn;
                }
                SlidePhase(dockRenderer, dockWorldPos, atSeaWorldPos,
                    nowUnixSeconds, slideStart, exit, ease);
                return Phase.Sliding;
            }
            SetEmpty(dockRenderer);
            return Phase.Empty;
        }

        /// <summary>Dock ship shown, moving ship removed (fleet home / arrived).</summary>
        public void SetDocked(SpriteRenderer dockRenderer)
        {
            DestroyMovingShip();
            SetDockVisible(dockRenderer, true);
        }

        /// <summary>Dock empty, moving ship removed (fleet away / not yet in window).</summary>
        public void SetEmpty(SpriteRenderer dockRenderer)
        {
            DestroyMovingShip();
            SetDockVisible(dockRenderer, false);
        }

        public void Dispose()
        {
            DestroyMovingShip();
        }

        // Shared in-transit frame for both directions: hide the dock and place the moving
        // ship at the eased position along [from, to]. The whole feature's correctness is
        // "phase = pure function of wall-clock time", so this single t/clamp/lerp/ease kernel
        // is the one place that math lives — TickArrival and TickDeparture differ only in
        // their from/to, easing, and the phases that bracket this slide. now and slideStart
        // are server-aligned Unix seconds; slideSeconds is the window length. Guard on
        // movingShip != null: the sprite loads async (EnsureMovingShip no-ops until it is
        // set), so the slide simply shows no ship — the dock stays hidden — during that window.
        private void SlidePhase(
            SpriteRenderer dockRenderer,
            Vector3 from,
            Vector3 to,
            double nowUnixSeconds,
            double slideStartUnixSeconds,
            float slideSeconds,
            Func<float, float> ease)
        {
            SetDockVisible(dockRenderer, false);
            EnsureMovingShip();
            if (movingShip == null)
            {
                return;
            }
            float t = (float)((nowUnixSeconds - slideStartUnixSeconds) / slideSeconds);
            Vector3 pos = Vector3.LerpUnclamped(from, to, ease(t));
            movingShip.transform.position = pos;
            // Below the cloud while any part of the hull still overlaps clouded sea (hidden,
            // "emerges"); above the dock once the whole sprite is over cleared cells.
            SetMovingShipSorting(atDock: !MovingShipOverlapsCloud());
        }

        // Lane fraction [0,1] covered at normalized slide time t for a cruise-then-decelerate
        // motion: a CONSTANT cruise speed for the first (1-r) of the window, then a linear
        // deceleration to a full stop over the last r = decelFrac of the window. Derivation
        // (v = cruise speed, T = window): cruise distance Dc = v·T·(1-r); decel distance
        // Dd = v·T·r/2 (area of the v→0 velocity triangle over time r·T); total lane
        // D = v·T·(1 - r/2), so the normalizer denom = 1 - r/2. Velocity is continuous at the
        // handoff (both branches = v there) and reaches exactly 0 at the dock — a smooth
        // glide-to-stop. r is clamped to [0,1]; r=0 → pure linear cruise, r=1 → pure EaseOut
        // (1-(1-t)²), so this generalizes the old ease-out as the full-window-decel special case.
        public static float CruiseDecelFraction(float t, float decelFrac)
        {
            float clampedT = Mathf.Clamp01(t);
            float r = Mathf.Clamp01(decelFrac);
            float denom = 1f - r * 0.5f;   // = D / (v·T); always ≥ 0.5, never zero
            float cruiseEnd = 1f - r;
            if (clampedT <= cruiseEnd)
            {
                return clampedT / denom;
            }
            float tau = clampedT - cruiseEnd;                 // time into the decel phase
            float decelTravel = tau * (1f - tau / (2f * r));  // normalized by v·T
            return ((1f - r) + decelTravel) / denom;
        }

        // Ease-out (decelerate into the dock) for a natural docking arrival.
        private static float EaseOut(float t)
        {
            float c = Mathf.Clamp01(t);
            return 1f - (1f - c) * (1f - c);
        }

        // Ease-in (accelerate away from the dock) for a natural departure pull-away.
        private static float EaseIn(float t)
        {
            float c = Mathf.Clamp01(t);
            return c * c;
        }

        private void EnsureMovingShip()
        {
            // No-op until the sprite is assigned (the binder loads it async). Until then
            // the slide simply shows no moving ship — the dock stays hidden — for the
            // brief load window.
            if (movingShip != null || movingSprite == null)
            {
                return;
            }
            movingShip = new GameObject(MovingShipName);
            SpriteRenderer sr = movingShip.AddComponent<SpriteRenderer>();
            sr.sprite = movingSprite;
            sr.spriteSortPoint = SpriteSortPoint.Pivot;
            // Default to the at-sea (below-cloud) layer; SlidePhase/Holding override per-frame
            // via SetMovingShipSorting based on proximity to the dock.
            SetMovingShipSorting(atDock: false);
            AttachMovingAnimatorIfReady();
        }

        // Adds the pennant Animator to the moving ship once BOTH the GameObject and the
        // controller exist. Idempotent — reachable from EnsureMovingShip (GO created after
        // the controller loaded) and from SetMovingController (controller load finished
        // after the GO was created mid-slide); whichever happens last does the attach.
        private void AttachMovingAnimatorIfReady()
        {
            if (movingShip == null || movingController == null)
            {
                return;
            }
            Animator animator = movingShip.GetComponent<Animator>();
            if (animator == null)
            {
                animator = movingShip.AddComponent<Animator>();
            }
            animator.runtimeAnimatorController = movingController;
        }

        // Sets the moving ship's layer/order by whether it is at the dock (cleared pocket) or at
        // sea. See the class-doc "Occlusion" note and the MovingShip*SortingOrder constants.
        private void SetMovingShipSorting(bool atDock)
        {
            if (movingShip == null)
            {
                return;
            }
            SpriteRenderer sr = movingShip.GetComponent<SpriteRenderer>();
            if (sr == null)
            {
                return;
            }
            if (atDock)
            {
                sr.sortingLayerName = SortingLayerUtil.GameplayYSort;
                sr.sortingOrder = MovingShipDockSortingOrder;
            }
            else
            {
                sr.sortingLayerName = SortingLayerUtil.CloudOverlay;
                sr.sortingOrder = MovingShipSeaSortingOrder;
            }
        }

        // Whether the moving ship's sprite currently overlaps a cloud tile. Samples the sprite
        // bounds (center + 4 AABB corners) so the ship stays below the cloud while ANY part still
        // overhangs clouded sea — a single anchor-cell test would pop the overhanging stern above
        // the cloud at the edge. Must be called after the ship's transform.position is set.
        private bool MovingShipOverlapsCloud()
        {
            if (movingShip == null)
            {
                return false;
            }
            SpriteRenderer sr = movingShip.GetComponent<SpriteRenderer>();
            if (sr == null)
            {
                return false;
            }
            Bounds b = sr.bounds;
            float z = b.center.z;
            return IsCloudedAt(b.center)
                || IsCloudedAt(new Vector3(b.min.x, b.min.y, z))
                || IsCloudedAt(new Vector3(b.min.x, b.max.y, z))
                || IsCloudedAt(new Vector3(b.max.x, b.min.y, z))
                || IsCloudedAt(new Vector3(b.max.x, b.max.y, z));
        }

        // Whether a single world point is over a cloud tile. Uses the injected query if set, else a
        // lazily-cached scene HomesteadCloudOverlayController. Degrades to "not clouded" if neither
        // is available — never throws.
        private bool IsCloudedAt(Vector3 worldPos)
        {
            if (cloudQuery != null)
            {
                return cloudQuery(worldPos);
            }
            if (!cloudOverlayResolved)
            {
                cloudOverlay = UnityObject.FindAnyObjectByType<HomesteadCloudOverlayController>();
                cloudOverlayResolved = true;
            }
            return cloudOverlay != null && cloudOverlay.IsWorldPositionClouded(worldPos);
        }

        private void DestroyMovingShip()
        {
            if (movingShip != null)
            {
                UnityObject.Destroy(movingShip);
            }
            movingShip = null;
        }

        private static void SetDockVisible(SpriteRenderer dockRenderer, bool visible)
        {
            // Idempotent + fake-null safe (the dock facility may be despawned on reload).
            if (dockRenderer != null && dockRenderer.enabled != visible)
            {
                dockRenderer.enabled = visible;
            }
        }
    }
}
