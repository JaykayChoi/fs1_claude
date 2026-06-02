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
    /// Occlusion: the moving ship renders on the <see cref="SortingLayerUtil.GameplayYSort"/>
    /// layer, BELOW the CloudOverlay layer the cloud tilemap uses, so clouds draw over it
    /// automatically (it "emerges from the clouds" as it nears the cleared dock) — no
    /// mask or shader required.
    /// </summary>
    public sealed class ShipApproachAnimator : IDisposable
    {
        /// <summary>
        /// Tiles further out along +cellX (same grid row) of the dock that the slide
        /// starts/ends at. Shared by the binder and the shipani cheat so the slide
        /// distance — and thus the on-screen speed for a given window duration — cannot
        /// drift between the two callers. Arrival starts +StartCellOffsetX out and slides
        /// IN to the dock; departure slides OUT to −StartCellOffsetX (the opposite side, so
        /// the ship flows through the dock in one direction).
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

        private Sprite movingSprite;

        private GameObject movingShip;

        public ShipApproachAnimator()
        {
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
            float holdSeconds)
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
                // Slide in: dock hidden, moving ship eased from the at-sea start to the dock.
                SlidePhase(dockRenderer, atSeaWorldPos, dockWorldPos,
                    nowUnixSeconds, slideStart, approach, EaseOut);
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
                }
                return Phase.Holding;
            }
            SetDocked(dockRenderer);
            return Phase.Docked;
        }

        /// <summary>
        /// Drive an outbound (just-departed-home) leg by absolute time and return the current
        /// phase. Sequence: static docked hold → slide-out (ease-in) → empty.
        /// <paramref name="departUnixSeconds"/> is the leg start (the fleet's MoveStartUs,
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
            float holdSeconds)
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
                // Slide out: dock hidden, moving ship eased from the dock to the at-sea end.
                SlidePhase(dockRenderer, dockWorldPos, atSeaWorldPos,
                    nowUnixSeconds, slideStart, exit, EaseIn);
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
            movingShip.transform.position = Vector3.LerpUnclamped(from, to, ease(t));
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
            sr.sortingLayerName = SortingLayerUtil.GameplayYSort;
            sr.spriteSortPoint = SpriteSortPoint.Pivot;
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
