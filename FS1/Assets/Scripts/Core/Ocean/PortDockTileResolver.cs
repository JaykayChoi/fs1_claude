using UnityEngine;

namespace FS1.Core.Ocean
{
    /// <summary>
    /// Resolves the navigable "dock tile" the fleet actually sails to for a port.
    /// Port markers can sit on a tile the server rejects as a move target
    /// (e.g. Santiago: the port tile itself; Seville: outright land), so callers
    /// must never send port.PosX/Y as the navigation goal. This helper snaps off
    /// the port tile with strict orthogonal-first priority and a fleet-bias
    /// tie-break.
    ///
    /// Extracted from OceanSceneManager so non-scene consumers (e.g. the
    /// Homestead ocean-button red-dot enter-proximity check) share the exact same
    /// dock resolution as the Ocean port-click Enter/Move decision — the two
    /// judgments must never disagree.
    /// </summary>
    public static class PortDockTileResolver
    {
        /// <summary>
        /// Default search radius. A 31x31 window is overkill for any current
        /// port; the cost is one IsLand call per candidate (~961 max) which is
        /// invisible at the event-driven cadence of every caller.
        /// </summary>
        public const int DefaultSearchRadius = 15;

        /// <summary>
        /// Finds the navigable tile nearest the port (squared-distance
        /// lexicographic: minimize distance-to-port first so straight-2 beats
        /// diagonal-2 at the same Chebyshev ring, then break ties by
        /// distance-to-fleet so the picked tile is on the ship's side).
        /// The port tile itself is excluded. X wraps (cylinder world); Y is
        /// bounded. Returns the raw port position when no navigable tile exists
        /// within the radius (callers treat that as "no dock").
        /// </summary>
        public static Vector2 Find(
            int portX, int portY, Vector2 fleetPos, WorldTilemapData tilemap,
            int searchRadius = DefaultSearchRadius)
        {
            int bestDist2Port = int.MaxValue;
            float bestDist2Fleet = float.MaxValue;
            Vector2 best = new Vector2(portX, portY);

            int r = searchRadius;
            for (int dy = -r; dy <= r; dy++)
            {
                int ny = portY + dy;
                if (ny < 0 || ny >= WorldTilemapData.Rows) continue;
                for (int dx = -r; dx <= r; dx++)
                {
                    if (dx == 0 && dy == 0) continue;

                    // Early reject by port-distance: we can never improve on
                    // bestDist2Port unless this candidate's port-distance is
                    // <= it. Skips most of the inner work for far cells.
                    int dist2Port = dx * dx + dy * dy;
                    if (dist2Port > bestDist2Port) continue;

                    int nx = ((portX + dx) % WorldTilemapData.Columns + WorldTilemapData.Columns) % WorldTilemapData.Columns;

                    // Single-tile land check. Equivalent to OceanCollision.IsBlocked
                    // at this call site: IsBlocked is y-out-of-bounds || IsLand,
                    // and ny is already bounds-guarded above while nx is wrapped.
                    if (tilemap.IsLand(nx, ny)) continue;

                    // Only X wraps (cylinder world); Y is bounded and used raw.
                    float wdx = OceanCoordConverter.GetWrapAround(fleetPos.x, nx);
                    float wdy = fleetPos.y - ny;
                    float dist2Fleet = wdx * wdx + wdy * wdy;

                    if (dist2Port < bestDist2Port ||
                        (dist2Port == bestDist2Port && dist2Fleet < bestDist2Fleet))
                    {
                        bestDist2Port = dist2Port;
                        bestDist2Fleet = dist2Fleet;
                        best = new Vector2(nx, ny);
                    }
                }
            }

            return best;
        }

        /// <summary>
        /// True when Find located a navigable dock tile (i.e. the result is not
        /// the raw port position fallback). Out param mirrors Find's return so
        /// callers needing the found/not-found distinction avoid re-scanning.
        /// </summary>
        public static bool TryFind(
            int portX, int portY, Vector2 fleetPos, WorldTilemapData tilemap,
            out Vector2 dockTile, int searchRadius = DefaultSearchRadius)
        {
            dockTile = Find(portX, portY, fleetPos, tilemap, searchRadius);
            return dockTile.x != portX || dockTile.y != portY;
        }
    }
}
