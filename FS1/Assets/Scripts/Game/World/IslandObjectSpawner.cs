using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Tilemaps;

namespace FS1.Game.World
{
    public sealed class IslandObjectSpawner : MonoBehaviour
    {
        [Header("References")]
        [SerializeField]
        private IslandTilemapBuilder tilemapBuilder;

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

        // World-space size of one tile in Unity units.
        private const float TileSize = 1f;

        // Default HP values per object category.
        private const int HpTree = 5;
        private const int HpRock = 8;
        private const int HpGrass = 1;
        private const int HpLog = 3;

        // Tracks which tile positions are already occupied.
        private readonly HashSet<Vector2Int> occupiedTiles = new HashSet<Vector2Int>();

        private void Start()
        {
            SpawnObjects();
        }

        private void SpawnObjects()
        {
            if (featureMapJson == null)
            {
                Debug.LogWarning("[IslandObjectSpawner] featureMapJson is not assigned.");
                return;
            }

            if (tilemapBuilder == null)
            {
                Debug.LogWarning("[IslandObjectSpawner] tilemapBuilder is not assigned.");
                return;
            }

            FeatureMapData featureMap =
                JsonUtility.FromJson<FeatureMapData>(featureMapJson.text);

            if (featureMap == null || featureMap.regions == null)
            {
                Debug.LogWarning("[IslandObjectSpawner] Failed to parse feature map JSON.");
                return;
            }

            if (objectsContainer == null)
            {
                var containerGo = new GameObject("Objects");
                containerGo.transform.SetParent(transform, false);
                objectsContainer = containerGo.transform;
            }

            occupiedTiles.Clear();

            // The tilemap builder centers the island: tile (x,y) → world (x - halfW, y - halfH).
            int halfW = featureMap.width / 2;
            int halfH = featureMap.height / 2;

            foreach (FeatureRegion region in featureMap.regions)
            {
                SpawnRegion(region, halfW, halfH);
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
            int elevation = region.elevation;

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
                        TrySpawnTree(tilePos, elevation,
                            regionTreeDensity, region.treeTypes);
                    }
                }
            }

            // Pass 2: Spawn rocks, grass, debris on remaining tiles.
            for (int x = xMin; x < xMax; x++)
            {
                for (int y = yMin; y < yMax; y++)
                {
                    var tilePos = new Vector2Int(x - halfW, y - halfH);
                    TrySpawnRock(tilePos, elevation, regionRockDensity);
                    TrySpawnGrass(tilePos, elevation, isNearWater,
                        regionGrassDensity);
                    TrySpawnDebris(tilePos, elevation);
                }
            }
        }

        private void TrySpawnTree(
            Vector2Int tilePos, int elevation,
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

            string spritePath = SelectTreeSprite(elevation, treeTypes);
            string objectType = SelectTreeType(elevation, treeTypes);

            SpawnAt(tilePos, spritePath, objectType, HpTree, "axe",
                new[] { "wood", "log" }, isTree: true, addCollider: true);

            // Reserve adjacent tiles so trees have at least 1-tile gap.
            occupiedTiles.Add(new Vector2Int(tilePos.x + 1, tilePos.y));
            occupiedTiles.Add(new Vector2Int(tilePos.x - 1, tilePos.y));
            occupiedTiles.Add(new Vector2Int(tilePos.x, tilePos.y + 1));
            occupiedTiles.Add(new Vector2Int(tilePos.x, tilePos.y - 1));
        }

        private void TrySpawnRock(
            Vector2Int tilePos, int elevation, float density)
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

            if (roll < 0.07f && elevation >= 3)
            {
                spritePath = "Art/Objects/obj-large-boulder";
                objectType = "large-boulder";
            }
            else if (roll < 0.25f && elevation >= 2)
            {
                spritePath = "Art/Objects/obj-medium-boulder";
                objectType = "medium-boulder";
            }
            else
            {
                spritePath = "Art/Objects/obj-small-rock";
                objectType = "small-rock";
            }

            bool isBoulder = objectType == "large-boulder" || objectType == "medium-boulder";
            SpawnAt(tilePos, spritePath, objectType, HpRock, "pickaxe",
                new[] { "stone" }, isTree: false, addCollider: isBoulder);
        }

        private void TrySpawnGrass(
            Vector2Int tilePos, int elevation,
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
            else if (roll < 0.25f && elevation >= 1 && elevation <= 2)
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

        private void TrySpawnDebris(Vector2Int tilePos, int elevation)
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

            bool spawnLog = Random.value < 0.4f && elevation >= 1 && elevation <= 2;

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

        private static string SelectTreeSprite(
            int elevation, string[] treeTypes)
        {
            // Use region-specific tree types if available.
            if (treeTypes != null && treeTypes.Length > 0)
            {
                string picked = treeTypes[Random.Range(0, treeTypes.Length)];
                return $"Art/Objects/obj-{picked}";
            }

            // Fallback: select by elevation.
            if (elevation <= 1)
            {
                return "Art/Objects/obj-palm-tree";
            }

            if (elevation == 2)
            {
                return "Art/Objects/obj-broadleaf-tree";
            }

            return "Art/Objects/obj-pine-tree";
        }

        private static string SelectTreeType(
            int elevation, string[] treeTypes)
        {
            if (treeTypes != null && treeTypes.Length > 0)
            {
                return treeTypes[Random.Range(0, treeTypes.Length)];
            }

            if (elevation <= 1)
            {
                return "palm-tree";
            }

            if (elevation == 2)
            {
                return "broadleaf-tree";
            }

            return "pine-tree";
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
            if (PassabilityManager.Instance != null
                && PassabilityManager.Instance.IsBlocked(tilePos.x, tilePos.y))
            {
                return;
            }

            Sprite sprite = LoadSprite(spritePath);

            var go = new GameObject(objectType);
            go.transform.SetParent(objectsContainer, false);

            // Center sprite on tile. Tile (x,y) occupies world (x, y) to (x+1, y+1).
            // Pivot (0.5, 0) means bottom-center of sprite is at this position.
            float wx = tilePos.x * TileSize + 0.5f;
            float wy = tilePos.y * TileSize;
            go.transform.position = new Vector3(wx, wy, 0f);

            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = sprite;

            // Pivot is (0.5, 0) so sprite bottom-center aligns with tile.
            // No offset needed — sprite naturally extends upward.

            sr.sortingLayerName = "Objects";
            // Y-sort: lower y (south) = higher order = drawn in front.
            sr.sortingOrder = -(tilePos.y * 100);

            if (addCollider && PassabilityManager.Instance != null)
            {
                PassabilityManager.Instance.SetBlocked(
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
            if (PassabilityManager.Instance == null)
            {
                return false;
            }

            var pm = PassabilityManager.Instance;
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
