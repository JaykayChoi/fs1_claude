// UNUSED: This file is kept as a fallback for tile-based rendering
// (IslandTilemapBuilder.useSectionRendering = false).
// The active system uses section-based sprite rendering instead.
// Required tile assets were moved to: backup/tile-based-ground-tiles/
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Tilemaps;

namespace FS1.Game.World
{
    /// <summary>
    /// Places edge and corner tiles on the tilemap to create natural terrain transitions.
    /// Checks 8 neighbors per tile and selects the correct directional edge/corner sprite.
    /// </summary>
    public static class TerrainTransitionProcessor
    {
        // Priority: higher number = higher priority terrain.
        private static readonly Dictionary<TileType, int> Priority =
            new Dictionary<TileType, int>
            {
                { TileType.Grass,     0 },
                { TileType.DirtPath,  1 },
                { TileType.Dirt,      2 },
                { TileType.Sand,      3 },
                { TileType.Water,     4 },
                { TileType.DeepWater, 5 },
                { TileType.Cliff,     6 },
            };

        // Cache of loaded edge tiles: key → Tile (null if not found).
        private static readonly Dictionary<string, Tile> TileCache =
            new Dictionary<string, Tile>();

        private static bool cacheInitialized;

        /// <summary>
        /// Iterates every tile in tileData and places edge/corner overlay tiles
        /// on the tilemap where neighboring terrain differs and the pair is blendable.
        /// </summary>
        public static void ApplyEdgeTiles(
            TileType[,] tileData, int width, int height,
            Tilemap tilemap, int halfW, int halfH)
        {
            if (!cacheInitialized)
            {
                PreloadEdgeTiles();
                cacheInitialized = true;
            }

            for (int x = 0; x < width; x++)
            {
                for (int y = 0; y < height; y++)
                {
                    TileType center = tileData[x, y];

                    if (!Priority.ContainsKey(center))
                    {
                        continue;
                    }

                    // Sample 8 neighbors (clamp to border).
                    TileType n  = Sample(tileData, x,     y + 1, width, height, center);
                    TileType ne = Sample(tileData, x + 1, y + 1, width, height, center);
                    TileType e  = Sample(tileData, x + 1, y,     width, height, center);
                    TileType se = Sample(tileData, x + 1, y - 1, width, height, center);
                    TileType s  = Sample(tileData, x,     y - 1, width, height, center);
                    TileType sw = Sample(tileData, x - 1, y - 1, width, height, center);
                    TileType w  = Sample(tileData, x - 1, y,     width, height, center);
                    TileType nw = Sample(tileData, x - 1, y + 1, width, height, center);

                    bool diffN  = IsHigherPriorityBlendable(center, n);
                    bool diffNE = IsHigherPriorityBlendable(center, ne);
                    bool diffE  = IsHigherPriorityBlendable(center, e);
                    bool diffSE = IsHigherPriorityBlendable(center, se);
                    bool diffS  = IsHigherPriorityBlendable(center, s);
                    bool diffSW = IsHigherPriorityBlendable(center, sw);
                    bool diffW  = IsHigherPriorityBlendable(center, w);
                    bool diffNW = IsHigherPriorityBlendable(center, nw);

                    string position = DeterminePosition(
                        diffN, diffNE, diffE, diffSE,
                        diffS, diffSW, diffW, diffNW);

                    if (position == null)
                    {
                        continue;
                    }

                    // Determine the dominant neighbor for this tile.
                    TileType other = DominantNeighbor(
                        center, n, ne, e, se, s, sw, w, nw);

                    string edgeKey = BuildEdgeKey(center, other, position);

                    if (!TileCache.TryGetValue(edgeKey, out Tile edgeTile)
                        || edgeTile == null)
                    {
                        continue;
                    }

                    var pos = new Vector3Int(x - halfW, y - halfH, 0);
                    tilemap.SetTile(pos, edgeTile);
                }
            }
        }

        private static void PreloadEdgeTiles()
        {
            // Blendable pairs: (base/lower-priority, other/higher-priority)
            var pairs = new (TileType lower, TileType higher)[]
            {
                (TileType.Grass,  TileType.Dirt),
                (TileType.Grass,  TileType.DirtPath),
                (TileType.Grass,  TileType.Sand),
                (TileType.Sand,   TileType.Water),
                (TileType.Water,  TileType.DeepWater),
            };

            string[] positions =
            {
                "top", "bottom", "left", "right",
                "outer-tl", "outer-tr", "outer-bl", "outer-br",
                "inner-tl", "inner-tr", "inner-bl", "inner-br",
            };

            foreach ((TileType lower, TileType higher) in pairs)
            {
                string baseName = TileTypeName(lower);
                string otherName = TileTypeName(higher);

                foreach (string pos in positions)
                {
                    string key = $"{baseName}-{otherName}-{pos}";
                    string resourcePath = $"Art/Tiles/tile-edge-{key}";
                    Texture2D texture = Resources.Load<Texture2D>(resourcePath);

                    if (texture != null)
                    {
                        var tile = ScriptableObject.CreateInstance<Tile>();
                        tile.sprite = Sprite.Create(
                            texture,
                            new Rect(0, 0, texture.width, texture.height),
                            new Vector2(0.5f, 0.5f),
                            texture.width);
                        tile.color = Color.white;
                        TileCache[key] = tile;
                    }
                    else
                    {
                        TileCache[key] = null;
                    }
                }
            }
        }

        private static string DeterminePosition(
            bool diffN, bool diffNE, bool diffE, bool diffSE,
            bool diffS, bool diffSW, bool diffW, bool diffNW)
        {
            // Cardinal edges take priority over corners.
            if (diffN && diffW && !diffE && !diffS)
            {
                return "outer-tl";
            }

            if (diffN && diffE && !diffW && !diffS)
            {
                return "outer-tr";
            }

            if (diffS && diffW && !diffE && !diffN)
            {
                return "outer-bl";
            }

            if (diffS && diffE && !diffW && !diffN)
            {
                return "outer-br";
            }

            if (diffN && !diffE && !diffS && !diffW)
            {
                return "top";
            }

            if (diffS && !diffN && !diffE && !diffW)
            {
                return "bottom";
            }

            if (diffW && !diffN && !diffS && !diffE)
            {
                return "left";
            }

            if (diffE && !diffN && !diffS && !diffW)
            {
                return "right";
            }

            // Inner corners: only the diagonal differs.
            if (diffNW && !diffN && !diffW)
            {
                return "inner-tl";
            }

            if (diffNE && !diffN && !diffE)
            {
                return "inner-tr";
            }

            if (diffSW && !diffS && !diffW)
            {
                return "inner-bl";
            }

            if (diffSE && !diffS && !diffE)
            {
                return "inner-br";
            }

            return null;
        }

        private static TileType DominantNeighbor(
            TileType center,
            TileType n, TileType ne, TileType e, TileType se,
            TileType s, TileType sw, TileType w, TileType nw)
        {
            TileType best = center;
            int bestPriority = Priority.TryGetValue(center, out int cp) ? cp : -1;

            TileType[] neighbors = { n, ne, e, se, s, sw, w, nw };

            foreach (TileType neighbor in neighbors)
            {
                if (!CanBlend(center, neighbor))
                {
                    continue;
                }

                if (Priority.TryGetValue(neighbor, out int np) && np > bestPriority)
                {
                    bestPriority = np;
                    best = neighbor;
                }
            }

            return best;
        }

        private static string BuildEdgeKey(
            TileType center, TileType other, string position)
        {
            // Base is the lower-priority tile (center), other is higher-priority.
            string baseName = TileTypeName(center);
            string otherName = TileTypeName(other);
            return $"{baseName}-{otherName}-{position}";
        }

        private static bool IsHigherPriorityBlendable(TileType center, TileType neighbor)
        {
            if (!CanBlend(center, neighbor))
            {
                return false;
            }

            if (!Priority.TryGetValue(center, out int cp)
                || !Priority.TryGetValue(neighbor, out int np))
            {
                return false;
            }

            return np > cp;
        }

        private static bool CanBlend(TileType a, TileType b)
        {
            if (a == b)
            {
                return false;
            }

            return IsPair(a, b, TileType.Grass, TileType.Dirt)
                || IsPair(a, b, TileType.Grass, TileType.DirtPath)
                || IsPair(a, b, TileType.Grass, TileType.Sand)
                || IsPair(a, b, TileType.Sand,  TileType.Water)
                || IsPair(a, b, TileType.Water,  TileType.DeepWater);
        }

        private static bool IsPair(TileType a, TileType b, TileType t1, TileType t2)
        {
            return (a == t1 && b == t2) || (a == t2 && b == t1);
        }

        private static TileType Sample(
            TileType[,] data, int x, int y, int width, int height, TileType fallback)
        {
            if (x < 0 || x >= width || y < 0 || y >= height)
            {
                return fallback;
            }

            return data[x, y];
        }

        private static string TileTypeName(TileType type)
        {
            switch (type)
            {
                case TileType.Grass:     return "grass";
                case TileType.Dirt:      return "dirt";
                case TileType.DirtPath:  return "dirt";
                case TileType.Sand:      return "sand";
                case TileType.Water:     return "water";
                case TileType.DeepWater: return "deepwater";
                case TileType.Cliff:     return "cliff";
                default:                 return type.ToString().ToLowerInvariant();
            }
        }
    }
}
