using UnityEngine;

namespace FS1.Game.Ocean
{
    /// <summary>
    /// Port of map.ts collisionAt() for the world map (non-port path).
    /// Checks 4 tile corners around the given float position.
    /// Blocked if any tile index is land (see WorldTilemapData.LandByteThreshold).
    /// </summary>
    public sealed class OceanCollision
    {
        private readonly WorldTilemapData tilemap;

        public OceanCollision(WorldTilemapData tilemap)
        {
            this.tilemap = tilemap;
        }

        public bool IsBlocked(Vector2 pos)
        {
            if (IsOutOfBounds(pos)) return true;

            int x = Mathf.FloorToInt(pos.x);
            int y = Mathf.FloorToInt(pos.y);

            return tilemap.IsLand(x, y)
                || tilemap.IsLand(x + 1, y)
                || tilemap.IsLand(x, y + 1)
                || tilemap.IsLand(x + 1, y + 1);
        }

        private static bool IsOutOfBounds(Vector2 pos) =>
            pos.y < 0f || pos.y + 1f >= WorldTilemapData.Rows;
    }
}
