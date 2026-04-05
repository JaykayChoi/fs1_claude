using UnityEngine;
using UnityEngine.Tilemaps;
using FS1.Core.Utility;

namespace FS1.Game.World
{
    public sealed class IslandTilemapBuilder : MonoBehaviour
    {
        [Header("Data Source")]
        [Tooltip("Enable to use AI-generated island data.")]
        [SerializeField]
        private bool useAiGeneratedIsland;

        [SerializeField]
        private IslandDataAsset islandDataAsset;

        [Tooltip("Assign a JSON TextAsset to use FeatureMapGenerator instead of procedural generation.")]
        [SerializeField]
        private TextAsset featureMapJson;

        [Header("Procedural Fallback")]
        [SerializeField]
        private int islandWidth = 64;

        [SerializeField]
        private int islandHeight = 64;

        [Header("Tilemaps")]
        [SerializeField]
        private Tilemap groundTilemap;

        [SerializeField]
        private Tilemap waterColliderTilemap;

        private static readonly Color FallbackGrassLush =
            new Color(0.35f, 0.65f, 0.25f);
        private static readonly Color FallbackGrassSparse =
            new Color(0.50f, 0.60f, 0.30f);
        private static readonly Color FallbackGrassFlowers =
            new Color(0.40f, 0.70f, 0.35f);
        private static readonly Color FallbackDirt =
            new Color(0.60f, 0.45f, 0.25f);
        private static readonly Color FallbackFarmSoil =
            new Color(0.40f, 0.28f, 0.15f);
        private static readonly Color FallbackSand =
            new Color(0.86f, 0.78f, 0.55f);
        private static readonly Color FallbackRocky =
            new Color(0.50f, 0.50f, 0.50f);
        private static readonly Color FallbackJungle =
            new Color(0.13f, 0.55f, 0.13f);
        private static readonly Color FallbackWater =
            new Color(0.35f, 0.65f, 0.85f);
        private static readonly Color FallbackDeepWater =
            new Color(0.12f, 0.25f, 0.55f);
        private static readonly Color FallbackDirtPath =
            new Color(0.76f, 0.70f, 0.50f);
        private static readonly Color FallbackStonePath =
            new Color(0.55f, 0.55f, 0.55f);
        private static readonly Color FallbackWoodPlank =
            new Color(0.55f, 0.35f, 0.15f);
        private static readonly Color FallbackDock =
            new Color(0.55f, 0.27f, 0.07f);
        private static readonly Color FallbackSlope =
            new Color(0.60f, 0.55f, 0.40f);

        private ZoneType[,] zoneData;

        /// <summary>
        /// Variant tile sets per TileType index. Each entry is an array of
        /// loaded variants (01~N). Single-element arrays have no variants.
        /// </summary>
        private Tile[][] tileVariants;

        /// <summary>
        /// Zone data for use by expansion system. Null if procedural mode.
        /// </summary>
        public ZoneType[,] ZoneData => zoneData;

        private void Awake()
        {
            BuildIsland();
        }

        private void BuildIsland()
        {
            // Clear any leftover tiles from previous builds or scene data.
            groundTilemap.ClearAllTiles();
            waterColliderTilemap.ClearAllTiles();

            TileType[,] tileData;
            int width;
            int height;

            if (featureMapJson != null)
            {
                var mapData = UnityEngine.JsonUtility.FromJson<FeatureMapData>(
                    featureMapJson.text);
                width = mapData.width > 0 ? mapData.width : islandWidth;
                height = mapData.height > 0 ? mapData.height : islandHeight;
                IslandData islandData = FeatureMapGenerator.Generate(mapData, width, height);
                tileData = ExtractTileGrid(islandData, width, height);
                zoneData = ExtractZoneGrid(islandData, width, height);
            }
            else if (useAiGeneratedIsland && islandDataAsset != null
                && islandDataAsset.Data != null)
            {
                tileData = IslandGenerator.GenerateFromData(islandDataAsset);
                zoneData = IslandGenerator.GetZoneData(islandDataAsset);
                width = islandDataAsset.Data.Width;
                height = islandDataAsset.Data.Height;
            }
            else
            {
                tileData = IslandGenerator.Generate(islandWidth, islandHeight);
                zoneData = null;
                width = islandWidth;
                height = islandHeight;
            }

            tileVariants = CreateTileVariants();

            int halfW = width / 2;
            int halfH = height / 2;

            for (int x = 0; x < width; x++)
            {
                for (int y = 0; y < height; y++)
                {
                    var pos = new Vector3Int(x - halfW, y - halfH, 0);
                    TileType tileType = tileData[x, y];
                    Tile[] variants = tileVariants[(int)tileType];
                    Tile tile = variants[Random.Range(0, variants.Length)];
                    groundTilemap.SetTile(pos, tile);
                }
            }

            // Block water tiles via PassabilityManager.
            if (PassabilityManager.Instance != null)
            {
                PassabilityManager.Instance.BlockWaterTiles(
                    tileData, width, height, halfW, halfH);
            }
        }

        private static TileType[,] ExtractTileGrid(IslandData data, int width, int height)
        {
            var grid = new TileType[width, height];

            for (int x = 0; x < width; x++)
            {
                for (int y = 0; y < height; y++)
                {
                    grid[x, y] = data.GetTile(x, y);
                }
            }

            return grid;
        }

        private static ZoneType[,] ExtractZoneGrid(IslandData data, int width, int height)
        {
            var grid = new ZoneType[width, height];

            for (int x = 0; x < width; x++)
            {
                for (int y = 0; y < height; y++)
                {
                    grid[x, y] = data.GetZone(x, y);
                }
            }

            return grid;
        }

        private static bool IsWaterTile(TileType tileType)
        {
            return tileType == TileType.Water
                || tileType == TileType.DeepWater;
        }

        private Tile[][] CreateTileVariants()
        {
            int count = System.Enum.GetValues(typeof(TileType)).Length;
            var variants = new Tile[count][];

            variants[(int)TileType.GrassLush] =
                CreateVariantTiles("Art/Tiles/tile-grass-lush", 4, FallbackGrassLush);
            variants[(int)TileType.GrassSparse] =
                CreateVariantTiles("Art/Tiles/tile-grass-sparse", 4, FallbackGrassSparse);
            variants[(int)TileType.GrassFlowers] =
                CreateVariantTiles("Art/Tiles/tile-grass-flowers", 4, FallbackGrassFlowers);
            variants[(int)TileType.Dirt] =
                CreateVariantTiles("Art/Tiles/tile-dirt", 4, FallbackDirt);
            variants[(int)TileType.FarmSoil] =
                CreateVariantTiles("Art/Tiles/tile-farm-soil", 4, FallbackFarmSoil);
            variants[(int)TileType.Sand] =
                CreateVariantTiles("Art/Tiles/tile-sand", 4, FallbackSand);
            variants[(int)TileType.RockyGround] =
                CreateVariantTiles("Art/Tiles/tile-rocky", 4, FallbackRocky);
            variants[(int)TileType.Jungle] =
                CreateVariantTiles("Art/Tiles/tile-jungle", 4, FallbackJungle);
            variants[(int)TileType.Water] =
                CreateVariantTiles("Art/Tiles/tile-water", 1, FallbackWater);
            variants[(int)TileType.DeepWater] =
                CreateVariantTiles("Art/Tiles/tile-deepwater", 1, FallbackDeepWater);
            variants[(int)TileType.DirtPath] =
                CreateVariantTiles("Art/Tiles/tile-dirt-path", 4, FallbackDirtPath);
            variants[(int)TileType.StonePath] =
                CreateVariantTiles("Art/Tiles/tile-stone-path", 4, FallbackStonePath);
            variants[(int)TileType.WoodPlank] =
                CreateVariantTiles("Art/Tiles/tile-wood-plank", 4, FallbackWoodPlank);
            variants[(int)TileType.Dock] =
                CreateVariantTiles("Art/Tiles/tile-dock", 1, FallbackDock);
            variants[(int)TileType.SlopeNorth] =
                CreateVariantTiles("Art/Tiles/tile-slope-north", 1, FallbackSlope);
            variants[(int)TileType.SlopeSouth] =
                CreateVariantTiles("Art/Tiles/tile-slope-south", 1, FallbackSlope);
            variants[(int)TileType.SlopeEast] =
                CreateVariantTiles("Art/Tiles/tile-slope-east", 1, FallbackSlope);
            variants[(int)TileType.SlopeWest] =
                CreateVariantTiles("Art/Tiles/tile-slope-west", 1, FallbackSlope);

            return variants;
        }

        /// <summary>
        /// Loads up to variantCount numbered variants (basePath-01, -02, ...).
        /// Falls back to a solid color tile for any variant not found.
        /// Returns an array of at least one tile.
        /// </summary>
        private Tile[] CreateVariantTiles(
            string basePath, int variantCount, Color fallback)
        {
            if (variantCount <= 1)
            {
                return new[] { CreateTile(basePath, fallback) };
            }

            var tiles = new System.Collections.Generic.List<Tile>();

            for (int i = 1; i <= variantCount; i++)
            {
                string path = $"{basePath}-{i:D2}";
                Texture2D texture = Resources.Load<Texture2D>(path);

                if (texture != null)
                {
                    var tile = ScriptableObject.CreateInstance<Tile>();
                    tile.sprite = Sprite.Create(
                        texture,
                        new Rect(0, 0, texture.width, texture.height),
                        new Vector2(0.5f, 0.5f),
                        texture.width
                    );
                    tile.color = Color.white;
                    tiles.Add(tile);
                }
            }

            if (tiles.Count == 0)
            {
                tiles.Add(CreateTile(basePath, fallback));
            }

            return tiles.ToArray();
        }

        private Tile CreateTile(string resourcePath, Color fallbackColor)
        {
            var tile = ScriptableObject.CreateInstance<Tile>();
            Texture2D texture = Resources.Load<Texture2D>(resourcePath);

            if (texture != null)
            {
                tile.sprite = Sprite.Create(
                    texture,
                    new Rect(0, 0, texture.width, texture.height),
                    new Vector2(0.5f, 0.5f),
                    texture.width
                );
            }
            else
            {
                tile.sprite = PlaceholderSprites.CreateColoredSquare(
                    32, fallbackColor);
            }

            tile.color = Color.white;
            return tile;
        }
    }
}
