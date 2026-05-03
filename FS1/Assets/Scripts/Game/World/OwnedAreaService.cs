using System;
using UnityEngine;
using FS1.Core.Config;

namespace FS1.Game.World
{
    public sealed class OwnedAreaService : IOwnedAreaService
    {
        private readonly GameConfig gameConfig;
        private int lastExpansionCount = -1;
        private BoundsInt currentBounds;

        public OwnedAreaService(GameConfig gameConfig)
        {
            this.gameConfig = gameConfig;
            Recompute();
        }

        public BoundsInt CurrentBounds
        {
            get
            {
                if (gameConfig != null && gameConfig.expansionCount != lastExpansionCount)
                {
                    Recompute();
                }
                return currentBounds;
            }
        }

        public int ExpansionCount => gameConfig != null ? gameConfig.expansionCount : 0;

        public int CurrentSideLength => HomesteadInitialOwnedAreaSideLengthInTiles + ExpansionCount * HomesteadExpansionStepSideLengthInTiles;

        public bool Contains(Vector3Int cell)
        {
            BoundsInt b = CurrentBounds;
            return cell.x >= b.xMin && cell.x <= b.xMax
                && cell.y >= b.yMin && cell.y <= b.yMax;
        }

        public event Action<BoundsInt> BoundsChanged;

        /// <summary>Force a recompute and fire BoundsChanged. Call after server data updates ExpansionCount.</summary>
        public void Refresh()
        {
            Recompute();
        }

        private void Recompute()
        {
            int side = CurrentSideLength;
            // Map is 200x200. Owned area is centered at (100, 100) and grows outward.
            // Cells: x in [100 - side/2, 100 - side/2 + side - 1], same for y.
            int min = MapCenter - side / 2;
            currentBounds = new BoundsInt(min, min, 0, side, side, 1);
            lastExpansionCount = gameConfig != null ? gameConfig.expansionCount : 0;
            BoundsChanged?.Invoke(currentBounds);
        }

        private const int MapCenter = 100;

        private static int HomesteadInitialOwnedAreaSideLengthInTiles => FS1.Cms.HomesteadInitialOwnedAreaSideLengthInTiles.Value;

        private static int HomesteadExpansionStepSideLengthInTiles => FS1.Cms.HomesteadExpansionStepSideLengthInTiles.Value;
    }
}
