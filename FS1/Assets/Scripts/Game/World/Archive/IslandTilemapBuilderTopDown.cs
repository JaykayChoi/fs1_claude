using UnityEngine;
using UnityEngine.Tilemaps;
using FS1.Core.Utility;

using FS1.Game.World.Homestead;

using FS1.Game.World.Coords;

namespace FS1.Game.World.Archive
{
    [System.Obsolete("TopDown view is archived - do not extend.", error: false)]
    public sealed class IslandTilemapBuilderTopDown : MonoBehaviour
    {
        [Header("Data Source")]
        [Tooltip("Enable to use AI-generated island data.")]
        [SerializeField]
        private bool useAiGeneratedIsland;

        [SerializeField]
        private IslandDataAssetTopDown islandDataAsset;

        [Tooltip("Assign a JSON TextAsset to use FeatureMapGeneratorTopDown instead of procedural generation.")]
        [SerializeField]
        private TextAsset featureMapJson;

        [Tooltip("Assign a zone map image to parse terrain directly from colors.")]
        [SerializeField]
        private Texture2D zoneMapTexture;

        [Tooltip("Pre-parsed passability JSON (replaces zoneMapTexture at runtime).")]
        [SerializeField]
        private TextAsset passabilityJson;

        [Tooltip("Assign reference art map (e.g. map_v1) to extract tree positions.")]
        [SerializeField]
        private Texture2D treeSourceTexture;

        [Header("Procedural Fallback")]
        [SerializeField]
        private int islandWidth = 64;

        [SerializeField]
        private int islandHeight = 64;

        [Header("Rendering")]
        [Tooltip("Use pre-rendered section images instead of tile-based rendering.")]
        [SerializeField]
        private bool useSectionRendering;

        [SerializeField]
        private IslandSectionRendererTopDown sectionRenderer;

        [Header("Tilemaps")]
        [SerializeField]
        private Tilemap groundTilemap;

        [SerializeField]
        private Tilemap waterColliderTilemap;

        private static readonly Color FallbackWater =
            new Color(0.35f, 0.65f, 0.85f);
        private static readonly Color FallbackDeepWater =
            new Color(0.12f, 0.25f, 0.55f);
        private static readonly Color FallbackSand =
            new Color(0.86f, 0.78f, 0.55f);
        private static readonly Color FallbackGrass =
            new Color(0.35f, 0.65f, 0.25f);
        private static readonly Color FallbackDirt =
            new Color(0.60f, 0.45f, 0.25f);
        private static readonly Color FallbackDirtPath =
            new Color(0.76f, 0.70f, 0.50f);
        private static readonly Color FallbackDock =
            new Color(0.55f, 0.27f, 0.07f);
        private static readonly Color FallbackCliff =
            new Color(0.35f, 0.30f, 0.25f);
        private static readonly Color FallbackStairs =
            new Color(0.55f, 0.50f, 0.45f);

        private ZoneTypeTopDown[,] zoneData;

        /// <summary>
        /// Zone data for use by expansion system. Null if procedural mode.
        /// </summary>
        public ZoneTypeTopDown[,] ZoneData => zoneData;

        /// <summary>
        /// Island data from feature map generation. Null if procedural mode.
        /// </summary>
        public IslandDataTopDown FeatureIslandData { get; private set; }

        /// <summary>
        /// Per-tile tree density parsed from a zone map. Null unless a zone map
        /// texture was used as the data source.
        /// </summary>
        public float[,] TreeDensityGrid { get; private set; }

        private void Start()
        {
            BuildIsland();
        }

        private void BuildIsland()
        {
            // Clear any leftover tiles from previous builds or scene data.
            groundTilemap.ClearAllTiles();
            waterColliderTilemap.ClearAllTiles();

            TileTypeTopDown[,] tileData;
            int width;
            int height;

            FeatureIslandData = null;
            TreeDensityGrid = null;

            if (passabilityJson != null)
            {
                // Passability JSON carries its own dimensions (may differ from
                // islandWidth/Height when the generator is run with a
                // different target grid size).
                var passData = JsonUtility.FromJson<PassabilityData>(
                    passabilityJson.text);
                width = passData.width;
                height = passData.height;
                tileData = LoadPassabilityJson(passabilityJson, width, height);
                zoneData = null;
            }
            else if (zoneMapTexture != null)
            {
                width = islandWidth;
                height = islandHeight;
                (tileData, TreeDensityGrid) = ZoneMapParserTopDown.ParseWithDensity(
                    zoneMapTexture, width, height);

                // Override density with reference art map if provided.
                if (treeSourceTexture != null)
                {
                    TreeDensityGrid = ZoneMapParserTopDown.ExtractTreeDensity(
                        treeSourceTexture, width, height);
                }

                zoneData = null;
            }
            else if (featureMapJson != null)
            {
                var mapData = UnityEngine.JsonUtility.FromJson<FeatureMapDataTopDown>(
                    featureMapJson.text);
                width = mapData.width > 0 ? mapData.width : islandWidth;
                height = mapData.height > 0 ? mapData.height : islandHeight;
                FeatureIslandData = FeatureMapGeneratorTopDown.Generate(mapData, width, height);
                tileData = ExtractTileGrid(FeatureIslandData, width, height);
                zoneData = ExtractZoneGrid(FeatureIslandData, width, height);
            }
            else if (useAiGeneratedIsland && islandDataAsset != null
                && islandDataAsset.Data != null)
            {
                tileData = IslandGeneratorTopDown.GenerateFromData(islandDataAsset);
                zoneData = IslandGeneratorTopDown.GetZoneData(islandDataAsset);
                width = islandDataAsset.Data.Width;
                height = islandDataAsset.Data.Height;
            }
            else
            {
                tileData = IslandGeneratorTopDown.Generate(islandWidth, islandHeight);
                zoneData = null;
                width = islandWidth;
                height = islandHeight;
            }

            int halfW = width / 2;
            int halfH = height / 2;

            bool shouldUseSectionRendering = useSectionRendering;

            if (shouldUseSectionRendering && sectionRenderer != null)
            {
                // Disable tilemap visual; use pre-rendered section sprites.
                var tilemapRenderer =
                    groundTilemap.GetComponent<TilemapRenderer>();

                if (tilemapRenderer != null)
                {
                    tilemapRenderer.enabled = false;
                }

                // Sections always render at islandWidth/Height world scale,
                // independent of the passability grid resolution.
                sectionRenderer.BuildSections(islandWidth, islandHeight);
            }

            // Block impassable tiles via PassabilityManagerTopDown.
            if (PassabilityManagerTopDown.Instance != null)
            {
                PassabilityManagerTopDown.Instance.BlockImpassableTiles(
                    tileData, width, height, halfW, halfH);

                UnblockDockTiles(PassabilityManagerTopDown.Instance, groundTilemap.layoutGrid);
            }

            // Spawn facilities (CMS IsOwned=false + server-owned via FacilityStore)
            var facilitySpawner =
                FindAnyObjectByType<FacilitySpawnerTopDown>();
            if (facilitySpawner != null)
            {
                var grid = groundTilemap.layoutGrid;
                facilitySpawner.SpawnFromBuilder(grid);
            }
        }

        private static void UnblockDockTiles(PassabilityManagerTopDown pm, Grid grid)
        {
            var dock = GameObject.Find("Dock");
            if (dock == null)
            {
                return;
            }

            var sr = dock.GetComponent<SpriteRenderer>();
            if (sr == null)
            {
                return;
            }

            Bounds bounds = sr.bounds;
            Vector3 cellSize = grid.cellSize;

            int minGx = Mathf.FloorToInt(bounds.min.x / cellSize.x);
            int maxGx = Mathf.CeilToInt(bounds.max.x / cellSize.x) - 1;
            int minGy = Mathf.FloorToInt(bounds.min.y / cellSize.y);
            int maxGy = Mathf.CeilToInt(bounds.max.y / cellSize.y) - 1;

            for (int gx = minGx; gx <= maxGx; gx++)
            {
                for (int gy = minGy; gy <= maxGy; gy++)
                {
                    Vector3 center = grid.CellToWorld(new Vector3Int(gx, gy, 0)) + cellSize * 0.5f;
                    bool xIn = center.x >= bounds.min.x && center.x <= bounds.max.x;
                    bool yIn = center.y >= bounds.min.y && center.y <= bounds.max.y;
                    if (xIn && yIn)
                    {
                        pm.SetPassable(gx, gy);
                    }
                }
            }
        }

        [System.Serializable]
        private sealed class PassabilityData
        {
            public int width;
            public int height;
            public int[] tiles;
        }

        private static TileTypeTopDown[,] LoadPassabilityJson(
            TextAsset json, int expectedW, int expectedH)
        {
            var data = JsonUtility.FromJson<PassabilityData>(json.text);
            int w = data.width;
            int h = data.height;

            var grid = new TileTypeTopDown[expectedW, expectedH];

            for (int x = 0; x < expectedW; x++)
            {
                for (int y = 0; y < expectedH; y++)
                {
                    if (x < w && y < h)
                    {
                        int index = x * h + y;
                        grid[x, y] = (TileTypeTopDown)data.tiles[index];
                    }
                    else
                    {
                        grid[x, y] = TileTypeTopDown.DeepWater;
                    }
                }
            }

            return grid;
        }

        private static TileTypeTopDown[,] ExtractTileGrid(IslandDataTopDown data, int width, int height)
        {
            var grid = new TileTypeTopDown[width, height];

            for (int x = 0; x < width; x++)
            {
                for (int y = 0; y < height; y++)
                {
                    grid[x, y] = data.GetTile(x, y);
                }
            }

            return grid;
        }

        private static ZoneTypeTopDown[,] ExtractZoneGrid(IslandDataTopDown data, int width, int height)
        {
            var grid = new ZoneTypeTopDown[width, height];

            for (int x = 0; x < width; x++)
            {
                for (int y = 0; y < height; y++)
                {
                    grid[x, y] = data.GetZone(x, y);
                }
            }

            return grid;
        }

        private Tile[][] CreateTileVariants()
        {
            int count = System.Enum.GetValues(typeof(TileTypeTopDown)).Length;
            var variants = new Tile[count][];

            variants[(int)TileTypeTopDown.Water] =
                CreateVariantTiles("Art/Tiles/tile-water", 4, FallbackWater);
            variants[(int)TileTypeTopDown.DeepWater] =
                CreateVariantTiles("Art/Tiles/tile-deepwater", 4, FallbackDeepWater);
            variants[(int)TileTypeTopDown.Sand] =
                CreateVariantTiles("Art/Tiles/tile-sand", 4, FallbackSand);
            variants[(int)TileTypeTopDown.Grass] =
                CreateVariantTiles("Art/Tiles/tile-grass-lush", 4, FallbackGrass);
            variants[(int)TileTypeTopDown.Dirt] =
                CreateVariantTiles("Art/Tiles/tile-dirt", 4, FallbackDirt);
            variants[(int)TileTypeTopDown.DirtPath] =
                CreateVariantTiles("Art/Tiles/tile-dirt-path", 4, FallbackDirtPath);
            variants[(int)TileTypeTopDown.Dock] =
                CreateVariantTiles("Art/Tiles/tile-wood-plank", 4, FallbackDock);
            variants[(int)TileTypeTopDown.Cliff] =
                CreateVariantTiles("Art/Tiles/tile-cliff", 4, FallbackCliff);
            variants[(int)TileTypeTopDown.Stairs] =
                CreateVariantTiles("Art/Tiles/tile-stairs-01", 1, FallbackStairs);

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
