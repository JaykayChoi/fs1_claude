using System;
using UnityEngine;

namespace FS1.Game.World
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

        int ExpansionCount { get; }

        int CurrentSideLength { get; }

        bool Contains(Vector3Int cell);

        event Action<BoundsInt> BoundsChanged;
    }
}
