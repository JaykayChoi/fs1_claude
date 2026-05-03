using System;
using UnityEngine;

namespace FS1.Game.World
{
    /// <summary>
    /// Owned-area cell bounds for the homestead. The NE corner is fixed at
    /// cell (0, 0); the area extends SW (-x, -y) as ExpansionCount grows.
    /// Sand strip and sea cells are static (NE of the fixed corner).
    /// </summary>
    public interface IOwnedAreaService
    {
        /// <summary>Inclusive cell range of the currently-owned area.</summary>
        BoundsInt CurrentBounds { get; }

        int ExpansionCount { get; }

        int CurrentSideLength { get; }

        bool Contains(Vector3Int cell);

        event Action<BoundsInt> BoundsChanged;
    }
}
