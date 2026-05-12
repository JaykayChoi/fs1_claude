// UNUSED: This file is kept as a fallback for tile-based rendering
// (IslandTilemapBuilderTopDown.useSectionRendering = false).
// The active system uses section-based sprite rendering instead.
// Required tile assets were moved to: backup/tile-based-ground-tiles/
using UnityEngine;
using UnityEngine.Tilemaps;

using FS1.Game.World.Homestead;

using FS1.Game.World.Coords;

namespace FS1.Game.World.Archive
{
    /// <summary>
    /// Custom RuleTile that matches neighbors by TileTypeTopDown.
    /// Neighbor values 3+ map to TileTypeTopDown enum values (offset by 3).
    /// </summary>
    [System.Obsolete("TopDown view is archived - do not extend.", error: false)]
    public sealed class TerrainRuleTileTopDown : RuleTile
    {
        private const int NeighborTypeOffset = 3;

        public TileTypeTopDown TerrainType;

        /// <summary>
        /// Converts a TileTypeTopDown to a RuleTile neighbor ID for use in tiling rules.
        /// </summary>
        public static int ToNeighborId(TileTypeTopDown type)
        {
            return NeighborTypeOffset + (int)type;
        }

        public override bool RuleMatch(int neighbor, TileBase other)
        {
            var otherTerrain = other as TerrainRuleTileTopDown;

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
