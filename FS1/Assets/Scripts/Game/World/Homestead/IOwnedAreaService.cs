using System;
using UnityEngine;

using FS1.Game.World.Coords;

namespace FS1.Game.World.Homestead
{
    /// <summary>
    /// Owned-area cell bounds for the homestead. Bottom-left is anchored at a
    /// fixed Y origin (baseOrigin = (mapSize - 100) / 2); the area expands
    /// leftward (−X) as ExpansionCount grows. Y origin stays fixed.
    /// </summary>
    public interface IOwnedAreaService
    {
        /// <summary>Inclusive cell range of the currently-owned area.</summary>
        BoundsInt CurrentBounds { get; }

        /// <summary>Final expandable area (e.g. 100×100 centred in the map).</summary>
        BoundsInt MaxBounds { get; }

        /// <summary>Full visual map bounds (e.g. 200×200 starting at origin).</summary>
        BoundsInt MapBounds { get; }

        int ExpansionCount { get; }

        int CurrentSideLength { get; }

        bool Contains(Vector3Int cell);

        /// <summary>
        /// Recompute the owned-area bounds from the current expansion count and fire
        /// <see cref="BoundsChanged"/>. Called after a successful tile expansion (the
        /// server-granted new count reaches the client via L2C.ExpandTile → AccountStore →
        /// HomesteadOwnedAreaBinder) so subscribers react without a relog.
        /// </summary>
        void Refresh();

        event Action<BoundsInt> BoundsChanged;
    }
}
