using System;
using UnityEngine;
using UnityEngine.Tilemaps;
using FS1.Core.Config;

namespace FS1.Game.World
{
    public sealed class SettlementRuleBasedTileMapBuilder : MonoBehaviour
    {
        [SerializeField] private Tilemap groundTilemap;
        [SerializeField] private TileCatalog tileCatalog;
        [SerializeField] private GameConfig gameConfig;

        private int[,] tileIds;
        private int mapSize;

        private void Start()
        {
            Build();
        }

        public void Build()
        {
            ValidateReferences();

            mapSize = gameConfig.HomesteadMapSideLengthInTiles;
            tileIds = new int[mapSize, mapSize];

            groundTilemap.ClearAllTiles();

            for (int y = 0; y < mapSize; y++)
            {
                for (int x = 0; x < mapSize; x++)
                {
                    int tileId = ResolveTileId(x, y);
                    tileIds[x, y] = tileId;

                    TileBase tile = tileCatalog.GetTile(tileId);
                    if (tile == null)
                    {
                        continue;
                    }

                    groundTilemap.SetTile(ToUnityCell(x, y), tile);
                }
            }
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

            if (gameConfig == null)
            {
                throw new InvalidOperationException("[SettlementRuleBasedTileMapBuilder] GameConfig is missing.");
            }
        }

        private static Vector3Int ToUnityCell(int x, int y)
        {
            return new Vector3Int(x, y, 0);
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
            int coastLine = gameConfig.HomesteadSeaBandWidth;
            int offset = coastLine - y;

            if (offset >= gameConfig.HomesteadSandSeaBandWidth)
            {
                return TerrainKind.Sea;
            }

            if (offset >= 0)
            {
                return TerrainKind.SandSea;
            }

            if (offset >= -gameConfig.HomesteadSandBandWidth)
            {
                return TerrainKind.Sand;
            }

            if (offset >= -(gameConfig.HomesteadSandBandWidth + gameConfig.HomesteadGrassSandBandWidth))
            {
                return TerrainKind.GrassSand;
            }

            return TerrainKind.Grass;
        }

        public int GetTileId(int x, int y)
        {
            if (tileIds == null)
            {
                throw new InvalidOperationException("[SettlementRuleBasedTileMapBuilder] Tilemap has not been built yet.");
            }

            if (x < 0 || x >= mapSize || y < 0 || y >= mapSize)
            {
                throw new ArgumentOutOfRangeException($"Invalid tile coordinate: x={x}, y={y}");
            }

            return tileIds[x, y];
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
