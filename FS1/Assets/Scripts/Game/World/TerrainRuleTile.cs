// UNUSED: This file is kept as a fallback for tile-based rendering
// (IslandTilemapBuilder.useSectionRendering = false).
// The active system uses section-based sprite rendering instead.
// Required tile assets were moved to: backup/tile-based-ground-tiles/
using UnityEngine;
using UnityEngine.Tilemaps;

namespace FS1.Game.World
{
    /// <summary>
    /// Custom RuleTile that matches neighbors by TileType.
    /// Neighbor values 3+ map to TileType enum values (offset by 3).
    /// </summary>
    public sealed class TerrainRuleTile : RuleTile
    {
        private const int NeighborTypeOffset = 3;

        public TileType TerrainType;

        /// <summary>
        /// Converts a TileType to a RuleTile neighbor ID for use in tiling rules.
        /// </summary>
        public static int ToNeighborId(TileType type)
        {
            return NeighborTypeOffset + (int)type;
        }

        public override bool RuleMatch(int neighbor, TileBase other)
        {
            var otherTerrain = other as TerrainRuleTile;

            switch (neighbor)
            {
                case TilingRuleOutput.Neighbor.This:
                    return otherTerrain != null
                        && otherTerrain.TerrainType == TerrainType;

                case TilingRuleOutput.Neighbor.NotThis:
                    return otherTerrain == null
                        || otherTerrain.TerrainType != TerrainType;

                default:
                    if (neighbor >= NeighborTypeOffset)
                    {
                        return otherTerrain != null
                            && (int)otherTerrain.TerrainType
                                == neighbor - NeighborTypeOffset;
                    }

                    return base.RuleMatch(neighbor, other);
            }
        }
    }
}
