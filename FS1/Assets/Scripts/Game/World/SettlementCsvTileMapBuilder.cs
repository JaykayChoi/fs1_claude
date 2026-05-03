using System;
using UnityEngine;
using UnityEngine.Tilemaps;
using VContainer;

namespace FS1.Game.World
{
    public sealed class SettlementCsvTileMapBuilder : MonoBehaviour
    {
        private const int MapWidth = 200;
        private const int MapHeight = 200;

        [SerializeField] private TileCatalog tileCatalog;
        [SerializeField] private TextAsset terrainCsv;

        private TilemapBuilder tilemapBuilder;

        private int[,] tileIds;
        private int width;
        private int height;

        [Inject]
        public void Construct(TilemapBuilder tilemapBuilder)
        {
            this.tilemapBuilder = tilemapBuilder;
        }

        private void Start()
        {
            Build();
        }

        public void Build()
        {
            ValidateReferences();
            ParseCsv();
            RenderToTilemap();
        }

        private void ValidateReferences()
        {
            if (tilemapBuilder == null)
            {
                throw new InvalidOperationException("[SettlementCsvTileMapBuilder] TilemapBuilder not injected.");
            }

            if (tileCatalog == null)
            {
                throw new InvalidOperationException("[SettlementCsvTileMapBuilder] TileCatalog is missing.");
            }

            if (terrainCsv == null)
            {
                throw new InvalidOperationException("[SettlementCsvTileMapBuilder] Terrain CSV is missing.");
            }
        }

        private void ParseCsv()
        {
            string text = terrainCsv.text
                .Replace("\r\n", "\n")
                .Replace("\r", "\n")
                .Trim();

            string[] rows = text.Split('\n');

            height = rows.Length;

            if (height != MapHeight)
            {
                Debug.LogWarning($"[SettlementCsvTileMapBuilder] Expected {MapHeight} rows, CSV has {height}.");
            }

            string[] firstColumns = rows[0].Split(',');
            width = firstColumns.Length;

            if (width != MapWidth)
            {
                Debug.LogWarning($"[SettlementCsvTileMapBuilder] Expected {MapWidth} columns, CSV has {width}.");
            }

            tileIds = new int[width, height];

            for (int y = 0; y < height; y++)
            {
                string[] columns = rows[y].Split(',');

                if (columns.Length != width)
                {
                    throw new InvalidOperationException(
                        $"[SettlementCsvTileMapBuilder] Row {y}: expected {width} columns, got {columns.Length}."
                    );
                }

                for (int x = 0; x < width; x++)
                {
                    string raw = columns[x].Trim();

                    if (!int.TryParse(raw, out int tileId))
                    {
                        throw new InvalidOperationException(
                            $"[SettlementCsvTileMapBuilder] Invalid tile ID at x={x}, y={y}: '{raw}'"
                        );
                    }

                    tileIds[x, y] = tileId;
                }
            }
        }

        private void RenderToTilemap()
        {
            Tilemap groundBase = tilemapBuilder.GroundBase;

            if (groundBase != null)
            {
                groundBase.ClearAllTiles();
            }

            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    int tileId = tileIds[x, y];
                    TileBase tile = tileCatalog.GetTile(tileId);

                    if (tile != null && groundBase != null)
                    {
                        groundBase.SetTile(ToUnityCell(x, y), tile);
                    }
                }
            }
        }

        private static Vector3Int ToUnityCell(int x, int y)
        {
            return new Vector3Int(x, y, 0);
        }

        public int GetTileId(int x, int y)
        {
            if (tileIds == null)
            {
                throw new InvalidOperationException("[SettlementCsvTileMapBuilder] Tilemap has not been built yet.");
            }

            if (x < 0 || x >= width || y < 0 || y >= height)
            {
                throw new ArgumentOutOfRangeException($"Invalid tile coordinate: x={x}, y={y}");
            }

            return tileIds[x, y];
        }
    }
}
