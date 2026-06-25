using System;
using System.Collections.Generic;
using FS1.Network;
using UnityEngine;

namespace FS1.Core.Ocean
{
    /// <summary>
    /// Result of evaluating a fleet's current ocean position at a given time.
    /// CurrentPos is in world-tile coordinates. RemainingWaypoints holds the
    /// path tail the ShipController still needs to walk (empty when stationary
    /// or already arrived). IsMoving is true while the cursor is mid-path.
    /// IsArrived distinguishes "walked the full path to the snapped goal" from
    /// "couldn't path / sitting at start" — both report IsMoving=false but the
    /// arrival ACK should only fire on the former.
    /// </summary>
    public readonly struct FleetMovementResult
    {
        public Vector2 CurrentPos { get; }
        public IReadOnlyList<Vector2> RemainingWaypoints { get; }
        public bool IsMoving { get; }
        public bool IsArrived { get; }

        // Wrap-aware sum of leg distances over the FULL A* result from the
        // leg's origin (fleet.PosX/PosY = server-derived start_pos) to the
        // fleet target — NOT just the remaining tail from CurrentPos. This
        // matches the server's PathLength(FindPath(item.PosX/Y, item.TargetX/Y))
        // used in EtaArrivalUnix, so a `MoveStartUnixSec + ceil(PathLength/Speed)`
        // computed on the client is apples-to-apples with server-side
        // fleet.EtaArrivalUnixSec (the eta-diff comparison in AC #22 step 5).
        // Zero for stationary fleets and pathfinder-failed results.
        public float PathLength { get; }

        // len(path) from the FULL A* result — same quantity the server packs
        // into co.fleet.waypoint_count. Acts as a corridor-divergence signal
        // on top of PathLength: two paths can yield identical total distance
        // (and thus identical eta) while traversing different corridors with
        // different cardinal/diagonal step ratios — those will disagree on
        // waypoint count. OceanSceneManager compares this against
        // fleet.WaypointCount and triggers /fleet/path on any mismatch.
        // Zero for stationary fleets and pathfinder-failed results.
        public int FullPathWaypointCount { get; }

        public FleetMovementResult(
            Vector2 currentPos,
            IReadOnlyList<Vector2> remainingWaypoints,
            bool isMoving,
            bool isArrived,
            float pathLength,
            int fullPathWaypointCount)
        {
            CurrentPos = currentPos;
            RemainingWaypoints = remainingWaypoints;
            IsMoving = isMoving;
            IsArrived = isArrived;
            PathLength = pathLength;
            FullPathWaypointCount = fullPathWaypointCount;
        }
    }

    /// <summary>
    /// Pure deterministic calculator that derives a fleet's current ocean
    /// position, remaining path waypoints, and motion state from the fleet's
    /// server snapshot (start position, target, move start time) plus the
    /// pathfinder and a now-timestamp. Distances and interpolation are
    /// X-axis wrap-aware because the world is a 2160-wide cylinder.
    /// The arrival position is the path's final waypoint (the pathfinder may
    /// have snapped the raw target onto a navigable tile) — never the raw
    /// TargetPosX/TargetPosY directly.
    /// </summary>
    public static class FleetMovementCalculator
    {
        public static FleetMovementResult Calculate(
            Fleet fleet, float speed,
            WorldTilemapData tilemap,
            long nowUnixSec)
        {
            // Stationary fallback: server reports the fleet at its target, OR
            // the legacy/zero-time row defends against `MoveStartUnixSec <= 0` which
            // would otherwise count as "infinitely elapsed" and produce instant
            // arrival on garbage data.
            //
            // Snap the stationary position too: a stale server row written by
            // an earlier broken code path could leave Pos=Target on a land
            // tile, and without this snap the ship would render inside land.
            // No-op when Pos is already navigable.
            long moveStart = fleet.MoveStartUnixSec.Value;
            bool serverAtRest = fleet.PosX == fleet.TargetPosX && fleet.PosY == fleet.TargetPosY;
            if (serverAtRest || moveStart <= 0)
            {
                Vector2 displayPos = new Vector2(fleet.PosX, fleet.PosY);
                if (OceanPathfinder.TrySnapToNavigable(displayPos, tilemap, out Vector2 snapped))
                {
                    displayPos = snapped;
                }
                return new FleetMovementResult(
                    displayPos,
                    Array.Empty<Vector2>(),
                    isMoving: false,
                    isArrived: false,
                    pathLength: 0f,
                    fullPathWaypointCount: 0);
            }

            Vector2 start = new Vector2(fleet.PosX, fleet.PosY);
            Vector2 goal = new Vector2(fleet.TargetPosX, fleet.TargetPosY);

            // Defensive: the server-stored start may be a land tile (e.g. a
            // stale row written by an earlier broken code path). Pull it onto
            // the nearest navigable sea tile so FindPath can expand from it.
            if (OceanPathfinder.TrySnapToNavigable(start, tilemap, out Vector2 snappedStart))
            {
                start = snappedStart;
            }

            List<Vector2> waypoints = OceanPathfinder.FindPath(start, goal, tilemap);
            if (waypoints == null || waypoints.Count == 0)
            {
                // Pathfinder couldn't route to the goal (unreachable target,
                // expansion budget exceeded, or no navigable snap within
                // radius). Stay at the recorded start. IsArrived=false so the
                // caller does NOT fire an arrival ACK — that would let the
                // server snap PosXY to TargetXY and teleport the ship.
                return new FleetMovementResult(
                    start, Array.Empty<Vector2>(),
                    isMoving: false, isArrived: false,
                    pathLength: 0f,
                    fullPathWaypointCount: 0);
            }

            // Full-path length from leg origin → goal (= sum of leg distances
            // along every waypoint). Computed up-front so the eta-diff check
            // in OceanSceneManager has the same quantity the server uses for
            // EtaArrivalUnix(item) = move_start + ceil(PathLength/speed).
            float pathLength = 0f;
            {
                Vector2 c = start;
                for (int i = 0; i < waypoints.Count; i++)
                {
                    pathLength += WrapDistance(c, waypoints[i]);
                    c = waypoints[i];
                }
            }

            long elapsedSec = Math.Max(0, nowUnixSec - moveStart);
            float distance = elapsedSec * speed;

            Vector2 cursor = start;
            float remaining = distance;
            for (int i = 0; i < waypoints.Count; i++)
            {
                Vector2 next = waypoints[i];
                float legLen = WrapDistance(cursor, next);
                if (remaining < legLen)
                {
                    float t = legLen > 0f ? remaining / legLen : 0f;
                    Vector2 currentPos = WrapLerp(cursor, next, t);
                    int tailLen = waypoints.Count - i;
                    var tail = new List<Vector2>(tailLen);
                    for (int k = i; k < waypoints.Count; k++)
                    {
                        tail.Add(waypoints[k]);
                    }
                    return new FleetMovementResult(
                        currentPos, tail,
                        isMoving: true, isArrived: false,
                        pathLength: pathLength,
                        fullPathWaypointCount: waypoints.Count);
                }
                remaining -= legLen;
                cursor = next;
            }

            // Distance covers the entire path. Arrival position is the path's
            // last waypoint (the pathfinder-snapped goal), NOT the raw target —
            // otherwise the ship would render on land when the pathfinder had
            // to snap the goal off shore. IsArrived=true tells the caller this
            // is an actual arrival (not a path failure), so it may fire the
            // server-side arrival ACK.
            return new FleetMovementResult(
                waypoints[waypoints.Count - 1],
                Array.Empty<Vector2>(),
                isMoving: false, isArrived: true,
                pathLength: pathLength,
                fullPathWaypointCount: waypoints.Count);
        }

        // Wrap-aware Euclidean distance. The world wraps in X at
        // WorldTilemapData.Columns, so Δx is the shorter signed offset.
        private static float WrapDistance(Vector2 a, Vector2 b)
        {
            float dx = OceanCoordConverter.GetWrapAround(a.x, b.x);
            float dy = b.y - a.y;
            return Mathf.Sqrt(dx * dx + dy * dy);
        }

        // Wrap-aware linear interpolation. Walks the shorter signed Δx and
        // wraps the result back into [0, Columns) so seam-crossing legs do not
        // jump 2160 tiles when interpolated.
        private static Vector2 WrapLerp(Vector2 a, Vector2 b, float t)
        {
            float dx = OceanCoordConverter.GetWrapAround(a.x, b.x);
            float dy = b.y - a.y;
            float x = a.x + dx * t;
            float cols = WorldTilemapData.Columns;
            x = ((x % cols) + cols) % cols;
            return new Vector2(x, a.y + dy * t);
        }
    }
}
