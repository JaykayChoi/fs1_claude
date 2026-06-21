using System.Collections.Generic;
using UnityEngine;

namespace FS1.Core.Ocean
{
    /// <summary>
    /// A* pathfinder on the 2160x1080 ocean grid with X-axis wrap-around. Uses
    /// a binary min-heap, Euclidean heuristic, and 8-direction expansion with
    /// lenient corner-cut on diagonals. Single-tile sea passability mirrors
    /// `OceanCollision.IsBlocked`, so paths are always physically traversable
    /// by the ship's 1-tile logical footprint.
    /// Main thread only — internal buffers are static and reused across calls
    /// to avoid GC spikes on port clicks.
    /// </summary>
    public static class OceanPathfinder
    {
        private const int Cols = WorldTilemapData.Columns;
        private const int Rows = WorldTilemapData.Rows;

        private static readonly int[] Dx = { 0, 1, 1, 1, 0, -1, -1, -1 };
        private static readonly int[] Dy = { -1, -1, 0, 1, 1, 1, 0, -1 };
        private static readonly float[] MoveCost = { 1f, 1.414f, 1f, 1.414f, 1f, 1.414f, 1f, 1.414f };

        private static readonly MinHeap reusableOpen = new MinHeap(8192);
        private static readonly Dictionary<int, float> reusableGScore = new Dictionary<int, float>(8192);
        private static readonly Dictionary<int, int> reusableCameFrom = new Dictionary<int, int>(8192);
        private static readonly HashSet<int> reusableClosed = new HashSet<int>(8192);
        private static readonly List<Vector2> reusablePath = new List<Vector2>(256);

        private static readonly MinHeap reusableSnapHeap = new MinHeap(256);
        private static readonly HashSet<int> reusableSnapVisited = new HashSet<int>(1024);

        // Empirical: 정착지↔에조 needs <1M, 에조↔타나 / Suva↔Lisbon need ~2M.
        // 4M and 8M are pure safety steps for ports added later that approach
        // the global path limit. Hoisted to static readonly so the per-click
        // FindPath does not allocate (matches the file's zero-GC contract).
        private static readonly int[] ExpansionBudgets = { 2_000_000, 4_000_000, 8_000_000 };

        // Progressive-budget A*. Short coastal routes resolve in <1M
        // expansions; transcontinental routes around the Cape of Good Hope
        // need 1-2M; the longest reachable route in the current port table
        // (에조 → 타나, ~1578 steps through the Black Sea via Bosphorus) needs
        // ~2M. The geometric 2M → 4M → 8M cascade caps total work at ~14M
        // expansions in the unlikely "unreachable goal" case while the common
        // case (path resolves on first attempt) pays the same as a single 2M
        // call. Each attempt restarts A* — the static reusable buffers are
        // cleared at the top of FindPathAttempt — so growing the budget
        // gracefully re-explores beyond the prior horizon.
        public static List<Vector2> FindPath(
            Vector2 startPos,
            Vector2 goalPos,
            WorldTilemapData tilemap,
            int snapRadius = OceanConstants.NavigableTileSnapToOceanSearchRadius)
        {
            for (int i = 0; i < ExpansionBudgets.Length; i++)
            {
                List<Vector2> result = FindPathAttempt(startPos, goalPos, tilemap, ExpansionBudgets[i], snapRadius);
                if (result != null)
                {
                    return result;
                }
            }
            // All budgets exhausted. OceanReachability is supposed to collapse
            // the map to a single sea component so this is unreachable, but log
            // loudly so QA catches the reachability regression or a new port
            // landing inside a disconnected pocket.
            int totalBudget = 0;
            for (int i = 0; i < ExpansionBudgets.Length; i++)
            {
                totalBudget += ExpansionBudgets[i];
            }
            Debug.LogWarning(
                $"[OceanPathfinder] FindPath exhausted all {ExpansionBudgets.Length} budgets " +
                $"(~{totalBudget:N0} expansions): ({startPos.x}, {startPos.y}) → ({goalPos.x}, {goalPos.y}). " +
                $"Either the goal is in a disconnected sea pocket OceanReachability did not collapse, " +
                $"or one endpoint is on land and the caller forgot to pre-snap.");
            return null;
        }

        // Public so the EditMode test in Assembly-CSharp-Editor
        // (RunOceanPathfinderTests) can verify the retry cascade actually
        // narrows on budget exhaustion. Production code MUST go through the
        // public FindPath above — a direct attempt does not have the
        // automatic budget escalation that catches transcontinental routes.
        public static List<Vector2> FindPathAttempt(
            Vector2 startPos,
            Vector2 goalPos,
            WorldTilemapData tilemap,
            int maxExpansions,
            int snapRadius)
        {
            int sx = WrapX(Mathf.RoundToInt(startPos.x));
            int sy = Mathf.Clamp(Mathf.RoundToInt(startPos.y), 0, Rows - 1);
            int gx = WrapX(Mathf.RoundToInt(goalPos.x));
            int gy = Mathf.Clamp(Mathf.RoundToInt(goalPos.y), 0, Rows - 1);

            // Goal on land: snap to the nearest navigable sea tile within
            // snapRadius. Keeps a clicked port-centre or coast tile from
            // failing pathfinding outright.
            if (!IsNavigable(tilemap, gx, gy))
            {
                (gx, gy) = FindNearestNavigable(tilemap, gx, gy, snapRadius);
                if (gx < 0) return null;
            }

            int startIdx = sy * Cols + sx;
            int goalIdx = gy * Cols + gx;

            if (startIdx == goalIdx) return new List<Vector2>();

            reusableOpen.Clear();
            reusableGScore.Clear();
            reusableCameFrom.Clear();
            reusableClosed.Clear();

            reusableGScore[startIdx] = 0f;
            reusableOpen.Push(Heuristic(sx, sy, gx, gy), startIdx);

            int expansions = 0;
            while (reusableOpen.Count > 0 && expansions < maxExpansions)
            {
                reusableOpen.Pop(out float _, out int current);

                if (current == goalIdx)
                {
                    // Raw 1-tile-step path. Line-of-sight smoothing would
                    // walk a different tile set than ShipController's
                    // 8-direction stair-step traversal and produce stuck-
                    // on-coast cases, so smoothing is intentionally absent.
                    ReconstructPathInto(reusableCameFrom, current, reusablePath);
                    return new List<Vector2>(reusablePath);
                }

                if (!reusableClosed.Add(current)) continue;
                expansions++;

                int cx = current % Cols;
                int cy = current / Cols;

                for (int d = 0; d < 8; d++)
                {
                    int nx = WrapX(cx + Dx[d]);
                    int ny = cy + Dy[d];
                    if (ny < 0 || ny >= Rows) continue;

                    int nIdx = ny * Cols + nx;

                    if (!IsNavigable(tilemap, nx, ny)) continue;

                    // Lenient corner-cut: reject diagonal only when BOTH
                    // adjacent cardinals are land (a true 1-tile "corner clip"
                    // through which a continuous ship path cannot pass).
                    bool isDiagonal = Dx[d] != 0 && Dy[d] != 0;
                    if (isDiagonal
                        && tilemap.IsLand(WrapX(cx + Dx[d]), cy)
                        && tilemap.IsLand(cx, cy + Dy[d])) continue;
                    if (reusableClosed.Contains(nIdx)) continue;

                    float tentativeG = reusableGScore[current] + MoveCost[d];
                    if (!reusableGScore.TryGetValue(nIdx, out float existing) || tentativeG < existing)
                    {
                        reusableGScore[nIdx] = tentativeG;
                        reusableCameFrom[nIdx] = current;
                        reusableOpen.Push(tentativeG + Heuristic(nx, ny, gx, gy), nIdx);
                    }
                }
            }

            return null;
        }

        /// <summary>
        /// Finds the nearest tile that passes IsNavigable, ordered by squared
        /// Euclidean distance from the seed (so ties at equal Chebyshev BFS
        /// distance break by true proximity). Returns (-1, -1) if nothing is
        /// found within the search budget.
        /// </summary>
        private static (int x, int y) FindNearestNavigable(
            WorldTilemapData tilemap, int cx, int cy, int maxRadius)
        {
            reusableSnapHeap.Clear();
            reusableSnapVisited.Clear();
            int budget = maxRadius * maxRadius * 4;
            int halfCols = Cols / 2;

            int seedIdx = cy * Cols + cx;
            reusableSnapHeap.Push(0f, seedIdx);
            reusableSnapVisited.Add(seedIdx);

            while (reusableSnapHeap.Count > 0)
            {
                reusableSnapHeap.Pop(out float _, out int current);
                int x = current % Cols;
                int y = current / Cols;

                if (IsNavigable(tilemap, x, y))
                {
                    return (x, y);
                }
                if (reusableSnapVisited.Count >= budget) break;

                for (int d = 0; d < 8; d++)
                {
                    int nx = WrapX(x + Dx[d]);
                    int ny = y + Dy[d];
                    if (ny < 0 || ny >= Rows) continue;
                    int nIdx = ny * Cols + nx;
                    if (!reusableSnapVisited.Add(nIdx)) continue;

                    int ddx = Mathf.Abs(nx - cx);
                    if (ddx > halfCols) ddx = Cols - ddx;
                    int ddy = ny - cy;
                    reusableSnapHeap.Push(ddx * ddx + ddy * ddy, nIdx);
                }
            }
            return (-1, -1);
        }

        /// <summary>
        /// Public snap entry. Returns true with the nearest navigable tile in
        /// `snapped`; false if none was found within `snapRadius`. Callers use
        /// this defensively to pull a stale land position onto sea before
        /// invoking the full pathfinder.
        /// </summary>
        public static bool TrySnapToNavigable(
            Vector2 pos, WorldTilemapData tilemap,
            out Vector2 snapped, int snapRadius = OceanConstants.NavigableTileSnapToOceanSearchRadius)
        {
            int cx = WrapX(Mathf.RoundToInt(pos.x));
            int cy = Mathf.Clamp(Mathf.RoundToInt(pos.y), 0, Rows - 1);
            (int sx, int sy) = FindNearestNavigable(tilemap, cx, cy, snapRadius);
            if (sx < 0)
            {
                snapped = pos;
                return false;
            }
            snapped = new Vector2(sx, sy);
            return true;
        }

        /// <summary>
        /// Single-tile sea check. The ship's logical footprint is one tile, so
        /// navigability is just `!IsLand`. Sprite size is decoupled (visual).
        /// </summary>
        private static bool IsNavigable(WorldTilemapData tilemap, int nx, int ny)
        {
            if (ny < 0 || ny >= Rows) return false;
            return !tilemap.IsLand(nx, ny);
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

        private static void ReconstructPathInto(Dictionary<int, int> cameFrom, int goalIdx, List<Vector2> dest)
        {
            dest.Clear();
            int current = goalIdx;
            while (cameFrom.TryGetValue(current, out int prev))
            {
                dest.Add(new Vector2(current % Cols, current / Cols));
                current = prev;
            }
            dest.Reverse();
        }

        private sealed class MinHeap
        {
            private readonly List<(float f, int idx)> data;

            public MinHeap(int capacity = 256)
            {
                data = new List<(float, int)>(capacity);
            }

            public int Count => data.Count;

            public void Clear()
            {
                data.Clear();
            }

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
