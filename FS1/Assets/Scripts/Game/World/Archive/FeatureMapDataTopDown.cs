// UNUSED: Legacy feature map system. Superseded by passability.json + section rendering.
// Data file moved to: backup/legacy-feature-map/
using System;
using System.Collections.Generic;

using FS1.Game.World.Homestead;

using FS1.Game.World.Coords;

namespace FS1.Game.World.Archive
{
    /// <summary>
    /// Root container for a JSON-defined feature map describing island layout.
    /// </summary>
    [Serializable]
    [System.Obsolete("TopDown view is archived - do not extend.", error: false)]
    public sealed class FeatureMapDataTopDown
    {
        public int width;
        public int height;
        public string[] terrain;
        public List<FeatureRegion> regions;
        public FeatureRect playerStart;
        public FeatureRect dock;
    }

    /// <summary>
    /// A named rectangular region with semantic flags and spawn density data.
    /// </summary>
    [Serializable]
    public sealed class FeatureRegion
    {
        public string name;
        public FeatureRect rect;

        /// <summary>
        /// Terrain tile type name for this region (e.g. "GrassLush", "Sand"). Parsed as TileTypeTopDown enum.
        /// </summary>
        public string terrain;

        /// <summary>
        /// Flags: "player", "npc", "shared", "beach", "water", "deepwater", "dock".
        /// </summary>
        public List<string> flags;

        /// <summary>
        /// True if this region is the player starting area.
        /// </summary>
        public bool isPlayerStart;

        /// <summary>
        /// True if this region is an NPC settlement.
        /// </summary>
        public bool isNpcSettlement;

        /// <summary>
        /// True if this region is a dock area.
        /// </summary>
        public bool isDock;

        /// <summary>
        /// Grid offset applied when converting region coordinates to world grid coordinates.
        /// </summary>
        public int gridOffsetX;

        /// <summary>
        /// Grid offset applied when converting region coordinates to world grid coordinates.
        /// </summary>
        public int gridOffsetY;

        /// <summary>
        /// Base elevation level for this region (0=beach, 1=lowland, 2=midland, 3=highland).
        /// </summary>
        public int elevation;

        /// <summary>
        /// Probability [0,1] that a tree spawns on each tile in this region.
        /// </summary>
        public float treeDensity;

        /// <summary>
        /// Probability [0,1] that a rock spawns on each tile in this region.
        /// </summary>
        public float rockDensity;

        /// <summary>
        /// Probability [0,1] that grass/foliage spawns on each tile in this region.
        /// </summary>
        public float grassDensity;

        /// <summary>
        /// Tree type sprite names for this region (e.g. "palm", "broadleaf", "pine").
        /// </summary>
        public string[] treeTypes;

        /// <summary>
        /// True if this region borders water, enabling reed spawning.
        /// </summary>
        public bool isNearWater;

        /// <summary>
        /// True if this region is a ramp connecting two elevation levels.
        /// Ramp tiles are passable regardless of elevation difference.
        /// </summary>
        public bool isRamp;
    }

    /// <summary>
    /// Axis-aligned rectangle in tile coordinates (origin at bottom-left).
    /// </summary>
    [Serializable]
    public sealed class FeatureRect
    {
        public int x;
        public int y;

        public int width;
        public int height;
    }
}
