using System.Collections.Generic;
using FS1.Core.Ocean;
using UnityEngine;

namespace FS1.Game.Ocean
{
    /// <summary>
    /// The ship follows waypoints set via SetPath() using 8-direction deltas
    /// and free continuous advance (no collision sliding — the pathfinder is
    /// the authority on a traversable corridor between waypoints). A
    /// continuous visual heading (VisualHeadingDeg) is derived from each
    /// frame's actual move delta so the renderer can rotate the top-down
    /// sprite smoothly. No direct input handling — clicks are routed through
    /// OceanCamera.OnWorldTileClicked.
    /// </summary>
    public sealed class ShipController : MonoBehaviour
    {
        // 8-direction deltas: N, NE, E, SE, S, SW, W, NW (same order as heading8 0..7).
        private static readonly int[] XDeltas = { 0, 1, 1, 1, 0, -1, -1, -1 };
        private static readonly int[] YDeltas = { -1, -1, 0, 1, 1, 1, 0, -1 };

        private OceanCollision collision;
        private float currentSpeed;

        private Vector2 position;
        private int heading8 = -1;
        private float visualHeadingDeg;

        private List<Vector2> waypoints;
        private int waypointIdx;
        private bool hadWaypoints;

        public event System.Action PathCompleted;

        public Vector2 Position => position;
        public float VisualHeadingDeg => visualHeadingDeg;

        // Sprite dimensions in tiles — visual only. The logical footprint is
        // a single tile (matching `OceanCollision.IsBlocked` and the
        // pathfinder's IsNavigable); these constants are consumed by
        // ShipRenderer (sprite quad size) and OceanCamera (sprite-centred
        // framing) to draw the larger ship icon over the 1-tile position.
        public const int Width = 2;
        public const int Height = 1;

        public void Init(
            Vector2 startPosition,
            OceanCollision col,
            float initialSpeed)
        {
            position = startPosition;
            collision = col;
            currentSpeed = initialSpeed;
        }

        // Updated whenever a new FleetTarget/FleetStatus/FleetArrive response
        // arrives in OceanSceneManager.ApplyFleetMovement. The server is the
        // sole authority on fleet speed; the client only mirrors it for
        // per-frame motion. No interpolation across changes — the per-frame
        // movement step picks up the new value on the next Update tick.
        public void SetSpeed(float speed)
        {
            currentSpeed = speed;
        }

        // Allows OceanSceneManager to teleport the ship to a server-derived
        // current position (e.g. resuming a mid-flight fleet on scene entry,
        // or applying a FleetTarget response while user-drag has paused the
        // camera). Re-initialising via Init is not appropriate because the
        // collision binding must stay intact.
        public void SetPosition(Vector2 pos)
        {
            position = pos;
        }

        public void SetPath(List<Vector2> path)
        {
            waypoints = path;
            waypointIdx = 0;
            hadWaypoints = path != null && path.Count > 0;

            if (!hadWaypoints)
            {
                heading8 = -1;
            }
            else
            {
                SetHeadingToward(path[0]);
            }
        }

        private void Update()
        {
            if (collision == null) return;
            UpdateMovement();
        }

        private void UpdateMovement()
        {
            if (waypoints == null || waypointIdx >= waypoints.Count)
            {
                heading8 = -1;
                if (hadWaypoints)
                {
                    hadWaypoints = false;
                    PathCompleted?.Invoke();
                }
                return;
            }

            // Skip any already-reached waypoints in a single frame so there is no
            // one-frame pause each time the ship advances along its path.
            Vector2 target = Vector2.zero;
            while (waypointIdx < waypoints.Count)
            {
                target = waypoints[waypointIdx];
                SetHeadingToward(target);
                if (heading8 >= 0) break;
                waypointIdx++;
            }

            if (waypointIdx >= waypoints.Count || heading8 < 0)
            {
                heading8 = -1;
                return;
            }

            float speed = currentSpeed;
            if (speed <= 0f) return;

            float xD = XDeltas[heading8];
            float yD = YDeltas[heading8];
            bool isDiagonal = xD != 0f && yD != 0f;
            float multiplier = speed * Time.deltaTime / (isDiagonal ? Mathf.Sqrt(2f) : 1f);

            // Simple free advance — no coast sliding. Pathfinder is the
            // authority on a traversable corridor between waypoints, and the
            // ship's 1-tile logical footprint matches the pathfinder's single-
            // tile IsNavigable check, so collision-aware sliding is no longer
            // required. If something ever does place the ship on a land tile
            // (server drift, focus-resume calculation), defences upstream snap
            // it back; we don't try to recover here mid-step.
            position = new Vector2(
                position.x + xD * multiplier,
                position.y + yD * multiplier);

            position.x = WrapX(position.x);

            // Visual heading from commanded 8-direction delta. World coords:
            // +x = east, +y = south (worldY increases downward on screen).
            // Atan2(xD, -yD) returns 0 for north (yD<0), 90 for east, 180 for south, -90 for west.
            // Using xD/yD instead of (position - prev) keeps the heading update
            // independent of per-frame distance: at low speeds the frame delta
            // shrinks below any threshold, but xD/yD remain the snapped ±1/0
            // values from heading8, so the sprite always faces the way it's moving.
            visualHeadingDeg = Mathf.Atan2(xD, -yD) * Mathf.Rad2Deg;

            float dist = Vector2.Distance(
                new Vector2(WrapX(position.x), position.y),
                new Vector2(WrapX(target.x), target.y));

            if (dist < 0.5f)
            {
                waypointIdx++;
            }
        }

        private void SetHeadingToward(Vector2 target)
        {
            float dx = OceanCoordConverter.GetWrapAround(position.x, target.x);
            float dy = target.y - position.y;

            if (Mathf.Abs(dx) < 0.1f && Mathf.Abs(dy) < 0.1f)
            {
                heading8 = -1;
                return;
            }

            float angle = Mathf.Atan2(-dy, dx) * Mathf.Rad2Deg;
            if (angle < 0f) angle += 360f;

            if (angle >= 337.5f || angle < 22.5f) heading8 = 2;     // E
            else if (angle < 67.5f) heading8 = 1;                   // NE
            else if (angle < 112.5f) heading8 = 0;                  // N
            else if (angle < 157.5f) heading8 = 7;                  // NW
            else if (angle < 202.5f) heading8 = 6;                  // W
            else if (angle < 247.5f) heading8 = 5;                  // SW
            else if (angle < 292.5f) heading8 = 4;                  // S
            else heading8 = 3;                                      // SE
        }

        private static float WrapX(float x)
        {
            x = x % WorldTilemapData.Columns;
            if (x < 0f) x += WorldTilemapData.Columns;
            return x;
        }

    }
}
