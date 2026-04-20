// =============================================================================
// ARCHIVED — QuarterView (isometric, 2:1 diamond grid) variant.
//
// This file is the QV counterpart of FacilitySpawner.cs. It is preserved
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
using FS1.Cms;
using FS1.Core.DI;
using FS1.Models;
using VContainer;

namespace FS1.Game.World
{
    /// <summary>
    /// Spawns facility tiles from two sources:
    ///   1. CMS DefaultFacility rows where IsOwned=false (server never owns these)
    ///   2. FacilityStore entries (server-owned facilities, state >= Placed)
    ///
    /// Reads CMS FacilityRow for sprite and footprint size regardless of source.
    /// </summary>
    [System.Obsolete("QuarterView is archived — do not extend. Modify the TopDown counterpart instead.", error: false)]
    public sealed class FacilitySpawnerQV : MonoBehaviour
    {
        private const float PixelsPerUnit = 64f;
        private const string SpritePath = "Art/Facility/";

        private bool spawned;
        private Grid grid;
        private FacilityStore facilityStore;

        [Inject]
        public void Construct(FacilityStore store)
        {
            this.facilityStore = store;
        }

        /// <summary>
        /// Called by IslandTilemapBuilderQV after passability is set up.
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
                    "[FacilitySpawnerQV] CMS initialized (MainScene fallback).");
            }

            // Fallback: if MainScene lacks a LifetimeScope (so [Inject] didn't fire),
            // resolve FacilityStore from the persistent ProjectLifetimeScope.
            if (facilityStore == null)
            {
                var projectScope = FindAnyObjectByType<ProjectLifetimeScope>();
                if (projectScope != null)
                {
                    facilityStore = projectScope.Container.Resolve<FacilityStore>();
                    Debug.Log("[FacilitySpawnerQV] FacilityStore resolved via ProjectLifetimeScope fallback.");
                }
                else
                {
                    Debug.LogError("[FacilitySpawnerQV] ProjectLifetimeScope not found in any loaded scene. Owned facilities will not spawn. Ensure ProjectLifetimeScope has DontDestroyOnLoad so it persists across scene loads.");
                }
            }
            else
            {
                Debug.Log("[FacilitySpawnerQV] FacilityStore injected via VContainer [Inject] Construct.");
            }

            SpawnAll();
            spawned = true;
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
                        $"[FacilitySpawnerQV] DefaultFacility {row.No}: FacilityNo {row.FacilityNo} not found.");
                    continue;
                }

                SpawnFacility(row.PosX, row.PosY, $"cms_{row.No}", facility);
                cmsCount++;
            }

            // 2) Server-owned facilities from FacilityStore (state >= Placed)
            if (facilityStore == null)
            {
                Debug.LogWarning(
                    "[FacilitySpawnerQV] FacilityStore not injected — server-owned facilities will not spawn.");
            }
            else if (facilityStore.Facilities.Count == 0)
            {
                Debug.LogWarning(
                    "[FacilitySpawnerQV] FacilityStore is empty — either user has no facilities or ReqFacilityStatus has not completed.");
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
                            $"[FacilitySpawnerQV] FacilityStore entry {f.Id}: FacilityNo {f.No} not found in CMS.");
                        continue;
                    }

                    SpawnFacility(f.PosX, f.PosY, $"user_{f.Id}", facility);
                    ownedCount++;
                }
            }

            Debug.Log($"[FacilitySpawnerQV] Spawned CMS:{cmsCount} + Owned:{ownedCount} facilities.");
        }

        private void SpawnFacility(
            int posX, int posY, string idSuffix, CmsFacilityRow facility)
        {
            string path = SpritePath + facility.Sprite;
            Texture2D texture = Resources.Load<Texture2D>(path);

            if (texture == null)
            {
                Debug.LogWarning($"[FacilitySpawnerQV] Sprite not found: {path}");
                return;
            }

            Sprite sprite = Sprite.Create(
                texture,
                new Rect(0, 0, texture.width, texture.height),
                new Vector2(0.5f, 0f),
                PixelsPerUnit);

            var go = new GameObject($"Facility_{facility.Sprite}_{idSuffix}");
            go.transform.SetParent(transform, false);

            var cellPos = new Vector3Int(posX, posY, 0);
            Vector3 worldPos = grid.CellToWorld(cellPos);

            // Isometric: CellToWorld returns the bottom vertex of cell (PosX, PosY),
            // which is also the bottom vertex of the NxM footprint diamond. Sprite
            // pivot (0.5, 0) aligns there without offset.
            // Rectangle (TopDown): CellToWorld returns bottom-left of cell. Center the
            // sprite horizontally on the NxM footprint by offsetting by Width/2 cells.
            if (grid.cellLayout != GridLayout.CellLayout.Isometric)
            {
                worldPos.x += facility.Width * grid.cellSize.x * 0.5f;
            }
            go.transform.position = worldPos;

            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = sprite;
            sr.sortingLayerName = "Objects";
            sr.sortingOrder = facility.IsPassable
                ? -(int)(go.transform.position.y * 100) - 10000
                : -(int)(go.transform.position.y * 100);

            // Block footprint tiles if facility is not passable.
            // The collision tilemap is iso (cellSize 1x0.5), matching the
            // game's iso grid axes. Placing tiles at iso grid cells directly
            // produces diamond colliders at the correct iso world positions.
            if (!facility.IsPassable && PassabilityManagerQV.Instance != null)
            {
                int blockedCount = 0;
                for (int dx = 0; dx < facility.Width; dx++)
                {
                    for (int dy = 0; dy < facility.Height; dy++)
                    {
                        PassabilityManagerQV.Instance.SetBlocked(
                            posX + dx, posY + dy, "facility");
                        blockedCount++;
                    }
                }
                Debug.Log(
                    $"[FacilitySpawnerQV] {facility.Sprite} at ({posX},{posY}) "
                    + $"W={facility.Width} H={facility.Height} "
                    + $"blocked {blockedCount} cells");
            }
        }
    }
}
