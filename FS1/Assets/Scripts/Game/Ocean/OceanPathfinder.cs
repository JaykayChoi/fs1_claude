using System.Collections.Generic;
using UnityEngine;

namespace FS1.Game.Ocean
{
    /// <summary>
    /// A* pathfinder on the 2160x1080 ocean grid with X-axis wrap-around.
    /// Uses a binary min-heap and Euclidean heuristic. Returns tile-center waypoints.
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
            int maxExpansions = 200000)
        {
            int sx = WrapX(Mathf.RoundToInt(startPos.x));
            int sy = Mathf.Clamp(Mathf.RoundToInt(startPos.y), 0, Rows - 1);
            int gx = WrapX(Mathf.RoundToInt(goalPos.x));
            int gy = Mathf.Clamp(Mathf.RoundToInt(goalPos.y), 0, Rows - 1);

            if (tilemap.IsLand(gx, gy)) return null;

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
                    return ReconstructPath(cameFrom, current);

                if (!closed.Add(current)) continue;
                expansions++;

                int cx = current % Cols;
                int cy = current / Cols;

                for (int d = 0; d < 8; d++)
                {
                    int nx = WrapX(cx + Dx[d]);
                    int ny = cy + Dy[d];
                    if (ny < 0 || ny >= Rows) continue;
                    if (tilemap.IsLand(nx, ny)) continue;

                    int nIdx = ny * Cols + nx;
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
