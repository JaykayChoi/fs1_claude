using System;
using UnityEngine;
using FS1.Core.Config;

using FS1.Game.World.Coords;

namespace FS1.Game.World.Homestead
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

        public BoundsInt MaxBounds
        {
            get
            {
                int mapSize = gameConfig != null ? gameConfig.HomesteadMapSideLengthInTiles : 200;
                int origin = (mapSize - MaxOwnedAreaSideLength) / 2;
                return new BoundsInt(origin, origin, 0, MaxOwnedAreaSideLength, MaxOwnedAreaSideLength, 1);
            }
        }

        public BoundsInt MapBounds
        {
            get
            {
                int mapSize = gameConfig != null ? gameConfig.HomesteadMapSideLengthInTiles : 200;
                return new BoundsInt(0, 0, 0, mapSize, mapSize, 1);
            }
        }

        public int ExpansionCount => gameConfig != null ? gameConfig.expansionCount : 0;

        public int CurrentSideLength => HomesteadInitialOwnedAreaSideLengthInTiles + ExpansionCount * HomesteadExpansionStepSideLengthInTiles;

        public bool Contains(Vector3Int cell)
        {
            BoundsInt b = CurrentBounds;
            return cell.x >= b.xMin && cell.x < b.xMax
                && cell.y >= b.yMin && cell.y < b.yMax;
        }

        public event Action<BoundsInt> BoundsChanged;

        /// <summary>
        /// Force a recompute and fire BoundsChanged. Call after server data updates ExpansionCount.
        /// TODO: Must be invoked by the future area-expansion API once the player expands the homestead,
        /// otherwise subscribers (e.g. HomesteadCloudOverlayController) won't react to the new bounds
        /// until something else accesses CurrentBounds and triggers the lazy expansionCount check.
        /// </summary>
        public void Refresh()
        {
            Recompute();
        }

        private void Recompute()
        {
            int side = CurrentSideLength;
            int mapSize = gameConfig != null ? gameConfig.HomesteadMapSideLengthInTiles : 200;
            int baseOrigin = (mapSize - MaxOwnedAreaSideLength) / 2;
            int originX = baseOrigin + (MaxOwnedAreaSideLength - side) / 2;
            int originY = baseOrigin;
            currentBounds = new BoundsInt(originX, originY, 0, side, side, 1);
            lastExpansionCount = gameConfig != null ? gameConfig.expansionCount : 0;
            BoundsChanged?.Invoke(currentBounds);
        }

        private const int MaxOwnedAreaSideLength = 100;

        private static int HomesteadInitialOwnedAreaSideLengthInTiles => FS1.Cms.HomesteadInitialOwnedAreaSideLengthInTiles.Value;

        private static int HomesteadExpansionStepSideLengthInTiles => FS1.Cms.HomesteadExpansionStepSideLengthInTiles.Value;
    }
}
