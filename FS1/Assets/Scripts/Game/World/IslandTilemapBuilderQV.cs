// =============================================================================
// ARCHIVED — QuarterView (isometric, 2:1 diamond grid) variant.
//
// This file is the QV counterpart of IslandTilemapBuilder.cs. It is preserved
// only as a frozen fallback for the legacy isometric scene (MainSceneQV.unity).
//
// DO NOT extend, refactor, or add features here. All new development happens
// on the TopDown variant. If you find a shared-logic bug that exists in both,
// patch the TopDown file and port the minimal fix here — keep this path quiet.
//
// Attached via [System.Obsolete] + #pragma warning disable 618 at the class.
// See .omc/plans/topdown-restoration-plan.md and .claude/memory/tile_grid_system.md.
// =============================================================================

#pragma warning disable 618
using UnityEngine;
using UnityEngine.Tilemaps;
using FS1.Core.Utility;

namespace FS1.Game.World
{
    [System.Obsolete("QuarterView is archived — do not extend. Modify the TopDown counterpart instead.", error: false)]
    public sealed class IslandTilemapBuilderQV : MonoBehaviour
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
        private IslandSectionRendererQV sectionRenderer;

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

        private ZoneType[,] zoneData;

        /// <summary>
        /// Zone data for use by expansion system. Null if procedural mode.
        /// </summary>
        public ZoneType[,] ZoneData => zoneData;

        /// <summary>
        /// Island data from feature map generation. Null if procedural mode.
        /// </summary>
        public IslandData FeatureIslandData { get; private set; }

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

            TileType[,] tileData;
            int width;
            int height;

            FeatureIslandData = null;
            TreeDensityGrid = null;

            if (passabilityJson != null)
            {
                // Passability JSON carries its own dimensions (may differ from
                // islandWidth/Height — e.g. a larger iso grid covering the
                // whole island rather than just a central diamond).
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
                (tileData, TreeDensityGrid) = ZoneMapParser.ParseWithDensity(
                    zoneMapTexture, width, height);

                // Override density with reference art map if provided.
                if (treeSourceTexture != null)
                {
                    TreeDensityGrid = ZoneMapParser.ExtractTreeDensity(
                        treeSourceTexture, width, height);
                }

                zoneData = null;
            }
            else if (featureMapJson != null)
            {
                var mapData = UnityEngine.JsonUtility.FromJson<FeatureMapData>(
                    featureMapJson.text);
                width = mapData.width > 0 ? mapData.width : islandWidth;
                height = mapData.height > 0 ? mapData.height : islandHeight;
                FeatureIslandData = FeatureMapGenerator.Generate(mapData, width, height);
                tileData = ExtractTileGrid(FeatureIslandData, width, height);
                zoneData = ExtractZoneGrid(FeatureIslandData, width, height);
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

            // Block impassable tiles via PassabilityManagerQV.
            if (PassabilityManagerQV.Instance != null)
            {
                PassabilityManagerQV.Instance.BlockImpassableTiles(
                    tileData, width, height, halfW, halfH);

                UnblockDockTiles(PassabilityManagerQV.Instance);
            }

            // Spawn facilities (CMS IsOwned=false + server-owned via FacilityStore)
            var facilitySpawner =
                FindAnyObjectByType<FacilitySpawnerQV>();
            if (facilitySpawner != null)
            {
                var grid = groundTilemap.layoutGrid;
                facilitySpawner.SpawnFromBuilder(grid);
            }
        }

        /// <summary>
        /// Unblocks iso cells under dock objects so the player can walk on them.
        /// The Dock sprite lives in world (flat) space; we convert its world-space
        /// AABB into iso cell coordinates using the isometric inverse transform
        /// (cellSize 1×0.5):
        ///     world.x = (gx - gy) * 0.5
        ///     world.y = (gx + gy) * 0.25
        /// so    gx = wx + 2*wy, gy = -wx + 2*wy.
        /// An AABB in world space maps to a rotated rectangle in cell space, so
        /// we take the cell-index bounding box over the 4 AABB corners and keep
        /// only the cells whose world centers actually fall inside the AABB.
        /// </summary>
        private static void UnblockDockTiles(PassabilityManagerQV pm)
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
            float minWx = bounds.min.x;
            float maxWx = bounds.max.x;
            float minWy = bounds.min.y;
            float maxWy = bounds.max.y;

            // Cell indices at the 4 AABB corners.
            float gx0 = minWx + 2f * minWy;
            float gx1 = minWx + 2f * maxWy;
            float gx2 = maxWx + 2f * minWy;
            float gx3 = maxWx + 2f * maxWy;
            float gy0 = -minWx + 2f * minWy;
            float gy1 = -minWx + 2f * maxWy;
            float gy2 = -maxWx + 2f * minWy;
            float gy3 = -maxWx + 2f * maxWy;

            int minGx = Mathf.FloorToInt(Mathf.Min(Mathf.Min(gx0, gx1), Mathf.Min(gx2, gx3)));
            int maxGx = Mathf.CeilToInt(Mathf.Max(Mathf.Max(gx0, gx1), Mathf.Max(gx2, gx3)));
            int minGy = Mathf.FloorToInt(Mathf.Min(Mathf.Min(gy0, gy1), Mathf.Min(gy2, gy3)));
            int maxGy = Mathf.CeilToInt(Mathf.Max(Mathf.Max(gy0, gy1), Mathf.Max(gy2, gy3)));

            for (int gx = minGx; gx <= maxGx; gx++)
            {
                for (int gy = minGy; gy <= maxGy; gy++)
                {
                    float wx = (gx - gy) * 0.5f;
                    float wy = (gx + gy) * 0.25f;
                    if (wx >= minWx && wx <= maxWx && wy >= minWy && wy <= maxWy)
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

        private static TileType[,] LoadPassabilityJson(
            TextAsset json, int expectedW, int expectedH)
        {
            var data = JsonUtility.FromJson<PassabilityData>(json.text);
            int w = data.width;
            int h = data.height;

            var grid = new TileType[expectedW, expectedH];

            for (int x = 0; x < expectedW; x++)
            {
                for (int y = 0; y < expectedH; y++)
                {
                    if (x < w && y < h)
                    {
                        int index = x * h + y;
                        grid[x, y] = (TileType)data.tiles[index];
                    }
                    else
                    {
                        grid[x, y] = TileType.DeepWater;
                    }
                }
            }

            return grid;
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

        private Tile[][] CreateTileVariants()
        {
            int count = System.Enum.GetValues(typeof(TileType)).Length;
            var variants = new Tile[count][];

            variants[(int)TileType.Water] =
                CreateVariantTiles("Art/Tiles/tile-water", 4, FallbackWater);
            variants[(int)TileType.DeepWater] =
                CreateVariantTiles("Art/Tiles/tile-deepwater", 4, FallbackDeepWater);
            variants[(int)TileType.Sand] =
                CreateVariantTiles("Art/Tiles/tile-sand", 4, FallbackSand);
            variants[(int)TileType.Grass] =
                CreateVariantTiles("Art/Tiles/tile-grass-lush", 4, FallbackGrass);
            variants[(int)TileType.Dirt] =
                CreateVariantTiles("Art/Tiles/tile-dirt", 4, FallbackDirt);
            variants[(int)TileType.DirtPath] =
                CreateVariantTiles("Art/Tiles/tile-dirt-path", 4, FallbackDirtPath);
            variants[(int)TileType.Dock] =
                CreateVariantTiles("Art/Tiles/tile-wood-plank", 4, FallbackDock);
            variants[(int)TileType.Cliff] =
                CreateVariantTiles("Art/Tiles/tile-cliff", 4, FallbackCliff);
            variants[(int)TileType.Stairs] =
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
