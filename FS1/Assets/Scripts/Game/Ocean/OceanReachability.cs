using System.Collections.Generic;

namespace FS1.Game.Ocean
{
    /// <summary>
    /// Pre-processes the raw tilemap so any water cell not part of the single
    /// largest connected ocean component becomes land. The connectivity rule is
    /// single-tile sea (4-direction with X-axis wrap-around): tiles below
    /// `WorldTilemapData.LandByteThreshold` are sea and neighbour each other if
    /// they share an edge. Smaller disconnected ponds (inland lakes, isolated
    /// pockets) are normalised to the land threshold so the ship cannot reach
    /// them and the renderer does not show stray blue dots.
    ///
    /// One-time work at scene load on a 2160x1080 map (~2.3M cells). Worst case
    /// ~300 ms on mid-range hardware; runtime cost is zero afterwards.
    /// </summary>
    public static class OceanReachability
    {
        private const int Cols = WorldTilemapData.Columns;
        private const int Rows = WorldTilemapData.Rows;

        private static readonly int[] Dx = { -1, 1, 0, 0 };
        private static readonly int[] Dy = { 0, 0, -1, 1 };

        public static byte[] MarkInlandWaterAsLand(byte[] original)
        {
            int total = Cols * Rows;
            if (original.Length != total) return original;

            // componentId: 0 = unvisited, -1 = land, >0 = ocean component id.
            int[] componentId = new int[total];
            var componentSize = new List<int> { 0 }; // index 0 unused
            var queue = new Queue<int>(4096);

            for (int startIdx = 0; startIdx < total; startIdx++)
            {
                if (componentId[startIdx] != 0) continue;
                if (original[startIdx] >= WorldTilemapData.LandByteThreshold)
                {
                    componentId[startIdx] = -1;
                    continue;
                }

                int id = componentSize.Count;
                componentSize.Add(0);
                int size = 0;

                componentId[startIdx] = id;
                queue.Enqueue(startIdx);

                while (queue.Count > 0)
                {
                    int cur = queue.Dequeue();
                    size++;

                    int cx = cur % Cols;
                    int cy = cur / Cols;

                    for (int d = 0; d < 4; d++)
                    {
                        int nx = cx + Dx[d];
                        if (nx < 0) nx += Cols;
                        else if (nx >= Cols) nx -= Cols;

                        int ny = cy + Dy[d];
                        if (ny < 0 || ny >= Rows) continue;

                        int nIdx = ny * Cols + nx;
                        if (componentId[nIdx] != 0) continue;

                        if (original[nIdx] >= WorldTilemapData.LandByteThreshold)
                        {
                            componentId[nIdx] = -1;
                            continue;
                        }

                        componentId[nIdx] = id;
                        queue.Enqueue(nIdx);
                    }
                }

                componentSize[id] = size;
            }

            int largestId = 0;
            int largestSize = 0;
            for (int id = 1; id < componentSize.Count; id++)
            {
                if (componentSize[id] > largestSize)
                {
                    largestSize = componentSize[id];
                    largestId = id;
                }
            }

            byte[] result = new byte[total];
            for (int i = 0; i < total; i++)
            {
                if (componentId[i] > 0 && componentId[i] != largestId)
                {
                    result[i] = WorldTilemapData.LandByteThreshold;
                }
                else
                {
                    result[i] = original[i];
                }
            }

            return result;
        }
    }
}
