using System;
using UnityEngine;
using UnityEngine.Tilemaps;
using FS1.Core.Config;

using FS1.Game.World.Coords;

namespace FS1.Game.World.Homestead
{
    public sealed class SettlementRuleBasedTileMapBuilder : MonoBehaviour
    {
        [SerializeField] private Tilemap groundTilemap;
        [SerializeField] private TileCatalog tileCatalog;
        [SerializeField] private GameConfig gameConfig;

        public void Build()
        {
            ValidateReferences();

            int mapSize = gameConfig.HomesteadMapSideLengthInTiles;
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

            if (gameConfig == null)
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
