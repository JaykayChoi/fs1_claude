using System;
using UnityEngine;
using FS1.Game.World.Coords;
using UnityObject = UnityEngine.Object;

namespace FS1.Game.World.Homestead
{
    /// <summary>
    /// Fleet-agnostic, world-space, absolute-time driver for the "ship sails in to the
    /// dock" visual. Owns a temporary moving-ship GameObject and toggles the docked
    /// ship's SpriteRenderer based on a server-aligned arrival time.
    ///
    /// It knows nothing about fleets, the camera, or the grid — callers pass world
    /// positions and an absolute arrival timestamp. That keeps it usable by BOTH the
    /// live <see cref="HomesteadShipArrivalBinder"/> (scene-scoped) and the dev shipani
    /// cheat (a persistent singleton that cannot inject the scene-scoped grid service),
    /// and lets the visual phase be a pure function of (now, arrival, window) — correct
    /// across app background/pause, since callers feed it an OS-wall-clock-based "now".
    ///
    /// Occlusion: the moving ship renders on the <see cref="SortingLayerUtil.GameplayYSort"/>
    /// layer, BELOW the CloudOverlay layer the cloud tilemap uses, so clouds draw over it
    /// automatically (it "emerges from the clouds" as it nears the cleared dock) — no
    /// mask or shader required.
    /// </summary>
    public sealed class ShipApproachAnimator : IDisposable
    {
        /// <summary>
        /// Tiles further out along +cellX (same grid row) of the dock that the approach
        /// starts from. Shared by the binder and the shipani cheat so the approach
        /// distance — and thus the on-screen speed for a given window duration — cannot
        /// drift between the two callers.
        /// </summary>
        public const int StartCellOffsetX = 60;

        public enum Phase
        {
            Empty,        // before the window — dock empty, ship still "at sea"
            Approaching,  // within [arrival-window, arrival) — moving ship visible
            Docked,       // at/after arrival — static docked ship shown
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
        /// sets this once <c>Facility_Ship_2</c> finishes loading. The approach animation
        /// no-ops until it is set.
        /// </summary>
        public void SetMovingSprite(Sprite sprite)
        {
            movingSprite = sprite;
        }

        /// <summary>
        /// Drive an active homecoming leg by absolute time and return the current phase.
        /// <paramref name="nowUnixSeconds"/> and <paramref name="arrivalUnixSeconds"/> are
        /// server-aligned Unix seconds (sub-second); the window is
        /// <paramref name="windowSeconds"/>. Idempotent — safe to call every frame: it
        /// only mutates what the phase requires.
        /// </summary>
        public Phase Tick(
            SpriteRenderer dockRenderer,
            Vector3 startWorldPos,
            Vector3 destWorldPos,
            double nowUnixSeconds,
            double arrivalUnixSeconds,
            float windowSeconds)
        {
            float window = Mathf.Max(0.01f, windowSeconds);
            // t = 0 at the window start (ship at startWorldPos), 1 at arrival (dock).
            double t = (nowUnixSeconds - (arrivalUnixSeconds - window)) / window;

            if (t < 0.0)
            {
                SetEmpty(dockRenderer);
                return Phase.Empty;
            }
            if (t >= 1.0)
            {
                SetDocked(dockRenderer);
                return Phase.Docked;
            }

            // Approaching: dock hidden, moving ship at the eased lerp position.
            SetDockVisible(dockRenderer, false);
            EnsureMovingShip();
            if (movingShip != null)
            {
                // Ease-out (decelerate) for a natural docking arrival.
                float tf = (float)t;
                float eased = 1f - (1f - tf) * (1f - tf);
                movingShip.transform.position =
                    Vector3.LerpUnclamped(startWorldPos, destWorldPos, eased);
            }
            return Phase.Approaching;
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

        private void EnsureMovingShip()
        {
            // No-op until the sprite is assigned (the binder loads it async). Until then
            // the approach simply shows no moving ship — the dock stays hidden — for the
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
