// =============================================================================
// ARCHIVED — QuarterView (isometric, 2:1 diamond grid) variant.
//
// This file is the QV counterpart of IslandObjectSpawner.cs. It is preserved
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
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Tilemaps;

namespace FS1.Game.World
{
    [System.Obsolete("QuarterView is archived — do not extend. Modify the TopDown counterpart instead.", error: false)]
    public sealed class IslandObjectSpawnerQV : MonoBehaviour
    {
        [Header("References")]
        [SerializeField]
        private IslandTilemapBuilderQV tilemapBuilder;

        [SerializeField]
        [Tooltip("Feature map JSON asset produced by the island generator.")]
        private TextAsset featureMapJson;

        [Header("Container")]
        [SerializeField]
        [Tooltip("Parent transform for all spawned object GameObjects.")]
        private Transform objectsContainer;

        [Header("Spawn Settings")]
        [SerializeField]
        [Range(0f, 1f)]
        [Tooltip("Probability of spawning a tree on each eligible tile.")]
        private float treeDensity = 0.25f;

        [SerializeField]
        [Range(0f, 1f)]
        [Tooltip("Probability of spawning a rock on each eligible tile.")]
        private float rockDensity = 0.08f;

        [SerializeField]
        [Range(0f, 1f)]
        [Tooltip("Probability of spawning grass/bush on each eligible tile.")]
        private float grassDensity = 0.15f;

        private Grid grid;

        // Default HP values per object category.
        private const int HpTree = 5;
        private const int HpRock = 8;
        private const int HpGrass = 1;
        private const int HpLog = 3;

        // Tracks which tile positions are already occupied.
        private readonly HashSet<Vector2Int> occupiedTiles = new HashSet<Vector2Int>();

        private System.Collections.IEnumerator Start()
        {
            while (tilemapBuilder == null || tilemapBuilder.TreeDensityGrid == null)
            {
                yield return null;
            }
            SpawnObjects();
        }

        private void SpawnObjects()
        {
            if (tilemapBuilder == null)
            {
                Debug.LogWarning("[IslandObjectSpawnerQV] tilemapBuilder is not assigned.");
                return;
            }

            grid = tilemapBuilder.GetComponentInParent<Grid>();
            if (grid == null)
            {
                grid = PassabilityManagerQV.FindMainGameGrid();
            }

            Debug.Log($"[ObjectSpawnerQV] TreeDensityGrid={tilemapBuilder.TreeDensityGrid != null}");

            if (objectsContainer == null)
            {
                var containerGo = new GameObject("Objects");
                containerGo.transform.SetParent(transform, false);
                objectsContainer = containerGo.transform;
            }

            occupiedTiles.Clear();

            // When a zone map was used, spawn objects per-tile using the density grid.
            if (tilemapBuilder.TreeDensityGrid != null)
            {
                SpawnFromDensityGrid(tilemapBuilder.TreeDensityGrid);
                return;
            }

            // Fall back to feature map region-based spawning.
            if (featureMapJson == null)
            {
                Debug.LogWarning("[IslandObjectSpawnerQV] featureMapJson is not assigned.");
                return;
            }

            FeatureMapData featureMap =
                JsonUtility.FromJson<FeatureMapData>(featureMapJson.text);

            if (featureMap == null || featureMap.regions == null)
            {
                Debug.LogWarning("[IslandObjectSpawnerQV] Failed to parse feature map JSON.");
                return;
            }

            // The tilemap builder centers the island: tile (x,y) → world (x - halfW, y - halfH).
            int halfW = featureMap.width / 2;
            int halfH = featureMap.height / 2;

            foreach (FeatureRegion region in featureMap.regions)
            {
                SpawnRegion(region, halfW, halfH);
            }
        }

        private void SpawnFromDensityGrid(float[,] densityGrid)
        {
            int gridW = densityGrid.GetLength(0);
            int gridH = densityGrid.GetLength(1);
            int halfW = gridW / 2;
            int halfH = gridH / 2;

            // Pass 1: Trees (reserve adjacent tiles).
            for (int gx = 0; gx < gridW; gx++)
            {
                for (int gy = 0; gy < gridH; gy++)
                {
                    float density = densityGrid[gx, gy];

                    if (density < 0.05f)
                    {
                        continue;
                    }

                    var tilePos = new Vector2Int(gx - halfW, gy - halfH);
                    TrySpawnTree(tilePos, density, null);
                }
            }

            // Pass 2: Rocks and ground cover proportional to tree density.
            for (int gx = 0; gx < gridW; gx++)
            {
                for (int gy = 0; gy < gridH; gy++)
                {
                    float density = densityGrid[gx, gy];

                    if (density < 0.05f)
                    {
                        continue;
                    }

                    var tilePos = new Vector2Int(gx - halfW, gy - halfH);
                    TrySpawnRock(tilePos, density * 0.3f);
                    TrySpawnGrass(tilePos, false, density * 0.5f);
                }
            }
        }

        private void SpawnRegion(FeatureRegion region, int halfW, int halfH)
        {
            if (region.rect == null
                || region.rect.width <= 0
                || region.rect.height <= 0)
            {
                return;
            }

            // Skip non-land regions using terrain string + boolean flags.
            if (IsWaterRegion(region) || region.isDock)
            {
                return;
            }

            bool isBeach = IsBeachRegion(region);
            bool isNearWater = isBeach || region.isNearWater;

            // Use per-region density directly. 0 means no spawning.
            float regionTreeDensity = region.treeDensity;
            float regionRockDensity = region.rockDensity;
            float regionGrassDensity = region.grassDensity;

            // NPC settlements and player start have no natural objects.
            if (region.isNpcSettlement || region.isPlayerStart)
            {
                return;
            }

            int xMin = region.rect.x;
            int xMax = region.rect.x + region.rect.width;
            int yMin = region.rect.y;
            int yMax = region.rect.y + region.rect.height;

            // Pass 1: Spawn trees first (they reserve adjacent tiles).
            if (!isBeach)
            {
                for (int x = xMin; x < xMax; x++)
                {
                    for (int y = yMin; y < yMax; y++)
                    {
                        var tilePos = new Vector2Int(x - halfW, y - halfH);
                        TrySpawnTree(tilePos, regionTreeDensity, region.treeTypes);
                    }
                }
            }

            // Pass 2: Spawn rocks, grass, debris on remaining tiles.
            for (int x = xMin; x < xMax; x++)
            {
                for (int y = yMin; y < yMax; y++)
                {
                    var tilePos = new Vector2Int(x - halfW, y - halfH);
                    TrySpawnRock(tilePos, regionRockDensity);
                    TrySpawnGrass(tilePos, isNearWater, regionGrassDensity);
                    TrySpawnDebris(tilePos);
                }
            }
        }

        private void TrySpawnTree(
            Vector2Int tilePos,
            float density, string[] treeTypes)
        {
            if (Random.value > density)
            {
                return;
            }

            if (occupiedTiles.Contains(tilePos))
            {
                return;
            }

            // Don't spawn trees adjacent to blocked tiles (water edge).
            if (HasBlockedNeighbor(tilePos))
            {
                return;
            }

            SpawnAt(tilePos, "Art/Objects/obj-broadleaf-tree", "broadleaf-tree", HpTree, "axe",
                new[] { "wood", "log" }, isTree: true, addCollider: true);

            // Reserve adjacent tiles so trees have at least 1-tile gap.
            occupiedTiles.Add(new Vector2Int(tilePos.x + 1, tilePos.y));
            occupiedTiles.Add(new Vector2Int(tilePos.x - 1, tilePos.y));
            occupiedTiles.Add(new Vector2Int(tilePos.x, tilePos.y + 1));
            occupiedTiles.Add(new Vector2Int(tilePos.x, tilePos.y - 1));
        }

        private void TrySpawnRock(
            Vector2Int tilePos, float density)
        {
            if (Random.value > density)
            {
                return;
            }

            if (occupiedTiles.Contains(tilePos))
            {
                return;
            }

            string spritePath = "Art/Objects/obj-small-rock";
            string objectType = "small-rock";

            SpawnAt(tilePos, spritePath, objectType, HpRock, "pickaxe",
                new[] { "stone" }, isTree: false, addCollider: false);
        }

        private void TrySpawnGrass(
            Vector2Int tilePos,
            bool isNearWater, float density)
        {
            if (Random.value > density)
            {
                return;
            }

            if (occupiedTiles.Contains(tilePos))
            {
                return;
            }

            float roll = Random.value;
            string spritePath;
            string objectType;

            if (isNearWater && roll < 0.3f)
            {
                spritePath = "Art/Objects/obj-reeds";
                objectType = "reeds";
            }
            else if (roll < 0.25f)
            {
                spritePath = "Art/Objects/obj-bush";
                objectType = "bush";
            }
            else
            {
                spritePath = "Art/Objects/obj-tall-grass";
                objectType = "tall-grass";
            }

            SpawnAt(tilePos, spritePath, objectType, HpGrass, "scythe",
                new[] { "fiber", "seed" }, isTree: false, addCollider: false);
        }

        private void TrySpawnDebris(Vector2Int tilePos)
        {
            // 5% chance of stump or fallen log in any land area.
            if (Random.value > 0.05f)
            {
                return;
            }

            if (occupiedTiles.Contains(tilePos))
            {
                return;
            }

            bool spawnLog = Random.value < 0.4f;

            string spritePath;
            string objectType;

            if (spawnLog)
            {
                spritePath = "Art/Objects/obj-fallen-log";
                objectType = "fallen-log";
            }
            else
            {
                spritePath = "Art/Objects/obj-tree-stump";
                objectType = "tree-stump";
            }

            SpawnAt(tilePos, spritePath, objectType, HpLog, "axe",
                new[] { "wood" }, isTree: false, addCollider: false);
        }

        private static bool IsWaterRegion(FeatureRegion region)
        {
            if (string.IsNullOrEmpty(region.terrain))
            {
                return false;
            }

            string t = region.terrain;
            return t == "Water" || t == "DeepWater";
        }

        private static bool IsBeachRegion(FeatureRegion region)
        {
            return region.terrain == "Sand";
        }

        private void SpawnAt(
            Vector2Int tilePos,
            string spritePath,
            string objectType,
            int maxHp,
            string requiredTool,
            string[] drops,
            bool isTree,
            bool addCollider)
        {
            // Don't spawn on already-blocked tiles (water, etc.).
            if (PassabilityManagerQV.Instance != null
                && PassabilityManagerQV.Instance.IsBlocked(tilePos.x, tilePos.y))
            {
                return;
            }

            Sprite sprite = LoadSprite(spritePath);

            var go = new GameObject(objectType);
            go.transform.SetParent(objectsContainer, false);

            // Isometric: CellToWorld returns the bottom vertex of the cell — sprite
            // pivot (0.5, 0) aligns there naturally.
            // Rectangle (TopDown): CellToWorld returns bottom-left, so shift half a
            // cell in X to put the sprite's pivot on the horizontal center of the cell.
            var cellPos = new Vector3Int(tilePos.x, tilePos.y, 0);
            Vector3 worldPos = grid.CellToWorld(cellPos);
            if (grid.cellLayout != GridLayout.CellLayout.Isometric)
            {
                worldPos.x += grid.cellSize.x * 0.5f;
            }
            go.transform.position = worldPos;

            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = sprite;

            sr.sortingLayerName = "Objects";
            // Y-sort: lower y (south) = higher order = drawn in front.
            sr.sortingOrder = -(int)(go.transform.position.y * 100f);

            if (addCollider && PassabilityManagerQV.Instance != null)
            {
                PassabilityManagerQV.Instance.SetBlocked(
                    tilePos.x, tilePos.y, objectType);
            }

            var data = go.AddComponent<SpawnedObject>();
            data.ObjectType = objectType;
            data.MaxHp = maxHp;
            data.CurrentHp = maxHp;
            data.RequiredTool = requiredTool;
            data.Drops = drops;

            occupiedTiles.Add(tilePos);
        }

        private static bool HasBlockedNeighbor(Vector2Int tilePos)
        {
            if (PassabilityManagerQV.Instance == null)
            {
                return false;
            }

            PassabilityManagerQV pm = PassabilityManagerQV.Instance;
            return pm.IsBlocked(tilePos.x + 1, tilePos.y)
                || pm.IsBlocked(tilePos.x - 1, tilePos.y)
                || pm.IsBlocked(tilePos.x, tilePos.y + 1)
                || pm.IsBlocked(tilePos.x, tilePos.y - 1);
        }

        /// <summary>
        /// Loads a sprite from a Texture2D resource, creating the Sprite at runtime.
        /// PPU=64 matches the tile system.
        /// </summary>
        private static Sprite LoadSprite(string path)
        {
            Texture2D texture = Resources.Load<Texture2D>(path);

            if (texture == null)
            {
                return null;
            }

            return Sprite.Create(
                texture,
                new Rect(0, 0, texture.width, texture.height),
                new Vector2(0.5f, 0f),
                64f
            );
        }
    }
}
