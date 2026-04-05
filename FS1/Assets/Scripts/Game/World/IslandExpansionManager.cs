using System;
using UnityEngine;

namespace FS1.Game.World
{
    /// <summary>
    /// Manages island expansion levels.
    /// Tracks which zones are unlocked and provides unlock progression.
    /// </summary>
    public sealed class IslandExpansionManager : MonoBehaviour
    {
        [SerializeField]
        private IslandTilemapBuilder tilemapBuilder;

        [SerializeField, Range(0, 8)]
        private int currentLevel;

        public int CurrentLevel => currentLevel;

        public event Action<int> ExpansionLevelChanged;

        /// <summary>
        /// Returns true if the given zone is accessible at current level.
        /// </summary>
        public bool IsZoneUnlocked(ZoneType zone)
        {
            switch (zone)
            {
                case ZoneType.DeepWater:
                case ZoneType.ShallowWater:
                case ZoneType.Beach:
                    return true;
                case ZoneType.PlayerStart:
                    return true;
                case ZoneType.PlayerExpand1:
                    return currentLevel >= 1;
                case ZoneType.PlayerExpand2:
                    return currentLevel >= 2;
                case ZoneType.PlayerExpand3:
                    return currentLevel >= 3;
                case ZoneType.PlayerExpand4:
                    return currentLevel >= 4;
                case ZoneType.PlayerExpand5:
                    return currentLevel >= 5;
                case ZoneType.PlayerExpand6:
                    return currentLevel >= 6;
                case ZoneType.PlayerExpand7:
                    return currentLevel >= 7;
                case ZoneType.PlayerExpand8:
                    return currentLevel >= 8;
                case ZoneType.SharedFacility:
                    return true;
                case ZoneType.Dock:
                    return currentLevel >= 3;
                default:
                    // NPC lands are always accessible (not player-owned).
                    if (IslandConfig.IsNpcLand(zone))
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
