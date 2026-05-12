using System.Collections.Generic;
using UnityEngine;

namespace FS1.Game.World.Coords
{
    public sealed class GridCoordinateService : IGridCoordinateService
    {
        private readonly Grid grid;

        public GridCoordinateService(Grid grid)
        {
            this.grid = grid;
        }

        public Vector3Int WorldToCell(Vector3 worldPosition)
        {
            return grid.WorldToCell(worldPosition);
        }

        public Vector3 CellToWorld(Vector3Int cell)
        {
            return grid.CellToWorld(cell);
        }

        public Vector3 CellToCenterWorld(Vector3Int cell)
        {
            return grid.GetCellCenterWorld(cell);
        }

        public BoundsInt WorldAabbToCandidateCellBounds(Bounds worldAabb, int z = 0)
        {
            // Sample all 4 horizontal AABB corners and take inclusive min/max in cell
            // space. On an isometric grid the four world-corners do NOT map to a
            // rectangle in cell space, so the simple (min, max) approach would miss
            // cells. Sampling all corners is the conservative correct path.
            Vector3 min = worldAabb.min;
            Vector3 max = worldAabb.max;

            Vector3Int c0 = grid.WorldToCell(new Vector3(min.x, min.y, min.z));
            Vector3Int c1 = grid.WorldToCell(new Vector3(max.x, min.y, min.z));
            Vector3Int c2 = grid.WorldToCell(new Vector3(min.x, max.y, min.z));
            Vector3Int c3 = grid.WorldToCell(new Vector3(max.x, max.y, min.z));

            int xMin = Mathf.Min(Mathf.Min(c0.x, c1.x), Mathf.Min(c2.x, c3.x));
            int yMin = Mathf.Min(Mathf.Min(c0.y, c1.y), Mathf.Min(c2.y, c3.y));
            int xMax = Mathf.Max(Mathf.Max(c0.x, c1.x), Mathf.Max(c2.x, c3.x));
            int yMax = Mathf.Max(Mathf.Max(c0.y, c1.y), Mathf.Max(c2.y, c3.y));

            return new BoundsInt(xMin, yMin, z, xMax - xMin + 1, yMax - yMin + 1, 1);
        }

        public BoundsInt MakeFootprintBounds(Vector3Int anchor, Vector2Int size, int z = 0)
        {
            return new BoundsInt(anchor.x, anchor.y, z, size.x, size.y, 1);
        }

        public IEnumerable<Vector3Int> EnumerateCells(BoundsInt bounds)
        {
            for (int x = bounds.xMin; x < bounds.xMax; x++)
            {
                for (int y = bounds.yMin; y < bounds.yMax; y++)
                {
                    yield return new Vector3Int(x, y, bounds.zMin);
                }
            }
        }
    }
}
