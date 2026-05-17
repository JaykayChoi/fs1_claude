using System;
using UnityEngine;
using UnityEngine.Serialization;
using UnityEngine.Tilemaps;
using FS1.Core.Config;

using FS1.Game.World.Coords;

namespace FS1.Game.World.Homestead
{
    public sealed class SettlementRuleBasedTileMapBuilder : MonoBehaviour
    {
        [SerializeField] private Tilemap groundTilemap;
        [SerializeField] private TileCatalog tileCatalog;

        // Inspector 슬롯은 concrete GameConfig 로 유지 — Unity 직렬화가 인터페이스를 직접
        // 직렬화하지 못하므로 SerializeField 는 concrete 일 수밖에 없다. 단 실제 런타임 읽기는
        // IHomesteadMapConfig 접근자만 사용해 GameConfig 의 다른 필드(Ocean / Pushd 등)
        // 가 본 빌더 본문에 새 나오지 않게 막는다. 전역 규칙: GameConfig.cs 상단 주석.
        // 이 컴포넌트는 DI 등록되지 않고 ConsoleCommand / HomesteadBakeMenu 에서 직접
        // 호출되므로 Pattern A (Inject) 대신 Pattern B (SerializeField + 캐스팅) 적용.
        // [FormerlySerializedAs("gameConfig")]: 리네임 전 직렬화 키 매핑 — 기존 씬/프리팹의
        // GameConfig 참조가 그대로 살아남는다. 제거하면 Inspector 슬롯이 비어 NRE.
        [FormerlySerializedAs("gameConfig")]
        [SerializeField] private GameConfig gameConfigAsset;
        private IHomesteadMapConfig MapConfig => gameConfigAsset;

        public void Build()
        {
            ValidateReferences();

            int mapSize = MapConfig.MapSideLengthInTiles;
            groundTilemap.ClearAllTiles();

            for (int y = 0; y < mapSize; y++)
            {
                for (int x = 0; x < mapSize; x++)
                {
                    TileBase tile = tileCatalog.GetTile(ResolveTileId(x, y));
                    if (tile == null)
                    {
                        continue;
                    }

                    groundTilemap.SetTile(new Vector3Int(x, y, 0), tile);
                }
            }

#if UNITY_EDITOR
            UnityEditor.EditorUtility.SetDirty(groundTilemap);
#endif
        }

        private void ValidateReferences()
        {
            if (groundTilemap == null)
            {
                throw new InvalidOperationException("[SettlementRuleBasedTileMapBuilder] Ground Tilemap is missing.");
            }

            if (tileCatalog == null)
            {
                throw new InvalidOperationException("[SettlementRuleBasedTileMapBuilder] TileCatalog is missing.");
            }

            if (gameConfigAsset == null)
            {
                throw new InvalidOperationException("[SettlementRuleBasedTileMapBuilder] GameConfig is missing.");
            }
        }

        private int ResolveTileId(int x, int y)
        {
            switch (ResolveTerrainKind(x, y))
            {
                case TerrainKind.Grass:
                    return 1 + PositiveHash(x, y, 101) % 4;

                case TerrainKind.GrassSand:
                    return 5 + PositiveModulo(x, 2);

                case TerrainKind.Sand:
                    return 7 + PositiveModulo(x, 4);

                case TerrainKind.SandSea:
                    return 11 + PositiveModulo(x, 4);

                case TerrainKind.Sea:
                    return 15 + PositiveHash(x, y, 202) % 4;

                default:
                    return 1;
            }
        }

        private static int PositiveHash(int x, int y, int salt)
        {
            unchecked
            {
                int h = x * 73856093 ^ y * 19349663 ^ salt * 83492791;
                return h & 0x7fffffff;
            }
        }

        private static int PositiveModulo(int value, int modulo)
        {
            return ((value % modulo) + modulo) % modulo;
        }

        private TerrainKind ResolveTerrainKind(int x, int y)
        {
            IHomesteadMapConfig cfg = MapConfig;
            int coastLine = cfg.SeaBandWidth;
            int offset = coastLine - y;

            if (offset >= cfg.SandSeaBandWidth)
            {
                return TerrainKind.Sea;
            }

            if (offset >= 0)
            {
                return TerrainKind.SandSea;
            }

            if (offset >= -cfg.SandBandWidth)
            {
                return TerrainKind.Sand;
            }

            if (offset >= -(cfg.SandBandWidth + cfg.GrassSandBandWidth))
            {
                return TerrainKind.GrassSand;
            }

            return TerrainKind.Grass;
        }

        public int GetTileId(int x, int y)
        {
            TileBase tile = groundTilemap.GetTile(new Vector3Int(x, y, 0));
            if (tile == null)
            {
                return -1;
            }

            return tileCatalog.GetTileId(tile);
        }

        private enum TerrainKind
        {
            Grass,
            GrassSand,
            Sand,
            SandSea,
            Sea
        }
    }
}
