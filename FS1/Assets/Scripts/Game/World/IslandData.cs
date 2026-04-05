using System;
using UnityEngine;

namespace FS1.Game.World
{
    [Serializable]
    public sealed class IslandData
    {
        [SerializeField]
        private int width;

        [SerializeField]
        private int height;

        [SerializeField]
        private ZoneType[] zones;

        [SerializeField]
        private TileType[] tiles;

        [SerializeField]
        private int[] elevations;

        [SerializeField]
        private Vector2Int playerStartPosition;

        [SerializeField]
        private Vector2Int dockPosition;

        public int Width => width;
        public int Height => height;
        public Vector2Int PlayerStartPosition => playerStartPosition;
        public Vector2Int DockPosition => dockPosition;

        public IslandData(int width, int height)
        {
            this.width = width;
            this.height = height;
            zones = new ZoneType[width * height];
            tiles = new TileType[width * height];
            elevations = new int[width * height];
        }

        public ZoneType GetZone(int x, int y)
        {
            return zones[y * width + x];
        }

        public void SetZone(int x, int y, ZoneType zone)
        {
            zones[y * width + x] = zone;
        }

        public TileType GetTile(int x, int y)
        {
            return tiles[y * width + x];
        }

        public void SetTile(int x, int y, TileType tile)
        {
            tiles[y * width + x] = tile;
        }

        public int GetElevation(int x, int y)
        {
            return elevations[y * width + x];
        }

        public void SetElevation(int x, int y, int elevation)
        {
            elevations[y * width + x] = elevation;
        }

        public void SetPlayerStartPosition(Vector2Int position)
        {
            playerStartPosition = position;
        }

        public void SetDockPosition(Vector2Int position)
        {
            dockPosition = position;
        }

        /// <summary>
        /// Derives TileType and elevation for every cell from its ZoneType.
        /// </summary>
        public void DeriveTilesFromZones()
        {
            for (int i = 0; i < zones.Length; i++)
            {
                tiles[i] = IslandConfig.ZoneToTile(zones[i]);
                elevations[i] = IslandConfig.ZoneToElevation(zones[i]);
            }
        }
    }
}
