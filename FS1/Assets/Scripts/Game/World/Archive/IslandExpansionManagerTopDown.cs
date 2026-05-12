using System;
using UnityEngine;

using FS1.Game.World.Homestead;

using FS1.Game.World.Coords;

namespace FS1.Game.World.Archive
{
    /// <summary>
    /// Manages island expansion levels.
    /// Tracks which zones are unlocked and provides unlock progression.
    /// </summary>
    [System.Obsolete("TopDown view is archived - do not extend.", error: false)]
    public sealed class IslandExpansionManagerTopDown : MonoBehaviour
    {
        [SerializeField]
        private IslandTilemapBuilderTopDown tilemapBuilder;

        [SerializeField, Range(0, 8)]
        private int currentLevel;

        public int CurrentLevel => currentLevel;

        public event Action<int> ExpansionLevelChanged;

        /// <summary>
        /// Returns true if the given zone is accessible at current level.
        /// </summary>
        public bool IsZoneUnlocked(ZoneTypeTopDown zone)
        {
            switch (zone)
            {
                case ZoneTypeTopDown.DeepWater:
                case ZoneTypeTopDown.ShallowWater:
                case ZoneTypeTopDown.Beach:
                    return true;
                case ZoneTypeTopDown.PlayerStart:
                    return true;
                case ZoneTypeTopDown.PlayerExpand1:
                    return currentLevel >= 1;
                case ZoneTypeTopDown.PlayerExpand2:
                    return currentLevel >= 2;
                case ZoneTypeTopDown.PlayerExpand3:
                    return currentLevel >= 3;
                case ZoneTypeTopDown.PlayerExpand4:
                    return currentLevel >= 4;
                case ZoneTypeTopDown.PlayerExpand5:
                    return currentLevel >= 5;
                case ZoneTypeTopDown.PlayerExpand6:
                    return currentLevel >= 6;
                case ZoneTypeTopDown.PlayerExpand7:
                    return currentLevel >= 7;
                case ZoneTypeTopDown.PlayerExpand8:
                    return currentLevel >= 8;
                case ZoneTypeTopDown.SharedFacility:
                    return true;
                case ZoneTypeTopDown.Dock:
                    return currentLevel >= 3;
                default:
                    // NPC lands are always accessible (not player-owned).
                    if (IslandConfigTopDown.IsNpcLand(zone))
                    {
                        return true;
                    }
                    return false;
            }
        }

        /// <summary>
        /// Unlocks the next expansion level if not already at max.
        /// </summary>
        public bool UnlockNextExpansion()
        {
            if (currentLevel >= 8)
            {
                return false;
            }

            currentLevel++;
            ExpansionLevelChanged?.Invoke(currentLevel);
            return true;
        }

        /// <summary>
        /// Sets the expansion level directly (e.g. from saved data).
        /// </summary>
        public void SetLevel(int level)
        {
            currentLevel = Mathf.Clamp(level, 0, 8);
            ExpansionLevelChanged?.Invoke(currentLevel);
        }
    }
}
