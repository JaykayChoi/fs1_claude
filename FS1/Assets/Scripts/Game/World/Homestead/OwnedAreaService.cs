using System;
using UnityEngine;

using FS1.Game.World.Coords;

namespace FS1.Game.World.Homestead
{
    public sealed class OwnedAreaService : IOwnedAreaService
    {
        // IHomesteadMapConfig 만 의존 — concrete GameConfig 를 끌어오지 않는 것이 규칙
        // (GameConfig.cs 상단 주석 참조). ExpansionCount 가 서버 데이터로 옮겨가도 이
        // 서비스는 인터페이스만 바라보므로 ctor 시그니처 변경 없이 백엔드만 교체 가능.
        private readonly IHomesteadMapConfig mapConfig;
        private int lastExpansionCount = -1;
        private BoundsInt currentBounds;

        public OwnedAreaService(IHomesteadMapConfig mapConfig)
        {
            this.mapConfig = mapConfig;
            Recompute();
        }

        public BoundsInt CurrentBounds
        {
            get
            {
                // expansionCount 가 Inspector 에서 바뀌면 지연 재계산. 향후 서버 푸시로 교체되면
                // Refresh() 명시 호출 경로가 단일 진실이 되고 이 lazy check 는 제거 가능.
                if (mapConfig != null && mapConfig.ExpansionCount != lastExpansionCount)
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
                int mapSize = mapConfig != null ? mapConfig.MapSideLengthInTiles : 200;
                int origin = (mapSize - MaxOwnedAreaSideLength) / 2;
                return new BoundsInt(origin, origin, 0, MaxOwnedAreaSideLength, MaxOwnedAreaSideLength, 1);
            }
        }

        public BoundsInt MapBounds
        {
            get
            {
                int mapSize = mapConfig != null ? mapConfig.MapSideLengthInTiles : 200;
                return new BoundsInt(0, 0, 0, mapSize, mapSize, 1);
            }
        }

        public int ExpansionCount => mapConfig != null ? mapConfig.ExpansionCount : 0;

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
            int mapSize = mapConfig != null ? mapConfig.MapSideLengthInTiles : 200;
            int baseOrigin = (mapSize - MaxOwnedAreaSideLength) / 2;
            int originX = baseOrigin + (MaxOwnedAreaSideLength - side) / 2;
            int originY = baseOrigin;
            currentBounds = new BoundsInt(originX, originY, 0, side, side, 1);
            lastExpansionCount = mapConfig != null ? mapConfig.ExpansionCount : 0;
            BoundsChanged?.Invoke(currentBounds);
        }

        private const int MaxOwnedAreaSideLength = 100;

        private static int HomesteadInitialOwnedAreaSideLengthInTiles => FS1.Cms.HomesteadInitialOwnedAreaSideLengthInTiles.Value;

        private static int HomesteadExpansionStepSideLengthInTiles => FS1.Cms.HomesteadExpansionStepSideLengthInTiles.Value;
    }
}
