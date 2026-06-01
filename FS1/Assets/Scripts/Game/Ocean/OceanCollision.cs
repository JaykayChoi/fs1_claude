using FS1.Core.Ocean;
using UnityEngine;

namespace FS1.Game.Ocean
{
    /// <summary>
    /// Software collision check for the ocean grid. Logical ship footprint is a
    /// single tile — the sprite is rendered larger for visual presence, but the
    /// ship's authoritative position is one tile cell. A position is blocked
    /// iff the tile it sits on is land.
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
            return tilemap.IsLand(x, y);
        }

        private static bool IsOutOfBounds(Vector2 pos) =>
            pos.y < 0f || pos.y >= WorldTilemapData.Rows;
    }
}
