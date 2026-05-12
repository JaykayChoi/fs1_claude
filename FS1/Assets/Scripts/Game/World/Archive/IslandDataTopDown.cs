using System;
using UnityEngine;

using FS1.Game.World.Homestead;

using FS1.Game.World.Coords;

namespace FS1.Game.World.Archive
{
    [Serializable]
    [System.Obsolete("TopDown view is archived - do not extend.", error: false)]
    public sealed class IslandDataTopDown
    {
        [SerializeField]
        private int width;

        [SerializeField]
        private int height;

        [SerializeField]
        private ZoneTypeTopDown[] zones;

        [SerializeField]
        private TileTypeTopDown[] tiles;

        [SerializeField]
        private Vector2Int playerStartPosition;

        [SerializeField]
        private Vector2Int dockPosition;

        public int Width => width;
        public int Height => height;
        public Vector2Int PlayerStartPosition => playerStartPosition;
        public Vector2Int DockPosition => dockPosition;

        public IslandDataTopDown(int width, int height)
        {
            this.width = width;
            this.height = height;
            zones = new ZoneTypeTopDown[width * height];
            tiles = new TileTypeTopDown[width * height];
        }

        public ZoneTypeTopDown GetZone(int x, int y)
        {
            return zones[y * width + x];
        }

        public void SetZone(int x, int y, ZoneTypeTopDown zone)
        {
            zones[y * width + x] = zone;
        }

        public TileTypeTopDown GetTile(int x, int y)
        {
            return tiles[y * width + x];
        }

        public void SetTile(int x, int y, TileTypeTopDown tile)
        {
            tiles[y * width + x] = tile;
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
        /// Derives TileTypeTopDown for every cell from its ZoneTypeTopDown.
        /// </summary>
        public void DeriveTilesFromZones()
        {
            for (int i = 0; i < zones.Length; i++)
            {
                tiles[i] = IslandConfigTopDown.ZoneToTile(zones[i]);
            }
        }
    }
}
