// UNUSED: Superseded by ZoneMapParserTopDown. Never called in current codebase.
// Kept as reference only.
using System.Collections.Generic;
using UnityEngine;

using FS1.Game.World.Homestead;

using FS1.Game.World.Coords;

namespace FS1.Game.World.Archive
{
    /// <summary>
    /// Parses an AI-generated zone map image into IslandDataTopDown.
    /// Each pixel color is quantized to the nearest ZoneTypeTopDown color.
    /// </summary>
    [System.Obsolete("TopDown view is archived - do not extend.", error: false)]
    public static class IslandImageParserTopDown
    {
        /// <summary>
        /// Parses a zone map texture into IslandDataTopDown using the given config.
        /// </summary>
        public static IslandDataTopDown Parse(Texture2D sourceImage, IslandConfigTopDown config)
        {
            int targetW = config.TotalWidth;
            int targetH = config.TotalHeight;
            var data = new IslandDataTopDown(targetW, targetH);

            Color[] pixels = SamplePixels(sourceImage, targetW, targetH);

            // Pass 1: Color quantization.
            var rawZones = new ZoneTypeTopDown[targetW * targetH];
            for (int i = 0; i < pixels.Length; i++)
            {
                rawZones[i] = config.FindClosestZone(pixels[i]);
            }

            // Pass 2: Noise cleanup (3x3 majority vote).
            for (int x = 0; x < targetW; x++)
            {
                for (int y = 0; y < targetH; y++)
                {
                    ZoneTypeTopDown majority = GetMajorityZone(
                        rawZones, targetW, targetH, x, y);
                    data.SetZone(x, y, majority);
                }
            }

            // Pass 3: Find key positions.
            Vector2Int playerStart = FindZoneCenter(data, ZoneTypeTopDown.PlayerStart);
            data.SetPlayerStartPosition(playerStart);

            Vector2Int dock = FindZoneCenter(data, ZoneTypeTopDown.Dock);
            data.SetDockPosition(dock);

            // Pass 4: Split grouped expansion colors by distance.
            SplitExpansionLevels(data, playerStart);

            // Pass 5: Split NPC land blobs into individual NpcLand1~20.
            SplitNpcLands(data);

            // Pass 6: Derive TileTypeTopDown from ZoneTypeTopDown.
            data.DeriveTilesFromZones();

            return data;
        }

        private static Color[] SamplePixels(
            Texture2D source, int targetW, int targetH)
        {
            var pixels = new Color[targetW * targetH];
            float scaleX = (float)source.width / targetW;
            float scaleY = (float)source.height / targetH;

            for (int y = 0; y < targetH; y++)
            {
                for (int x = 0; x < targetW; x++)
                {
                    int srcX = Mathf.Clamp(
                        Mathf.FloorToInt(x * scaleX), 0, source.width - 1);
                    int srcY = Mathf.Clamp(
                        Mathf.FloorToInt(y * scaleY), 0, source.height - 1);
                    pixels[y * targetW + x] = source.GetPixel(srcX, srcY);
                }
            }

            return pixels;
        }

        private static ZoneTypeTopDown GetMajorityZone(
            ZoneTypeTopDown[] zones, int width, int height, int cx, int cy)
        {
            var counts = new Dictionary<ZoneTypeTopDown, int>();
            ZoneTypeTopDown best = zones[cy * width + cx];
            int bestCount = 0;

            for (int dy = -1; dy <= 1; dy++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    int nx = cx + dx;
                    int ny = cy + dy;

                    if (nx < 0 || nx >= width || ny < 0 || ny >= height)
                    {
                        continue;
                    }

                    ZoneTypeTopDown z = zones[ny * width + nx];
                    counts.TryGetValue(z, out int count);
                    count++;
                    counts[z] = count;

                    if (count > bestCount)
                    {
                        bestCount = count;
                        best = z;
                    }
                }
            }

            return best;
        }

        private static Vector2Int FindZoneCenter(
            IslandDataTopDown data, ZoneTypeTopDown target)
        {
            int sumX = 0;
            int sumY = 0;
            int count = 0;

            for (int x = 0; x < data.Width; x++)
            {
                for (int y = 0; y < data.Height; y++)
                {
                    if (data.GetZone(x, y) == target)
                    {
                        sumX += x;
                        sumY += y;
                        count++;
                    }
                }
            }

            if (count == 0)
            {
                return new Vector2Int(data.Width / 2, data.Height / 4);
            }

            return new Vector2Int(sumX / count, sumY / count);
        }

        /// <summary>
        /// Splits grouped expansion zones (same color for 2 levels)
        /// into individual levels based on distance from player start.
        /// Closer tiles get the lower level number.
        /// </summary>
        private static void SplitExpansionLevels(
            IslandDataTopDown data, Vector2Int playerStart)
        {
            // Process each pair: (Expand1,Expand2), (Expand3,Expand4), etc.
            SplitPair(data, playerStart,
                ZoneTypeTopDown.PlayerExpand1, ZoneTypeTopDown.PlayerExpand2);
            SplitPair(data, playerStart,
                ZoneTypeTopDown.PlayerExpand3, ZoneTypeTopDown.PlayerExpand4);
            SplitPair(data, playerStart,
                ZoneTypeTopDown.PlayerExpand5, ZoneTypeTopDown.PlayerExpand6);
            SplitPair(data, playerStart,
                ZoneTypeTopDown.PlayerExpand7, ZoneTypeTopDown.PlayerExpand8);
        }

        /// <summary>
        /// Flood-fills all NpcLand1 blobs and assigns each connected
        /// region a unique NpcLand ID (NpcLand1~NpcLand20).
        /// AI draws all NPC areas as a single orange color (NpcLand1).
        /// This method separates them into individual zones.
        /// </summary>
        private static void SplitNpcLands(IslandDataTopDown data)
        {
            int w = data.Width;
            int h = data.Height;
            var visited = new bool[w * h];
            int npcIndex = 0;

            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    if (visited[y * w + x])
                    {
                        continue;
                    }

                    if (!IslandConfigTopDown.IsNpcLand(data.GetZone(x, y)))
                    {
                        continue;
                    }

                    // Found an unvisited NPC blob. Flood-fill it.
                    npcIndex++;
                    if (npcIndex > 20)
                    {
                        // Max 20 NPC lands. Extra blobs stay as NpcLand20.
                        npcIndex = 20;
                    }

                    ZoneTypeTopDown npcZone = ZoneTypeTopDown.NpcLand1 + (npcIndex - 1);
                    var queue = new Queue<(int x, int y)>();
                    queue.Enqueue((x, y));
                    visited[y * w + x] = true;

                    while (queue.Count > 0)
                    {
                        (int cx, int cy) = queue.Dequeue();
                        data.SetZone(cx, cy, npcZone);

                        for (int d = 0; d < 4; d++)
                        {
                            int nx = cx + DirX[d];
                            int ny = cy + DirY[d];

                            if (nx < 0 || nx >= w || ny < 0 || ny >= h)
                            {
                                continue;
                            }

                            int ni = ny * w + nx;
                            if (visited[ni])
                            {
                                continue;
                            }

                            if (IslandConfigTopDown.IsNpcLand(data.GetZone(nx, ny)))
                            {
                                visited[ni] = true;
                                queue.Enqueue((nx, ny));
                            }
                        }
                    }
                }
            }
        }

        private static readonly int[] DirX = { 0, 0, 1, -1 };
        private static readonly int[] DirY = { 1, -1, 0, 0 };

        private static void SplitPair(
            IslandDataTopDown data, Vector2Int origin,
            ZoneTypeTopDown lower, ZoneTypeTopDown upper)
        {
            // Collect all tiles that have the lower zone type
            // (parser assigned same color to both levels).
            var positions = new List<(int x, int y, float dist)>();

            for (int x = 0; x < data.Width; x++)
            {
                for (int y = 0; y < data.Height; y++)
                {
                    ZoneTypeTopDown zone = data.GetZone(x, y);
                    if (zone == lower || zone == upper)
                    {
                        float dx = x - origin.x;
                        float dy = y - origin.y;
                        positions.Add((x, y, dx * dx + dy * dy));
                    }
                }
            }

            if (positions.Count == 0)
            {
                return;
            }

            // Sort by distance, closer half gets lower level.
            positions.Sort((a, b) => a.dist.CompareTo(b.dist));
            int midpoint = positions.Count / 2;

            for (int i = 0; i < positions.Count; i++)
            {
                (int x, int y, float _) = positions[i];
                data.SetZone(x, y, i < midpoint ? lower : upper);
            }
        }
    }
}
