using System.Collections.Generic;
using UnityEngine;

namespace FS1.Game.Ocean
{
    /// <summary>
    /// Port of worldPlayer.ts movement. The ship follows waypoints set via SetPath()
    /// using 8-direction deltas and reference-parity collision sliding. A continuous
    /// visual heading (VisualHeadingDeg) is derived from each frame's actual move delta
    /// so the renderer can rotate the top-down sprite smoothly.
    /// No direct input handling — clicks are routed through OceanCamera.OnWorldTileClicked.
    /// </summary>
    public sealed class ShipController : MonoBehaviour
    {
        // 8-direction deltas: N, NE, E, SE, S, SW, W, NW (same order as heading8 0..7).
        private static readonly int[] XDeltas = { 0, 1, 1, 1, 0, -1, -1, -1 };
        private static readonly int[] YDeltas = { -1, -1, 0, 1, 1, 1, 0, -1 };

        private OceanCollision collision;
        private IShipSpeedStrategy speedStrategy;

        private Vector2 position;
        private int heading8 = -1;
        private float visualHeadingDeg;
        private float blockedTimer;

        private List<Vector2> waypoints;
        private int waypointIdx;
        private bool hadWaypoints;

        public event System.Action PathCompleted;

        public Vector2 Position => position;
        public float VisualHeadingDeg => visualHeadingDeg;
        public const int Width = 2;
        public const int Height = 1;

        public void Init(
            Vector2 startPosition,
            OceanCollision col,
            IShipSpeedStrategy speed)
        {
            position = startPosition;
            collision = col;
            speedStrategy = speed;
        }

        public void SetPath(List<Vector2> path)
        {
            waypoints = path;
            waypointIdx = 0;
            blockedTimer = 0f;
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
                blockedTimer = 0f;
            }

            if (waypointIdx >= waypoints.Count || heading8 < 0)
            {
                heading8 = -1;
                return;
            }

            float speed = speedStrategy.GetSpeed(position, heading8);
            if (speed <= 0f) return;

            float xD = XDeltas[heading8];
            float yD = YDeltas[heading8];
            bool isDiagonal = xD != 0f && yD != 0f;
            float multiplier = speed * Time.deltaTime / (isDiagonal ? Mathf.Sqrt(2f) : 1f);

            Vector2 prev = position;

            if (!isDiagonal)
            {
                position = CalculateDestination(position, xD, yD, multiplier, collision.IsBlocked);
            }
            else
            {
                Vector2 midPos = CalculateDestination(position, xD, 0f, multiplier, collision.IsBlocked);
                position = CalculateDestination(midPos, 0f, yD, multiplier, collision.IsBlocked);
            }

            position.x = WrapX(position.x);

            // Continuous visual heading from actual move delta.
            // World coords: +x = east, +y = south (worldY increases downward on screen).
            // Atan2(dx, -dy) returns 0 for north (dy<0), 90 for east, 180 for south, -90 for west.
            Vector2 moveDelta = new Vector2(
                OceanCoordConverter.GetWrapAround(prev.x, position.x),
                position.y - prev.y);
            if (moveDelta.sqrMagnitude > 0.0001f)
            {
                visualHeadingDeg = Mathf.Atan2(moveDelta.x, -moveDelta.y) * Mathf.Rad2Deg;
            }

            bool didNotMove = Vector2.Distance(position, prev) < 0.001f;
            if (didNotMove)
            {
                blockedTimer += Time.deltaTime;
                if (blockedTimer >= 0.1f)
                {
                    waypointIdx++;
                    blockedTimer = 0f;
                }
            }
            else
            {
                blockedTimer = 0f;
            }

            float dist = Vector2.Distance(
                new Vector2(WrapX(position.x), position.y),
                new Vector2(WrapX(target.x), target.y));

            if (dist < 0.5f)
            {
                waypointIdx++;
                blockedTimer = 0f;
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

        /// <summary>
        /// Exact C# port of worldUtils.ts calculateDestination().
        /// Implements collision-slide: when blocked, redirects movement along the obstacle.
        /// </summary>
        private static Vector2 CalculateDestination(
            Vector2 pos, float xDelta, float yDelta, float multiplier,
            System.Func<Vector2, bool> collisionAt)
        {
            var dest = new Vector2(
                pos.x + xDelta * multiplier,
                pos.y + yDelta * multiplier);

            if (xDelta > 0f)
            {
                float xNext = Mathf.Ceil(dest.x);
                int y = Mathf.FloorToInt(pos.y);

                bool upperMid = collisionAt(new Vector2(xNext, y));
                bool lower = pos.y % 1f != 0f && collisionAt(new Vector2(xNext, y + 1));

                if (!upperMid && !lower) return dest;

                float yUp = Mathf.Ceil(pos.y) - 1f;
                float yDn = Mathf.Floor(pos.y) + 1f;
                bool upOk = !collisionAt(new Vector2(xNext, yUp));
                bool dnOk = !collisionAt(new Vector2(xNext, yDn));

                if (upOk)
                {
                    float excess = dest.x - (xNext - 1f);
                    float need = pos.y - yUp;
                    float rem = excess - need;
                    if (rem >= 0f) { dest.y = yUp; dest.x = xNext - 1f + rem; }
                    else { dest.y -= excess; dest.x -= excess; }
                }
                else if (dnOk)
                {
                    float excess = dest.x - (xNext - 1f);
                    float need = yDn - pos.y;
                    float rem = excess - need;
                    if (rem >= 0f) { dest.y = yDn; dest.x = xNext - 1f + rem; }
                    else { dest.y += excess; dest.x -= excess; }
                }
                else
                {
                    dest.x = Mathf.Min(dest.x, xNext - 1f);
                }
            }
            else if (xDelta < 0f)
            {
                float xNext = Mathf.Floor(dest.x);
                int y = Mathf.FloorToInt(pos.y);

                bool upperMid = collisionAt(new Vector2(xNext, y));
                bool lower = pos.y % 1f != 0f && collisionAt(new Vector2(xNext, y + 1));

                if (!upperMid && !lower) return dest;

                float yUp = Mathf.Ceil(pos.y) - 1f;
                float yDn = Mathf.Floor(pos.y) + 1f;
                bool upOk = !collisionAt(new Vector2(xNext, yUp));
                bool dnOk = !collisionAt(new Vector2(xNext, yDn));

                if (upOk)
                {
                    float excess = xNext + 1f - dest.x;
                    float need = pos.y - yUp;
                    float rem = excess - need;
                    if (rem >= 0f) { dest.y = yUp; dest.x = xNext + 1f - rem; }
                    else { dest.y -= excess; dest.x += excess; }
                }
                else if (dnOk)
                {
                    float excess = xNext + 1f - dest.x;
                    float need = yDn - pos.y;
                    float rem = excess - need;
                    if (rem >= 0f) { dest.y = yDn; dest.x = xNext + 1f - rem; }
                    else { dest.y += excess; dest.x += excess; }
                }
                else
                {
                    dest.x = Mathf.Max(dest.x, xNext + 1f);
                }
            }
            else if (yDelta < 0f)
            {
                float yNext = Mathf.Floor(dest.y);
                int x = Mathf.FloorToInt(pos.x);

                bool leftMid = collisionAt(new Vector2(x, yNext));
                bool right = pos.x % 1f != 0f && collisionAt(new Vector2(x + 1, yNext));

                if (!leftMid && !right) return dest;

                float xLft = Mathf.Ceil(pos.x) - 1f;
                float xRgt = Mathf.Floor(pos.x) + 1f;
                bool lftOk = !collisionAt(new Vector2(xLft, yNext));
                bool rgtOk = !collisionAt(new Vector2(xRgt, yNext));

                if (lftOk)
                {
                    float excess = yNext + 1f - dest.y;
                    float need = pos.x - xLft;
                    float rem = excess - need;
                    if (rem >= 0f) { dest.x = xLft; dest.y = yNext + 1f - rem; }
                    else { dest.x -= excess; dest.y += excess; }
                }
                else if (rgtOk)
                {
                    float excess = yNext + 1f - dest.y;
                    float need = xRgt - pos.x;
                    float rem = excess - need;
                    if (rem >= 0f) { dest.x = xRgt; dest.y = yNext + 1f - rem; }
                    else { dest.x += excess; dest.y += excess; }
                }
                else
                {
                    dest.y = Mathf.Max(dest.y, yNext + 1f);
                }
            }
            else if (yDelta > 0f)
            {
                float yNext = Mathf.Ceil(dest.y);
                int x = Mathf.FloorToInt(pos.x);

                bool leftMid = collisionAt(new Vector2(x, yNext));
                bool right = pos.x % 1f != 0f && collisionAt(new Vector2(x + 1, yNext));

                if (!leftMid && !right) return dest;

                float xLft = Mathf.Ceil(pos.x) - 1f;
                float xRgt = Mathf.Floor(pos.x) + 1f;
                bool lftOk = !collisionAt(new Vector2(xLft, yNext));
                bool rgtOk = !collisionAt(new Vector2(xRgt, yNext));

                if (lftOk)
                {
                    float excess = dest.y - (yNext - 1f);
                    float need = pos.x - xLft;
                    float rem = excess - need;
                    if (rem >= 0f) { dest.x = xLft; dest.y = yNext - 1f + rem; }
                    else { dest.x -= excess; dest.y -= excess; }
                }
                else if (rgtOk)
                {
                    float excess = dest.y - (yNext - 1f);
                    float need = xRgt - pos.x;
                    float rem = excess - need;
                    if (rem >= 0f) { dest.x = xRgt; dest.y = yNext - 1f + rem; }
                    else { dest.x += excess; dest.y -= excess; }
                }
                else
                {
                    dest.y = Mathf.Min(dest.y, yNext - 1f);
                }
            }

            return dest;
        }
    }
}
