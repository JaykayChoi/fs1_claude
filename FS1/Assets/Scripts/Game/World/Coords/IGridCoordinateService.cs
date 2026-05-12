using System.Collections.Generic;
using UnityEngine;

namespace FS1.Game.World.Coords
{
    /// <summary>
    /// Cell <-> world transforms for the active scene Grid. The only sanctioned
    /// path for gameplay code; manual iso math is forbidden (CLIENT_RULE.md
    /// principle: Grid API is the single source of truth for cell↔world).
    ///
    /// Lifetime is scene-scoped. Singleton-lifetime classes MUST NOT cache an
    /// instance past OnDestroy — re-resolve on each scene load.
    /// </summary>
    public interface IGridCoordinateService
    {
        Vector3Int WorldToCell(Vector3 worldPosition);

        Vector3 CellToWorld(Vector3Int cell);

        Vector3 CellToCenterWorld(Vector3Int cell);

        BoundsInt WorldAabbToCandidateCellBounds(Bounds worldAabb, int z = 0);

        BoundsInt MakeFootprintBounds(Vector3Int anchor, Vector2Int size, int z = 0);

        IEnumerable<Vector3Int> EnumerateCells(BoundsInt bounds);
    }
}
