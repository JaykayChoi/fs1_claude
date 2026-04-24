using System.Collections.Generic;
using UnityEngine;

namespace FS1.Game.Ocean
{
    /// <summary>
    /// A* pathfinder on the 2160x1080 ocean grid with X-axis wrap-around.
    /// Uses a binary min-heap and Euclidean heuristic. Returns tile-center waypoints.
    /// Passability uses a 4-corner clearance check matching OceanCollision.IsBlocked,
    /// so the path is always physically traversable by the ship.
    /// </summary>
    public static class OceanPathfinder
    {
        private const int Cols = WorldTilemapData.Columns;
        private const int Rows = WorldTilemapData.Rows;

        private static readonly int[] Dx = { 0, 1, 1, 1, 0, -1, -1, -1 };
        private static readonly int[] Dy = { -1, -1, 0, 1, 1, 1, 0, -1 };
        private static readonly float[] MoveCost = { 1f, 1.414f, 1f, 1.414f, 1f, 1.414f, 1f, 1.414f };

        public static List<Vector2> FindPath(
            Vector2 startPos,
            Vector2 goalPos,
            WorldTilemapData tilemap,
            int maxExpansions = 200000,
            int snapRadius = 20,
            bool[] reachableMask = null)
        {
            int sx = WrapX(Mathf.RoundToInt(startPos.x));
            int sy = Mathf.Clamp(Mathf.RoundToInt(startPos.y), 0, Rows - 1);
            int gx = WrapX(Mathf.RoundToInt(goalPos.x));
            int gy = Mathf.Clamp(Mathf.RoundToInt(goalPos.y), 0, Rows - 1);

            // Goal on land, without 2x2 ship clearance, or in an isolated 2x2-navigable
            // pocket (e.g. port deep in a narrow inlet): snap to the nearest fully-
            // navigable tile within snapRadius. When reachableMask is supplied, only
            // tiles in the ship's 2x2 connectivity component are accepted — this keeps
            // ports like Seville from snapping into unreachable river pockets.
            bool goalValid = !tilemap.IsLand(gx, gy)
                          && IsNavigable(tilemap, gx, gy)
                          && (reachableMask == null || reachableMask[gy * Cols + gx]);
            if (!goalValid)
            {
                (gx, gy) = FindNearestNavigable(tilemap, gx, gy, snapRadius, reachableMask);
                if (gx < 0) return null;
            }

            int startIdx = sy * Cols + sx;
            int goalIdx = gy * Cols + gx;

            if (startIdx == goalIdx) return new List<Vector2>();

            var open = new MinHeap();
            var gScore = new Dictionary<int, float>(4096);
            var cameFrom = new Dictionary<int, int>(4096);
            var closed = new HashSet<int>(4096);

            gScore[startIdx] = 0f;
            open.Push(Heuristic(sx, sy, gx, gy), startIdx);

            int expansions = 0;
            while (open.Count > 0 && expansions < maxExpansions)
            {
                open.Pop(out float _, out int current);

                if (current == goalIdx)
                {
                    var path = ReconstructPath(cameFrom, current);
                    return SmoothPath(path, tilemap);
                }

                if (!closed.Add(current)) continue;
                expansions++;

                int cx = current % Cols;
                int cy = current / Cols;

                for (int d = 0; d < 8; d++)
                {
                    int nx = WrapX(cx + Dx[d]);
                    int ny = cy + Dy[d];
                    if (ny < 0 || ny >= Rows) continue;

                    int nIdx = ny * Cols + nx;

                    // 4-corner clearance check: tile must have ship-footprint room.
                    if (!IsNavigable(tilemap, nx, ny)) continue;

                    // No diagonal corner-cutting: both cardinal intermediate tiles must be open.
                    bool isDiagonal = Dx[d] != 0 && Dy[d] != 0;
                    if (isDiagonal)
                    {
                        int midY = cy + Dy[d];
                        if (midY < 0 || midY >= Rows) continue;
                        if (tilemap.IsLand(WrapX(cx + Dx[d]), cy) || tilemap.IsLand(cx, midY)) continue;
                    }
                    if (closed.Contains(nIdx)) continue;

                    float tentativeG = gScore[current] + MoveCost[d];
                    if (!gScore.TryGetValue(nIdx, out float existing) || tentativeG < existing)
                    {
                        gScore[nIdx] = tentativeG;
                        cameFrom[nIdx] = current;
                        open.Push(tentativeG + Heuristic(nx, ny, gx, gy), nIdx);
                    }
                }
            }

            return null;
        }

        /// <summary>
        /// Finds the nearest (by squared Euclidean distance from the seed) tile that
        /// passes IsNavigable. Uses a priority queue rather than FIFO BFS so ties at
        /// equal Chebyshev distance are broken by true proximity — e.g. a tile directly
        /// west (ddx=2, ddy=0, dist²=4) is preferred over a diagonal-SW tile (ddx=1,
        /// ddy=2, dist²=5) even though both sit at Chebyshev distance 2.
        /// When reachableMask is non-null, the tile must also be part of that mask
        /// (typically the ship's 2x2 connectivity component). Returns (-1, -1) if no
        /// candidate is found within the search budget.
        /// </summary>
        private static (int x, int y) FindNearestNavigable(
            WorldTilemapData tilemap, int cx, int cy, int maxRadius, bool[] reachableMask = null)
        {
            var heap = new MinHeap();
            var visited = new HashSet<int>();
            int budget = maxRadius * maxRadius * 4;
            int halfCols = Cols / 2;

            int seedIdx = cy * Cols + cx;
            heap.Push(0f, seedIdx);
            visited.Add(seedIdx);

            while (heap.Count > 0)
            {
                heap.Pop(out float _, out int current);
                int x = current % Cols;
                int y = current / Cols;

                if (IsNavigable(tilemap, x, y)
                    && (reachableMask == null || reachableMask[current]))
                {
                    return (x, y);
                }
                if (visited.Count >= budget) break;

                for (int d = 0; d < 8; d++)
                {
                    int nx = WrapX(x + Dx[d]);
                    int ny = y + Dy[d];
                    if (ny < 0 || ny >= Rows) continue;
                    int nIdx = ny * Cols + nx;
                    if (!visited.Add(nIdx)) continue;

                    int ddx = Mathf.Abs(nx - cx);
                    if (ddx > halfCols) ddx = Cols - ddx;
                    int ddy = ny - cy;
                    heap.Push(ddx * ddx + ddy * ddy, nIdx);
                }
            }
            return (-1, -1);
        }

        /// <summary>
        /// Flood-fills the ship's 2x2 connectivity component (8-directional, no corner-
        /// cutting over land, matching the A* expansion rules). The returned bool[] has
        /// length Rows*Cols; indices corresponding to tiles reachable from seedPos via
        /// navigable 2x2 moves are true. Designed to be computed once at scene load and
        /// reused for every port-click snap.
        /// </summary>
        public static bool[] ComputeReachableNavigableMask(Vector2 seedPos, WorldTilemapData tilemap)
        {
            var mask = new bool[Cols * Rows];

            int sx = WrapX(Mathf.RoundToInt(seedPos.x));
            int sy = Mathf.Clamp(Mathf.RoundToInt(seedPos.y), 0, Rows - 1);
            if (!IsNavigable(tilemap, sx, sy)) return mask;

            var queue = new Queue<int>();
            int seedIdx = sy * Cols + sx;
            mask[seedIdx] = true;
            queue.Enqueue(seedIdx);

            while (queue.Count > 0)
            {
                int current = queue.Dequeue();
                int cx = current % Cols;
                int cy = current / Cols;

                for (int d = 0; d < 8; d++)
                {
                    int nx = WrapX(cx + Dx[d]);
                    int ny = cy + Dy[d];
                    if (ny < 0 || ny >= Rows) continue;
                    if (!IsNavigable(tilemap, nx, ny)) continue;

                    // Match A*'s no-diagonal-corner-cutting rule so the mask matches the
                    // actual reachable set.
                    bool isDiagonal = Dx[d] != 0 && Dy[d] != 0;
                    if (isDiagonal
                        && (tilemap.IsLand(WrapX(cx + Dx[d]), cy) || tilemap.IsLand(cx, cy + Dy[d])))
                    {
                        continue;
                    }

                    int nIdx = ny * Cols + nx;
                    if (mask[nIdx]) continue;
                    mask[nIdx] = true;
                    queue.Enqueue(nIdx);
                }
            }
            return mask;
        }

        /// <summary>
        /// Checks that the ship's 2x2 footprint fits at (nx, ny), matching OceanCollision.IsBlocked.
        /// </summary>
        private static bool IsNavigable(WorldTilemapData tilemap, int nx, int ny)
        {
            if (ny + 1 >= Rows) return false;
            return !tilemap.IsLand(nx, ny)
                && !tilemap.IsLand(WrapX(nx + 1), ny)
                && !tilemap.IsLand(nx, ny + 1)
                && !tilemap.IsLand(WrapX(nx + 1), ny + 1);
        }

        /// <summary>
        /// String-pulling: removes waypoints that can be reached via direct line-of-sight,
        /// reducing zigzag patterns and unnecessary waypoints in open water.
        /// </summary>
        private static List<Vector2> SmoothPath(List<Vector2> path, WorldTilemapData tilemap)
        {
            if (path.Count <= 2) return path;

            var result = new List<Vector2> { path[0] };
            int i = 0;
            while (i < path.Count - 1)
            {
                int j = path.Count - 1;
                while (j > i + 1)
                {
                    if (HasLineOfSight(path[i], path[j], tilemap)) break;
                    j--;
                }
                result.Add(path[j]);
                i = j;
            }
            return result;
        }

        private static bool HasLineOfSight(Vector2 from, Vector2 to, WorldTilemapData tilemap)
        {
            int x0 = Mathf.RoundToInt(from.x), y0 = Mathf.RoundToInt(from.y);
            int x1 = Mathf.RoundToInt(to.x), y1 = Mathf.RoundToInt(to.y);
            int dx = Mathf.Abs(x1 - x0), dy = Mathf.Abs(y1 - y0);
            int sx = x0 < x1 ? 1 : -1, sy = y0 < y1 ? 1 : -1;
            int err = dx - dy;
            while (true)
            {
                if (!IsNavigable(tilemap, WrapX(x0), y0)) return false;
                if (x0 == x1 && y0 == y1) return true;
                int e2 = err * 2;
                if (e2 > -dy) { err -= dy; x0 += sx; }
                if (e2 < dx) { err += dx; y0 += sy; }
            }
        }

        private static float Heuristic(int x1, int y1, int x2, int y2)
        {
            int dx = Mathf.Abs(x2 - x1);
            if (dx > Cols / 2) dx = Cols - dx;
            int dy = Mathf.Abs(y2 - y1);
            return Mathf.Sqrt(dx * dx + dy * dy);
        }

        private static int WrapX(int x)
        {
            x %= Cols;
            if (x < 0) x += Cols;
            return x;
        }

        private static List<Vector2> ReconstructPath(Dictionary<int, int> cameFrom, int goalIdx)
        {
            var path = new List<Vector2>();
            int current = goalIdx;
            while (cameFrom.TryGetValue(current, out int prev))
            {
                path.Add(new Vector2(current % Cols, current / Cols));
                current = prev;
            }
            path.Reverse();
            return path;
        }

        private sealed class MinHeap
        {
            private readonly List<(float f, int idx)> data = new List<(float, int)>(256);

            public int Count => data.Count;

            public void Push(float f, int idx)
            {
                data.Add((f, idx));
                SiftUp(data.Count - 1);
            }

            public void Pop(out float f, out int idx)
            {
                (f, idx) = data[0];
                int last = data.Count - 1;
                data[0] = data[last];
                data.RemoveAt(last);
                if (data.Count > 0) SiftDown(0);
            }

            private void SiftUp(int i)
            {
                while (i > 0)
                {
                    int parent = (i - 1) >> 1;
                    if (data[i].f < data[parent].f)
                    {
                        var tmp = data[i]; data[i] = data[parent]; data[parent] = tmp;
                        i = parent;
                    }
                    else break;
                }
            }

            private void SiftDown(int i)
            {
                int n = data.Count;
                while (true)
                {
                    int smallest = i;
                    int l = (i << 1) + 1;
                    int r = l + 1;
                    if (l < n && data[l].f < data[smallest].f) smallest = l;
                    if (r < n && data[r].f < data[smallest].f) smallest = r;
                    if (smallest == i) break;
                    var tmp = data[i]; data[i] = data[smallest]; data[smallest] = tmp;
                    i = smallest;
                }
            }
        }
    }
}
