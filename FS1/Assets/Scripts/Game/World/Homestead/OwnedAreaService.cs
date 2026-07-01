using System;
using UnityEngine;

using FS1.Cms;
using FS1.Game.World.Coords;

namespace FS1.Game.World.Homestead
{
    public sealed class OwnedAreaService : IOwnedAreaService
    {
        // IHomesteadMapConfig 만 의존 — concrete GameConfig 를 끌어오지 않는 것이 규칙
        // (GameConfig.cs 상단 주석 참조). ExpansionCount 가 서버 데이터로 옮겨가도 이
        // 서비스는 인터페이스만 바라보므로 ctor 시그니처 변경 없이 백엔드만 교체 가능.
        private readonly IHomesteadMapConfig mapConfig;
        // 스텝별 확장 타일 수는 CMS TileExpansion 테이블(No=1..ExpansionCount)에서 읽는다.
        // ICmsProvider 는 프로젝트 싱글턴이라 Scoped 인 이 서비스에 주입해도 문제 없다.
        private readonly ICmsProvider cmsProvider;
        private int lastExpansionCount = -1;
        private BoundsInt currentBounds;

        public OwnedAreaService(IHomesteadMapConfig mapConfig, ICmsProvider cmsProvider)
        {
            this.mapConfig = mapConfig;
            // Recompute() 가 ctor 에서 CurrentSideLength → SumExpansionTileLength 를 타고
            // cmsProvider 를 읽으므로, 반드시 Recompute() 호출 전에 대입해야 한다.
            this.cmsProvider = cmsProvider;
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

        // 소유 영역 한 변 길이 = 초기 변 길이 + 확장 스텝별 타일 수의 누적 합.
        // 예전엔 스텝마다 동일한 상수(HomesteadExpansionStepSideLengthInTiles)를 곱했지만,
        // 이제 각 스텝의 증가량이 CMS TileExpansion[k].ExpansionTileLength 로 스텝마다 다를 수
        // 있으므로 곱셈이 아니라 1..ExpansionCount 행의 합으로 계산한다. 기하(중심 정렬/남쪽
        // 고정)는 Recompute() 가 이 side 값만 소비하므로 공식만 바뀌고 배치 규칙은 그대로다.
        public int CurrentSideLength => HomesteadInitialOwnedAreaSideLengthInTiles + SumExpansionTileLength(ExpansionCount);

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

        // 확장 스텝 1..count 의 ExpansionTileLength 를 누적한다.
        // 클램프: ExpansionCount 가 실제 TileExpansion 행 수를 넘어가면(데이터 부족/과다 카운트)
        // 존재하는 행까지만 더하고 멈춘다 — 없는 행을 조회해 인덱스 폴트/예외가 나는 일이 없도록
        // ContainsTileExpansion 으로 먼저 확인한다. TileExpansion 은 No 로 1-indexed 이므로
        // 스텝 k = 행 No k 이다.
        private int SumExpansionTileLength(int count)
        {
            if (cmsProvider == null)
            {
                return 0;
            }

            int sum = 0;
            for (int step = 1; step <= count; step++)
            {
                if (!cmsProvider.ContainsTileExpansion(step))
                {
                    break;
                }
                sum += cmsProvider.GetTileExpansion(step).ExpansionTileLength;
            }
            return sum;
        }

        private const int MaxOwnedAreaSideLength = 100;

        private static int HomesteadInitialOwnedAreaSideLengthInTiles => FS1.Cms.HomesteadInitialOwnedAreaSideLengthInTiles.Value;
    }
}
