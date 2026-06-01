using UnityEngine;

namespace FS1.Core.Ocean
{
    public static class OceanCoordConverter
    {
        public const int TileSize = 64;

        /// <summary>
        /// Returns the screen-space position (Unity UI, Y-up) of the bottom-left corner
        /// of the tile at world (worldX, worldY). camTilePos is the fractional camera
        /// position — its fractional part already encodes sub-pixel scrolling, so callers
        /// do NOT pass subPixelOffset separately.
        /// </summary>
        public static Vector2 WorldToScreen(
            float worldX, float worldY,
            Vector2 camTilePos,
            float screenHeight, float zoom = 1f)
        {
            float dx = GetWrapAround(camTilePos.x, worldX);
            float dy = worldY - camTilePos.y;
            float ts = TileSize * zoom;
            return new Vector2(dx * ts, screenHeight - (dy + 1f) * ts);
        }

        public static float GetWrapAround(float x1, float x2)
        {
            float d = x2 - x1;
            float halfCols = WorldTilemapData.Columns * 0.5f;
            if (d > halfCols) return d - WorldTilemapData.Columns;
            if (-d > halfCols) return d + WorldTilemapData.Columns;
            return d;
        }
    }
}
