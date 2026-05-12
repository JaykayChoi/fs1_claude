using System.Collections.Generic;
using UnityEngine;
using FS1.Cms;
using FS1.Core.Utility;
using FS1.Models;
using VContainer;
using VContainer.Unity;

using FS1.Game.World.Coords;
using FS1.Game.World.Archive;

namespace FS1.Game.World.Homestead
{
    /// <summary>
    /// Homestead/QV facility spawner. Reads CMS DefaultFacility rows + FacilityStore
    /// owned facilities, instantiates the generic facility prefab through
    /// IObjectResolver, swaps the sprite from Resources (with PlaceholderSprites
    /// fallback for the 6 deleted art assets), and blocks the footprint via
    /// PassabilityManager. All cell <-> world transforms go through
    /// IGridCoordinateService.
    /// </summary>
    public sealed class FacilitySpawner : MonoBehaviour
    {
        private const string SpritePath = "Art/Facility/";

        [SerializeField] private Transform facilityRoot;
        [SerializeField] private GameObject facilityPrefab;

        private ICmsProvider cms;
        private IFacilityStore facilityStore;
        private IGridCoordinateService grid;
        private PassabilityManager passability;
        private IObjectResolver resolver;
        private bool spawned;

        private readonly Dictionary<FacilityId, GameObject> facilityObjects =
            new Dictionary<FacilityId, GameObject>();

        [Inject]
        public void Construct(
            ICmsProvider cms,
            IFacilityStore facilityStore,
            IGridCoordinateService grid,
            PassabilityManager passability,
            IObjectResolver resolver)
        {
            this.cms = cms;
            this.facilityStore = facilityStore;
            this.grid = grid;
            this.passability = passability;
            this.resolver = resolver;
        }

        public bool TryGetFacilityObject(FacilityId id, out GameObject go)
        {
            return facilityObjects.TryGetValue(id, out go);
        }

        public GameObject SpawnInventoryFacility(FacilityId facilityId, FacilityNo facilityNo, int tileX, int tileY)
        {
            CmsFacilityRow cmsRow = CmsManager.GetFacility(facilityNo);
            if (cmsRow == null)
            {
                Debug.LogWarning($"[FacilitySpawner] SpawnInventoryFacility: CMS row not found for FacilityNo {facilityNo}.");
                return null;
            }

            GameObject go = SpawnFacility(tileX, tileY, $"user_{facilityId}", cmsRow, facilityId, blockPassability: false);
            if (go != null)
            {
                facilityObjects[facilityId] = go;
                AttachFacilityClickHandler(go, facilityId, cmsRow);
            }

            return go;
        }

        public void Despawn(FacilityId id)
        {
            if (facilityObjects.TryGetValue(id, out GameObject go))
            {
                facilityObjects.Remove(id);
                if (go != null)
                {
                    Destroy(go);
                }
            }
        }

        public void SpawnAll()
        {
            if (spawned)
            {
                return;
            }

            if (facilityStore != null && !facilityStore.IsLoaded)
            {
                facilityStore.Loaded -= OnFacilityStoreLoaded;
                facilityStore.Loaded += OnFacilityStoreLoaded;
                Debug.Log("[FacilitySpawner] Waiting for FacilityStore.Loaded.");
                return;
            }

            SpawnAllOnce();
        }

        private void OnFacilityStoreLoaded()
        {
            if (spawned)
            {
                return;
            }
            facilityStore.Loaded -= OnFacilityStoreLoaded;
            SpawnAllOnce();
        }

        private void SpawnAllOnce()
        {
            int cmsCount = 0;
            int ownedCount = 0;

            foreach (CmsDefaultFacilityRow row in CmsManager.GetAllDefaultFacilityRows())
            {
                if (row.IsOwned)
                {
                    continue;
                }

                CmsFacilityRow facility = row.FacilityNoRow;
                if (facility == null)
                {
                    Debug.LogWarning(
                        $"[FacilitySpawner] DefaultFacility {row.No}: FacilityNo {row.FacilityNo} not found.");
                    continue;
                }

                SpawnFacility(row.PosX, row.PosY, $"cms_{row.No}", facility, facilityId: default);
                cmsCount++;
            }

            if (facilityStore != null)
            {
                foreach (var f in facilityStore.Facilities)
                {
                    if (f.State < EFacilityState.Placed)
                    {
                        continue;
                    }

                    CmsFacilityRow facility = CmsManager.GetFacility(f.No);
                    if (facility == null)
                    {
                        Debug.LogWarning(
                            $"[FacilitySpawner] FacilityStore entry {f.Id}: FacilityNo {f.No} not found in CMS.");
                        continue;
                    }

                    GameObject go = SpawnFacility(f.PosX, f.PosY, $"user_{f.Id}", facility, f.Id);
                    if (go != null)
                    {
                        facilityObjects[f.Id] = go;
                        if (facility.IsMovable && f.State >= EFacilityState.Placed)
                        {
                            AttachFacilityClickHandler(go, f.Id, facility);
                        }
                    }
                    ownedCount++;
                }
            }

            spawned = true;
            Debug.Log($"[FacilitySpawner] Spawned CMS:{cmsCount} + Owned:{ownedCount} facilities.");
        }

        private GameObject SpawnFacility(
            int posX, int posY, string idSuffix, CmsFacilityRow facility, FacilityId facilityId,
            bool blockPassability = true)
        {
            GameObject instance;
            if (facilityPrefab != null && resolver != null)
            {
                instance = resolver.Instantiate(facilityPrefab, facilityRoot != null ? facilityRoot : transform);
                instance.name = $"Facility_{facility.Sprite}_{idSuffix}";
            }
            else
            {
                instance = new GameObject($"Facility_{facility.Sprite}_{idSuffix}");
                instance.transform.SetParent(facilityRoot != null ? facilityRoot : transform, false);
            }

            SpriteRenderer sr = instance.GetComponentInChildren<SpriteRenderer>();
            if (sr == null)
            {
                sr = instance.AddComponent<SpriteRenderer>();
            }
            sr.sortingLayerName = SortingLayerUtil.GameplayYSort;
            sr.spriteSortPoint = SpriteSortPoint.Pivot;

            string resourcePath = SpritePath + facility.Sprite;
            // Animator first (e.g. Facility_Deco_AdvancedChristmasTree.controller),
            // fall back to static Sprite, then PlaceholderSprites for deleted art.
            RuntimeAnimatorController controller =
                Resources.Load<RuntimeAnimatorController>(resourcePath);
            if (controller != null)
            {
                Animator animator = instance.GetComponent<Animator>();
                if (animator == null)
                {
                    animator = instance.AddComponent<Animator>();
                }
                animator.runtimeAnimatorController = controller;
            }
            else
            {
                Sprite art = Resources.Load<Sprite>(resourcePath);
                sr.sprite = art != null ? art : PlaceholderSprites.For(facility.Sprite);
            }

            Vector3Int anchor = new Vector3Int(posX, posY, 0);
            // TopDown convention preserved: footprint's bottom-most vertex
            // sits at the anchor cell's world position. For iso this is the
            // south corner of the lowest cell (= grid.CellToWorld), regardless
            // of footprint size — the diamond narrows to a point at the south.
            instance.transform.position = grid.CellToWorld(anchor);

            if (blockPassability && !facility.IsPassable && passability != null)
            {
                BoundsInt footprint = grid.MakeFootprintBounds(
                    anchor,
                    new Vector2Int(facility.Width, facility.Height));
                passability.Block(footprint);
            }

            return instance;
        }

        private void AttachFacilityClickHandler(
            GameObject go, FacilityId facilityId, CmsFacilityRow facility)
        {
            UnityEngine.Grid sceneGrid = go.GetComponentInParent<UnityEngine.Grid>()
                ?? UnityEngine.Object.FindAnyObjectByType<UnityEngine.Grid>();

            var handler = go.AddComponent<FacilityClickHandler>();
            if (resolver != null)
            {
                resolver.Inject(handler);
            }
            handler.Setup(facilityId);
            if (sceneGrid != null)
            {
                handler.SetGrid(sceneGrid);
            }
        }

        private void OnDestroy()
        {
            if (facilityStore != null)
            {
                facilityStore.Loaded -= OnFacilityStoreLoaded;
            }
        }
    }
}
