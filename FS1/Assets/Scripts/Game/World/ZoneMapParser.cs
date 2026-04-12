using System.Collections.Generic;
using UnityEngine;

namespace FS1.Game.World
{
    /// <summary>
    /// Parses an AI-generated flat-color zone map image directly into a
    /// TileType grid. Colors are quantized to the nearest known tile color.
    /// </summary>
    public static class ZoneMapParser
    {
        private static readonly (Color32 color, TileType tile, float density)[] Palette =
        {
            // Deep ocean (flat zone map + painted map_v4 colors).
            (new Color32(  2,   7, 107, 255), TileType.DeepWater, 0f),
            (new Color32(  0,   0, 128, 255), TileType.DeepWater, 0f),
            (new Color32( 20,  53,  91, 255), TileType.DeepWater, 0f),
            (new Color32( 22,  56,  87, 255), TileType.DeepWater, 0f),
            (new Color32( 15,  40,  75, 255), TileType.DeepWater, 0f),

            // Shallow water.
            (new Color32( 66, 134, 197, 255), TileType.Water,     0f),
            (new Color32( 65, 131, 191, 255), TileType.Water,     0f),
            (new Color32( 68, 136, 204, 255), TileType.Water,     0f),
            (new Color32( 27, 102, 124, 255), TileType.Water,     0f),
            (new Color32( 40, 120, 140, 255), TileType.Water,     0f),
            (new Color32( 50, 150, 160, 255), TileType.Water,     0f),
            (new Color32( 80, 180, 170, 255), TileType.Water,     0f),
            (new Color32(100, 202, 181, 255), TileType.Water,     0f),
            (new Color32(116, 209, 178, 255), TileType.Water,     0f),
            (new Color32(142, 205, 174, 255), TileType.Water,     0f),
            (new Color32( 90, 192, 176, 255), TileType.Water,     0f),
            (new Color32( 64, 167, 166, 255), TileType.Water,     0f),
            (new Color32( 59, 161, 165, 255), TileType.Water,     0f),

            // Sand (golden / warm tones).
            (new Color32(224, 192,   0, 255), TileType.Sand,      0f),
            (new Color32(255, 215,   0, 255), TileType.Sand,      0f),
            (new Color32(166, 165,  76, 255), TileType.Sand,      0f),
            (new Color32(190, 175,  70, 255), TileType.Sand,      0f),
            (new Color32(200, 180,  90, 255), TileType.Sand,      0f),
            (new Color32(252, 221, 139, 255), TileType.Sand,      0f),
            (new Color32(248, 217, 134, 255), TileType.Sand,      0f),
            (new Color32(246, 218, 135, 255), TileType.Sand,      0f),
            (new Color32(230, 210, 120, 255), TileType.Sand,      0f),

            // Grass (bright green, painted style).
            (new Color32( 11, 251,   6, 255), TileType.Grass,  0f),
            (new Color32(  0, 255,   0, 255), TileType.Grass,  0f),
            (new Color32(127, 147,  48, 255), TileType.Grass,  0f),
            (new Color32(128, 148,  49, 255), TileType.Grass,  0f),
            (new Color32(159, 204,  53, 255), TileType.Grass,  0f),
            (new Color32(147, 189,  52, 255), TileType.Grass,  0f),
            (new Color32(140, 180,  50, 255), TileType.Grass,  0f),
            (new Color32(170, 210,  60, 255), TileType.Grass,  0f),

            // Brown / dark green forest floor.
            (new Color32(131,  70,  23, 255), TileType.Grass,  0.08f),
            (new Color32(139,  69,  19, 255), TileType.Grass,  0.08f),
            (new Color32(160, 151,  64, 255), TileType.Grass,  0f),

            // Dirt path.
            (new Color32(211, 167, 106, 255), TileType.DirtPath,  0f),
            (new Color32(222, 184, 135, 255), TileType.DirtPath,  0f),
            (new Color32(218, 170, 106, 255), TileType.DirtPath,  0f),

            // Cliff / stairs / dock.
            (new Color32( 64,  64,  64, 255), TileType.Cliff,     0f),
            (new Color32(192, 192, 192, 255), TileType.Stairs,    0f),
            (new Color32(139,   0,   0, 255), TileType.Dock,      0f),
        };

        /// <summary>
        /// Parses a zone map texture into a TileType grid at the given
        /// resolution. Uses nearest-color matching.
        /// </summary>
        public static TileType[,] Parse(
            Texture2D source, int targetW, int targetH)
        {
            (TileType[,] tiles, float[,] _) = ParseWithDensity(source, targetW, targetH);
            return tiles;
        }

        /// <summary>
        /// Extracts per-tile tree density from a reference art map.
        /// Detects dark green tree canopy pixels and computes the ratio
        /// per grid cell.
        /// </summary>
        public static float[,] ExtractTreeDensity(
            Texture2D referenceMap, int targetW, int targetH)
        {
            var density = new float[targetW, targetH];
            int srcW = referenceMap.width;
            int srcH = referenceMap.height;
            float scaleX = (float)srcW / targetW;
            float scaleY = (float)srcH / targetH;

            for (int ty = 0; ty < targetH; ty++)
            {
                for (int tx = 0; tx < targetW; tx++)
                {
                    int x0 = Mathf.FloorToInt(tx * scaleX);
                    int y0 = Mathf.FloorToInt(ty * scaleY);
                    int x1 = Mathf.FloorToInt((tx + 1) * scaleX);
                    int y1 = Mathf.FloorToInt((ty + 1) * scaleY);
                    x1 = Mathf.Min(x1, srcW);
                    y1 = Mathf.Min(y1, srcH);

                    int total = 0;
                    int treePx = 0;

                    for (int py = y0; py < y1; py++)
                    {
                        for (int px = x0; px < x1; px++)
                        {
                            Color32 c = referenceMap.GetPixel(px, py);
                            total++;
                            if (IsTreeCanopy(c))
                            {
                                treePx++;
                            }
                        }
                    }

                    float ratio = total > 0
                        ? (float)treePx / total : 0f;

                    // Threshold: >15% canopy coverage = tree tile.
                    density[tx, ty] = ratio > 0.15f ? ratio : 0f;
                }
            }

            return density;
        }

        private static bool IsTreeCanopy(Color32 c)
        {
            return c.r < 96 && c.g > 64 && c.g < 144
                && c.b < 80 && c.g > c.r;
        }

        /// <summary>
        /// Parses a zone map texture into a TileType grid and a per-tile tree
        /// density grid at the given resolution. Uses nearest-color matching.
        /// </summary>
        public static (TileType[,] tiles, float[,] density) ParseWithDensity(
            Texture2D source, int targetW, int targetH)
        {
            var tiles = new TileType[targetW, targetH];
            var densityRaw = new float[targetW, targetH];
            float scaleX = (float)source.width / targetW;
            float scaleY = (float)source.height / targetH;

            for (int y = 0; y < targetH; y++)
            {
                for (int x = 0; x < targetW; x++)
                {
                    int srcX = Mathf.Clamp(
                        Mathf.FloorToInt(x * scaleX + scaleX * 0.5f),
                        0, source.width - 1);
                    int srcY = Mathf.Clamp(
                        Mathf.FloorToInt(y * scaleY + scaleY * 0.5f),
                        0, source.height - 1);

                    Color32 pixel = source.GetPixel(srcX, srcY);
                    (TileType tile, float d) = FindClosest(pixel);
                    tiles[x, y] = tile;
                    densityRaw[x, y] = d;
                }
            }

            // Cleanup pass: 3x3 majority vote to remove noise.
            var cleaned = new TileType[targetW, targetH];
            var density = new float[targetW, targetH];
            for (int x = 0; x < targetW; x++)
            {
                for (int y = 0; y < targetH; y++)
                {
                    cleaned[x, y] = MajorityVote(
                        tiles, targetW, targetH, x, y);
                    density[x, y] = densityRaw[x, y];
                }
            }

            // Watermark removal: bottom-right of image = high x, LOW y in grid.
            for (int x = targetW - 20; x < targetW; x++)
            {
                for (int y = 0; y < 20; y++)
                {
                    cleaned[x, y] = TileType.DeepWater;
                    density[x, y] = 0f;
                }
            }

            // Stairs: convert ALL cliff tiles in columns x:45-47
            // to Stairs, creating a passable path through the cliff.
            for (int x = 45; x < 48; x++)
            {
                if (x < 0 || x >= targetW)
                {
                    continue;
                }

                for (int y = 0; y < targetH; y++)
                {
                    if (cleaned[x, y] == TileType.Cliff)
                    {
                        cleaned[x, y] = TileType.Stairs;
                        density[x, y] = 0f;
                    }
                }
            }

            return (cleaned, density);
        }

        private static (TileType tile, float density) FindClosest(Color32 pixel)
        {
            int bestDist = int.MaxValue;
            TileType bestTile = TileType.DeepWater;
            float bestDensity = 0f;

            foreach ((Color32 color, TileType tile, float d) in Palette)
            {
                int dr = pixel.r - color.r;
                int dg = pixel.g - color.g;
                int db = pixel.b - color.b;
                int dist = dr * dr + dg * dg + db * db;

                if (dist < bestDist)
                {
                    bestDist = dist;
                    bestTile = tile;
                    bestDensity = d;
                }
            }

            return (bestTile, bestDensity);
        }

        private static TileType MajorityVote(
            TileType[,] tiles, int w, int h, int cx, int cy)
        {
            var counts = new Dictionary<TileType, int>();
            TileType best = tiles[cx, cy];
            int bestCount = 0;

            for (int dy = -1; dy <= 1; dy++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    int nx = cx + dx;
                    int ny = cy + dy;

                    if (nx < 0 || nx >= w || ny < 0 || ny >= h)
                    {
                        continue;
                    }

                    TileType t = tiles[nx, ny];
                    counts.TryGetValue(t, out int count);
                    count++;
                    counts[t] = count;

                    if (count > bestCount)
                    {
                        bestCount = count;
                        best = t;
                    }
                }
            }

            return best;
        }
    }
}
