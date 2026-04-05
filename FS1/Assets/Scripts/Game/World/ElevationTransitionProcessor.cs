namespace FS1.Game.World
{
    /// <summary>
    /// Post-processes IslandData to insert slope tiles at elevation boundaries.
    /// A slope is placed on the lower-elevation tile facing toward the higher tile.
    /// </summary>
    public static class ElevationTransitionProcessor
    {
        private static readonly int[] DirX = { 0, 0, 1, -1 };
        private static readonly int[] DirY = { 1, -1, 0, 0 };
        private static readonly TileType[] SlopeTiles =
        {
            TileType.SlopeNorth,
            TileType.SlopeSouth,
            TileType.SlopeEast,
            TileType.SlopeWest
        };

        /// <summary>
        /// Scans all tiles and places slopes where adjacent elevation
        /// differs by exactly 1. Skips water tiles.
        /// </summary>
        public static void Process(IslandData data)
        {
            int w = data.Width;
            int h = data.Height;

            for (int x = 0; x < w; x++)
            {
                for (int y = 0; y < h; y++)
                {
                    int elev = data.GetElevation(x, y);
                    if (elev < 0)
                    {
                        continue;
                    }

                    TileType current = data.GetTile(x, y);
                    if (IsWater(current))
                    {
                        continue;
                    }

                    // Check 4 cardinal neighbors.
                    for (int d = 0; d < 4; d++)
                    {
                        int nx = x + DirX[d];
                        int ny = y + DirY[d];

                        if (nx < 0 || nx >= w || ny < 0 || ny >= h)
                        {
                            continue;
                        }

                        int neighborElev = data.GetElevation(nx, ny);

                        // Place slope on the lower tile facing the higher.
                        if (neighborElev == elev + 1
                            && !IsWater(data.GetTile(nx, ny)))
                        {
                            data.SetTile(x, y, SlopeTiles[d]);
                            break;
                        }
                    }
                }
            }
        }

        private static bool IsWater(TileType tile)
        {
            return tile == TileType.Water || tile == TileType.DeepWater;
        }
    }
}
