using System.Collections.Generic;
using UnityEngine;
using FS1.Cms;
using FS1.Core.DI;
using FS1.Models;
using VContainer;

using FS1.Game.World.Homestead;

using FS1.Game.World.Coords;

namespace FS1.Game.World.Archive
{
    /// <summary>
    /// Spawns facility tiles from two sources:
    ///   1. CMS DefaultFacility rows where IsOwned=false (server never owns these)
    ///   2. FacilityStore entries (server-owned facilities, state >= Placed)
    ///
    /// Reads CMS FacilityRow for sprite and footprint size regardless of source.
    /// </summary>
    [System.Obsolete("TopDown view is archived - do not extend.", error: false)]
    public sealed class FacilitySpawnerTopDown : MonoBehaviour
    {
        private const float PixelsPerUnit = 64f;
        private const string SpritePath = "Art/Facility/";

        private bool spawned;
        private Grid grid;
        private IFacilityStore facilityStore;
        private readonly Dictionary<FacilityId, GameObject> facilityObjects = new Dictionary<FacilityId, GameObject>();

        [Inject]
        public void Construct(IFacilityStore store)
        {
            this.facilityStore = store;
        }

        /// <summary>
        /// Returns the spawned GameObject for an owned facility, or false if not found.
        /// </summary>
        public bool TryGetFacilityObject(FacilityId id, out GameObject go)
        {
            return facilityObjects.TryGetValue(id, out go);
        }

        /// <summary>
        /// Called by IslandTilemapBuilderTopDown after passability is set up.
        /// </summary>
        public void SpawnFromBuilder(Grid grid)
        {
            this.grid = grid;

            if (spawned)
            {
                return;
            }

            if (!CmsManager.IsInitialized)
            {
                CmsManager.Initialize();
                Debug.Log(
                    "[FacilitySpawnerTopDown] CMS initialized (MainScene fallback).");
            }

            if (facilityStore == null)
            {
                Debug.LogError("[FacilitySpawnerTopDown] IFacilityStore not injected. Ensure IslandLifetimeScope registers this component via RegisterComponentInHierarchy<FacilitySpawnerTopDown>().");
                return;
            }

            // Wait for the server's FacilityStatus before spawning. Without this
            // guard, owned facilities are silently dropped if SpawnFromBuilder
            // runs before the response arrives.
            if (!facilityStore.IsLoaded)
            {
                facilityStore.Loaded -= OnFacilityStoreLoaded;
                facilityStore.Loaded += OnFacilityStoreLoaded;
                Debug.Log("[FacilitySpawnerTopDown] Waiting for FacilityStore.Loaded.");
                return;
            }

            SpawnAllOnce();
        }

        private void OnFacilityStoreLoaded()
        {
            if (grid == null || spawned)
            {
                return;
            }
            facilityStore.Loaded -= OnFacilityStoreLoaded;
            SpawnAllOnce();
        }

        private void SpawnAllOnce()
        {
            if (spawned)
            {
                return;
            }
            SpawnAll();
            spawned = true;
        }

        private void OnDestroy()
        {
            if (facilityStore != null)
            {
                facilityStore.Loaded -= OnFacilityStoreLoaded;
            }
        }

        private void SpawnAll()
        {
            int cmsCount = 0;
            int ownedCount = 0;

            // 1) CMS DefaultFacility rows where IsOwned=false (pure CMS-driven)
            foreach (CmsDefaultFacilityRow row in CmsManager.GetAllDefaultFacilityRows())
            {
                if (row.IsOwned)
                {
                    // Server-owned — handled below via FacilityStore
                    continue;
                }

                CmsFacilityRow facility = row.FacilityNoRow;
                if (facility == null)
                {
                    Debug.LogWarning(
                        $"[FacilitySpawnerTopDown] DefaultFacility {row.No}: FacilityNo {row.FacilityNo} not found.");
                    continue;
                }

                SpawnFacility(row.PosX, row.PosY, $"cms_{row.No}", facility);
                cmsCount++;
            }

            // 2) Server-owned facilities from FacilityStore (state >= Placed)
            if (facilityStore == null)
            {
                Debug.LogWarning(
                    "[FacilitySpawnerTopDown] FacilityStore not injected — server-owned facilities will not spawn.");
            }
            else if (facilityStore.Facilities.Count == 0)
            {
                Debug.LogWarning(
                    "[FacilitySpawnerTopDown] FacilityStore is empty — either user has no facilities or ReqFacilityStatus has not completed.");
            }
            else
            {
                foreach (var f in facilityStore.Facilities)
                {
                    if (f.State < EFacilityState.Placed)
                    {
                        // Inventory state — not placed on the tile yet
                        continue;
                    }

                    CmsFacilityRow facility = CmsManager.GetFacility(f.No);
                    if (facility == null)
                    {
                        Debug.LogWarning(
                            $"[FacilitySpawnerTopDown] FacilityStore entry {f.Id}: FacilityNo {f.No} not found in CMS.");
                        continue;
                    }

                    GameObject spawnedMy = SpawnFacility(f.PosX, f.PosY, $"user_{f.Id}", facility);
                    if (spawnedMy != null
                        && facility.IsMovable
                        && f.State >= EFacilityState.Placed)
                    {
                        AttachFacilityClickHandler(spawnedMy, f.Id, facility);
                        facilityObjects[f.Id] = spawnedMy;
                    }
                    ownedCount++;
                }
            }

            Debug.Log($"[FacilitySpawnerTopDown] Spawned CMS:{cmsCount} + Owned:{ownedCount} facilities.");
        }

        private GameObject SpawnFacility(
            int posX, int posY, string idSuffix, CmsFacilityRow facility)
        {
            string basePath = SpritePath + facility.Sprite;

            var go = new GameObject($"Facility_{facility.Sprite}_{idSuffix}");
            go.transform.SetParent(transform, false);

            var cellPos = new Vector3Int(posX, posY, 0);
            Vector3 worldPos = grid.CellToWorld(cellPos);
            worldPos.x += facility.Width * grid.cellSize.x * 0.5f;
            go.transform.position = worldPos;

            var sr = go.AddComponent<SpriteRenderer>();
            sr.sortingLayerName = "Objects";
            sr.sortingOrder = facility.IsPassable
                ? -(int)(go.transform.position.y * 100) - 10000
                : -(int)(go.transform.position.y * 100);

            RuntimeAnimatorController controller =
                Resources.Load<RuntimeAnimatorController>(basePath);

            if (controller != null)
            {
                var animator = go.AddComponent<Animator>();
                animator.runtimeAnimatorController = controller;
            }
            else
            {
                Texture2D texture = Resources.Load<Texture2D>(basePath);
                if (texture == null)
                {
                    Debug.LogWarning($"[FacilitySpawnerTopDown] Sprite not found: {basePath}");
                    Destroy(go);
                    return null;
                }

                sr.sprite = Sprite.Create(
                    texture,
                    new Rect(0, 0, texture.width, texture.height),
                    new Vector2(0.5f, 0f),
                    PixelsPerUnit);
            }

            if (!facility.IsPassable && PassabilityManagerTopDown.Instance != null)
            {
                int blockedCount = 0;
                for (int dx = 0; dx < facility.Width; dx++)
                {
                    for (int dy = 0; dy < facility.Height; dy++)
                    {
                        PassabilityManagerTopDown.Instance.SetBlocked(
                            posX + dx, posY + dy, "facility");
                        blockedCount++;
                    }
                }
                Debug.Log(
                    $"[FacilitySpawnerTopDown] {facility.Sprite} at ({posX},{posY}) "
                    + $"W={facility.Width} H={facility.Height} "
                    + $"blocked {blockedCount} cells");
            }

            return go;
        }

        private void AttachFacilityClickHandler(
            GameObject go, FacilityId facilityId, CmsFacilityRow facility)
        {
            var col = go.AddComponent<BoxCollider2D>();
            col.size = new Vector2(
                facility.Width * grid.cellSize.x,
                facility.Height * grid.cellSize.y);
            col.offset = new Vector2(
                0f,
                facility.Height * grid.cellSize.y * 0.5f);

            var handler = go.AddComponent<FacilityClickHandler>();
            handler.Setup(facilityId);
            handler.SetGrid(grid);
        }
    }
}
