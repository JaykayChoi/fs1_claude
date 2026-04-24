using UnityEngine;

namespace FS1.Game.Ocean
{
    public sealed class WorldTilemapData
    {
        public const int Columns = 2160;
        public const int Rows = 1080;

        /// <summary>
        /// Bytes with value >= LandByteThreshold are land; below are ocean.
        /// Matches the reference game (map.ts collisionAt).
        /// </summary>
        public const byte LandByteThreshold = 50;

        private readonly byte[] tiles;

        public WorldTilemapData(byte[] raw)
        {
            tiles = raw;
        }

        public byte GetTile(int x, int y)
        {
            x = ((x % Columns) + Columns) % Columns;
            if (y < 0 || y >= Rows) return LandByteThreshold;
            return tiles[y * Columns + x];
        }

        public bool IsLand(int x, int y) => GetTile(x, y) >= LandByteThreshold;
    }
}
