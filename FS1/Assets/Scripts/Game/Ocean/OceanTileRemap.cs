using FS1.Core.Ocean;

namespace FS1.Game.Ocean
{
    /// <summary>
    /// Maps raw tilemap byte values (0-255) to visual tile column indices
    /// in worldTileset.png.
    ///
    /// Simplified 2-tile layout: 0 = ocean, 1 = land.
    /// Uses the same threshold as collision (WorldTilemapData.LandByteThreshold) so
    /// there are no "coastal water" tiles that look like ocean but block movement.
    /// </summary>
    public static class OceanTileRemap
    {
        public static int ToVisual(byte raw)
        {
            return raw < WorldTilemapData.LandByteThreshold ? 0 : 1;
        }
    }
}
