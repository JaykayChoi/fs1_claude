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
    /// Creates TerrainRuleTile instances with transition rules for each terrain type.
    /// Edge and corner sprites are loaded from Resources/Art/Tiles.
    /// </summary>
    public static class TerrainRuleTileFactory
    {
        // Neighbor position indices in RuleTile default 3x3 grid.
        private const int Nw = 0;
        private const int N = 1;
        private const int Ne = 2;
        private const int W = 3;
        private const int E = 4;
        private const int Sw = 5;
        private const int S = 6;
        private const int Se = 7;

        private static readonly (TileType lower, TileType higher)[] BlendPairs =
        {
            (TileType.Grass, TileType.Dirt),
            (TileType.Grass, TileType.DirtPath),
            (TileType.Grass, TileType.Sand),
            (TileType.Grass, TileType.Cliff),
            (TileType.Sand, TileType.Water),
            (TileType.Water, TileType.DeepWater),
        };

        /// <summary>
        /// Creates a TerrainRuleTile for each TileType with transition rules.
        /// Returns an array indexed by TileType enum value.
        /// </summary>
        public static TerrainRuleTile[] CreateAll(Tile[][] baseVariants)
        {
            int count = System.Enum.GetValues(typeof(TileType)).Length;
            var ruleTiles = new TerrainRuleTile[count];

            for (int i = 0; i < count; i++)
            {
                var ruleTile = ScriptableObject.CreateInstance<TerrainRuleTile>();
                ruleTile.TerrainType = (TileType)i;
                ruleTile.m_DefaultSprite = baseVariants[i][0].sprite;
                ruleTile.m_TilingRules = new List<RuleTile.TilingRule>();
                ruleTiles[i] = ruleTile;
            }

            foreach ((TileType lower, TileType higher) in BlendPairs)
            {
                AddTransitionRules(ruleTiles[(int)lower], lower, higher);
            }

            // Append catch-all random variant rules as final fallback.
            for (int i = 0; i < count; i++)
            {
                Sprite[] sprites = ExtractSprites(baseVariants[i]);

                if (sprites.Length > 1)
                {
                    AddRandomVariantRule(ruleTiles[i], sprites);
                }
            }

            return ruleTiles;
        }

        private static void AddTransitionRules(
            TerrainRuleTile tile, TileType lower, TileType higher)
        {
            int otherId = TerrainRuleTile.ToNeighborId(higher);
            int thisId = RuleTile.TilingRuleOutput.Neighbor.This;
            string lowerName = TileTypeName(lower);
            string higherName = TileTypeName(higher);

            // Two cardinals = other: use inner tiles (75% other, base
            // terrain remains only in the corner facing the base region).
            TryAddRule(tile, lowerName, higherName, "inner-tl",
                (N, otherId), (W, otherId), (E, thisId), (S, thisId));
            TryAddRule(tile, lowerName, higherName, "inner-tr",
                (N, otherId), (E, otherId), (W, thisId), (S, thisId));
            TryAddRule(tile, lowerName, higherName, "inner-bl",
                (S, otherId), (W, otherId), (E, thisId), (N, thisId));
            TryAddRule(tile, lowerName, higherName, "inner-br",
                (S, otherId), (E, otherId), (W, thisId), (N, thisId));

            // Edges: 1 cardinal = other, opposite = this.
            TryAddRule(tile, lowerName, higherName, "top",
                (N, otherId), (S, thisId));
            TryAddRule(tile, lowerName, higherName, "bottom",
                (S, otherId), (N, thisId));
            TryAddRule(tile, lowerName, higherName, "left",
                (W, otherId), (E, thisId));
            TryAddRule(tile, lowerName, higherName, "right",
                (E, otherId), (W, thisId));

            // Diagonal only = other: use outer tiles (25% other, small
            // patch of other terrain in the corner).
            TryAddRule(tile, lowerName, higherName, "outer-tl",
                (Nw, otherId), (N, thisId), (W, thisId));
            TryAddRule(tile, lowerName, higherName, "outer-tr",
                (Ne, otherId), (N, thisId), (E, thisId));
            TryAddRule(tile, lowerName, higherName, "outer-bl",
                (Sw, otherId), (S, thisId), (W, thisId));
            TryAddRule(tile, lowerName, higherName, "outer-br",
                (Se, otherId), (S, thisId), (E, thisId));
        }

        private static void TryAddRule(
            TerrainRuleTile tile, string lowerName, string higherName,
            string position, params (int index, int value)[] neighbors)
        {
            string key = $"{lowerName}-{higherName}-{position}";
            Sprite sprite = LoadEdgeSprite(key);

            if (sprite == null)
            {
                return;
            }

            var rule = new RuleTile.TilingRule
            {
                m_Neighbors = new List<int> { 0, 0, 0, 0, 0, 0, 0, 0 },
                m_Sprites = new[] { sprite },
                m_Output = RuleTile.TilingRuleOutput.OutputSprite.Single,
            };

            foreach ((int index, int value) in neighbors)
            {
                rule.m_Neighbors[index] = value;
            }

            tile.m_TilingRules.Add(rule);
        }

        private static void AddRandomVariantRule(
            TerrainRuleTile tile, Sprite[] variants)
        {
            var rule = new RuleTile.TilingRule
            {
                m_Neighbors = new List<int> { 0, 0, 0, 0, 0, 0, 0, 0 },
                m_Sprites = variants,
                m_Output = RuleTile.TilingRuleOutput.OutputSprite.Random,
            };

            tile.m_TilingRules.Add(rule);
        }

        private static Sprite LoadEdgeSprite(string key)
        {
            string path = $"Art/Tiles/tile-edge-{key}";
            Texture2D texture = Resources.Load<Texture2D>(path);

            if (texture == null)
            {
                return null;
            }

            return Sprite.Create(
                texture,
                new Rect(0, 0, texture.width, texture.height),
                new Vector2(0.5f, 0.5f),
                texture.width);
        }

        private static Sprite[] ExtractSprites(Tile[] tiles)
        {
            var sprites = new Sprite[tiles.Length];

            for (int i = 0; i < tiles.Length; i++)
            {
                sprites[i] = tiles[i].sprite;
            }

            return sprites;
        }

        private static string TileTypeName(TileType type)
        {
            switch (type)
            {
                case TileType.Grass:     return "grass";
                case TileType.Dirt:      return "dirt";
                case TileType.DirtPath:  return "dirtpath";
                case TileType.Sand:      return "sand";
                case TileType.Water:     return "water";
                case TileType.DeepWater: return "deep";
                case TileType.Cliff:     return "cliff";
                default:                 return type.ToString().ToLowerInvariant();
            }
        }
    }
}
