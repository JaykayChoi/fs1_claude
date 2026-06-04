using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering;
using FS1.Cms;
using FS1.Core.Assets;
using FS1.Core.Utility;
using FS1.Models;
using FS1.Models.Application;
using VContainer;
using VContainer.Unity;

using FS1.Game.World.Coords;

namespace FS1.Game.World.Homestead
{
    /// <summary>
    /// Homestead/QV facility spawner. Reads CMS DefaultFacility rows + FacilityStore
    /// owned facilities, instantiates the generic facility prefab through
    /// IObjectResolver, swaps the sprite through IAssetLoader (with PlaceholderSprites
    /// fallback for the 6 deleted art assets), and blocks the footprint via
    /// PassabilityManager. All cell <-> world transforms go through
    /// IGridCoordinateService.
    /// </summary>
    public sealed class FacilitySpawner : MonoBehaviour
    {
        [SerializeField] private Transform facilityRoot;
        [SerializeField] private GameObject facilityPrefab;

        private ICmsProvider cms;
        private IFacilityStore facilityStore;
        private IGridCoordinateService grid;
        private PassabilityManager passability;
        private IObjectResolver resolver;
        private IAssetLoader assetLoader;
        private ISceneReadinessGate readinessGate;
        private bool spawned;

        // Pending token held from SpawnAll() (synchronous registration window) until the
        // true completion point at the end of SpawnAllOnce(). Null when no gate attempt
        // is in flight (e.g. a re-entrant SpawnAll after spawned == true).
        private object readinessToken;

        private readonly Dictionary<FacilityId, GameObject> facilityObjects =
            new Dictionary<FacilityId, GameObject>();

        // CMS DefaultFacility objects keyed by their row "No". CMS-placed
        // facilities are spawned with facilityId: default and are not user-owned,
        // so they never enter facilityObjects (which is keyed by FacilityId). This
        // parallel map lets dev tooling (e.g. the shipani console command) fetch a
        // specific default facility by its No without a name search.
        private readonly Dictionary<int, GameObject> defaultFacilityObjects =
            new Dictionary<int, GameObject>();

        // CMS DefaultFacility "No"s that must spawn with their SpriteRenderer disabled. A
        // consumer (e.g. HomesteadShipArrivalBinder) registers its facility here BEFORE
        // SpawnAll, so a binder-owned visual is created hidden and never flashes visible on
        // scene load before the binder decides whether to show it.
        private readonly HashSet<int> initiallyHiddenDefaultNos = new HashSet<int>();

        private readonly Dictionary<string, RuntimeAnimatorController> controllerCache =
            new Dictionary<string, RuntimeAnimatorController>();
        private readonly Dictionary<string, Sprite> spriteCache =
            new Dictionary<string, Sprite>();

        // Chimney smoke (SecondarySite/TertiarySite facilities): per-facility anchor
        // config + the shared smoke prefab, both loaded in the same pre-spawn await
        // window as the facility art so SpawnAllOnce never races them. Null when the
        // assets are missing — facilities then spawn without smoke.
        private const string ChimneyConfigAddress = "FacilityChimneyConfig";
        private const string SmokePrefabAddress = "Facility_Smoke";
        private FacilityChimneyConfig chimneyConfig;
        private GameObject smokePrefab;

        // Sprite keys already warned about a missing chimney-config entry — one
        // warning per key per scene, not one per spawned instance.
        private readonly HashSet<string> warnedMissingChimneyKeys = new HashSet<string>();

        [Inject]
        public void Construct(
            ICmsProvider cms,
            IFacilityStore facilityStore,
            IGridCoordinateService grid,
            PassabilityManager passability,
            IObjectResolver resolver,
            IAssetLoader assetLoader,
            ISceneReadinessGate readinessGate)
        {
            this.cms = cms;
            this.facilityStore = facilityStore;
            this.grid = grid;
            this.passability = passability;
            this.resolver = resolver;
            this.assetLoader = assetLoader;
            this.readinessGate = readinessGate;
        }

        public bool TryGetFacilityObject(FacilityId id, out GameObject go)
        {
            return facilityObjects.TryGetValue(id, out go);
        }

        /// <summary>
        /// Look up a spawned CMS DefaultFacility GameObject by its DefaultFacility
        /// row "No". Returns false when that No was not spawned (it is IsOwned, its
        /// FacilityNo was missing, or SpawnAll has not run yet). Dev/debug use.
        /// </summary>
        public bool TryGetDefaultFacilityObject(int no, out GameObject go)
        {
            return defaultFacilityObjects.TryGetValue(no, out go);
        }

        /// <summary>
        /// Mark a CMS DefaultFacility "No" to spawn with its SpriteRenderer disabled. MUST be
        /// called BEFORE SpawnAll runs (e.g. from a scene binder's Construct, which the
        /// container invokes before the post-build SpawnAll). Lets a binder own a facility's
        /// visibility from the first frame with no startup flash.
        /// </summary>
        public void SetDefaultFacilityInitiallyHidden(int no)
        {
            initiallyHiddenDefaultNos.Add(no);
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

            // Register the readiness token SYNCHRONOUSLY here — in the scene
            // build-callback window, before any await or deferral — so the gate counts
            // this loader as pending before the login coordinator begins awaiting. A
            // slow FacilityStore (the deferral branch below) must keep the gate pending,
            // which is why registration precedes that branch. Guarded by the spawned
            // early-return above and the null check so a re-entrant SpawnAll does not
            // double-register.
            if (readinessGate != null && readinessToken == null)
            {
                readinessToken = readinessGate.RegisterPending("FacilitySpawner");
            }

            if (facilityStore != null && !facilityStore.IsLoaded)
            {
                facilityStore.Loaded -= OnFacilityStoreLoaded;
                facilityStore.Loaded += OnFacilityStoreLoaded;
                Debug.Log("[FacilitySpawner] Waiting for FacilityStore.Loaded.");
                return;
            }

            SpawnAllAsync(this.GetCancellationTokenOnDestroy()).Forget();
        }

        private void OnFacilityStoreLoaded()
        {
            if (spawned)
            {
                return;
            }
            facilityStore.Loaded -= OnFacilityStoreLoaded;
            SpawnAllAsync(this.GetCancellationTokenOnDestroy()).Forget();
        }

        private async UniTaskVoid SpawnAllAsync(CancellationToken ct)
        {
            // Pre-load every facility art (not just default+placed): inventory items
            // and freshly-bought facilities need the sprite immediately when entering
            // placement preview, and Addressables load is async.
            var addresses = new HashSet<string>();
            foreach (CmsFacilityRow facility in CmsManager.GetAllFacilityRows())
            {
                if (!string.IsNullOrEmpty(facility.Sprite))
                {
                    addresses.Add(facility.Sprite);
                }
            }

            var loadTasks = new List<UniTask>();
            foreach (string addr in addresses)
            {
                loadTasks.Add(LoadFacilityArtAsync(addr, ct));
            }
            // Chimney smoke assets ride the same WhenAll window — awaited (not
            // fire-and-forget) so the first SpawnAllOnce facility already has them.
            loadTasks.Add(LoadSmokeAssetsAsync(ct));
            try
            {
                await UniTask.WhenAll(loadTasks);
            }
            catch (OperationCanceledException)
            {
                // Silent teardown/retry path — NOT a failure. The gate token is left
                // pending; on a retry a fresh scene re-registers and resolves it.
                return;
            }
            catch (Exception ex)
            {
                // Catalog-level throw (a whole-batch Addressables failure, not a
                // per-asset miss). Without this the gate would hang to the full timeout
                // instead of fast-failing the login transition (AC6). Per-asset misses
                // go through TryLoadCachedAsync (returns null → PlaceholderSprites) and
                // never reach here, so AC7's single-missing-asset case is unaffected.
                if (readinessGate != null && readinessToken != null)
                {
                    readinessGate.MarkFailed(readinessToken, ex);
                    readinessToken = null;
                }
                return;
            }

            SpawnAllOnce();
        }

        private async UniTask LoadSmokeAssetsAsync(CancellationToken ct)
        {
            chimneyConfig = await assetLoader.TryLoadCachedAsync<FacilityChimneyConfig>(
                ChimneyConfigAddress, ct);
            smokePrefab = await assetLoader.TryLoadCachedAsync<GameObject>(SmokePrefabAddress, ct);
            // Either may be null (asset missing/unregistered): AttachSmokeIfNeeded
            // then degrades to no-smoke spawns with a per-key warning.
        }

        private async UniTask LoadFacilityArtAsync(string address, CancellationToken ct)
        {
            var controller = await assetLoader.TryLoadCachedAsync<RuntimeAnimatorController>(address, ct);
            if (controller != null)
            {
                controllerCache[address] = controller;
                return;
            }
            var sprite = await assetLoader.TryLoadCachedAsync<Sprite>(address, ct);
            if (sprite != null)
            {
                spriteCache[address] = sprite;
            }
            // No controller, no sprite — PlaceholderSprites will be used at spawn time.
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

                GameObject cmsInstance =
                    SpawnFacility(row.PosX, row.PosY, $"cms_{row.No}", facility, facilityId: default);
                if (cmsInstance != null)
                {
                    defaultFacilityObjects[row.No] = cmsInstance;

                    // A binder registered this No to start hidden (e.g. the dock ship the
                    // HomesteadShipArrivalBinder owns). Disable its SpriteRenderer at the
                    // spawn instant — synchronously, before this frame renders — so it never
                    // shows a single visible frame before the binder decides whether to
                    // reveal it (fixes the "ship flashes then vanishes" flicker on scene
                    // load when the fleet is away). Disable the RENDERER, not the GameObject:
                    // the binder resolves the dock via GetComponentInChildren<SpriteRenderer>,
                    // which returns null on an inactive GameObject and would break resolution.
                    if (initiallyHiddenDefaultNos.Contains(row.No))
                    {
                        SpriteRenderer sr = cmsInstance.GetComponentInChildren<SpriteRenderer>();
                        if (sr != null)
                        {
                            sr.enabled = false;
                        }
                        // Defensive: disabling the root renderer does not touch a smoke
                        // child's own renderer. Today only the dock ship registers here
                        // (no chimney), but a hidden facility must never leak visible
                        // smoke. Binder-owned reveals re-enable only the root SR — a
                        // smoke-bearing facility would need its own reveal handling.
                        FacilitySmoke smoke = cmsInstance.GetComponentInChildren<FacilitySmoke>();
                        if (smoke != null)
                        {
                            smoke.gameObject.SetActive(false);
                        }
                    }
                }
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

                    GameObject go = SpawnFacility(f.PosX, f.PosY, $"user_{f.Id}", facility, f.Id, direction: f.Direction);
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

            // True completion point. The token-null guard means a re-entrant SpawnAllOnce
            // (or a path where the token was already consumed by MarkFailed) does not
            // double-MarkReady — and the gate's MarkReady is itself idempotent.
            if (readinessGate != null && readinessToken != null)
            {
                readinessGate.MarkReady(readinessToken);
                readinessToken = null;
            }
        }

        // The Dock facility is a walkable floor platform; it renders BELOW gameplay objects so
        // ships/characters draw on top of it. Placed on the CloudOverlay layer (which sits between
        // Ground and GameplayYSort) at an order below the arrival ship's CloudOverlay order
        // (ShipApproachAnimator.MovingShipSeaSortingOrder = -10) so the moving ship is never
        // occluded by the dock. The dock sits in the cleared near-sea pocket, so the cloud never
        // covers it.
        private const int DockSortingOrder = -20;

        private GameObject SpawnFacility(
            int posX, int posY, string idSuffix, CmsFacilityRow facility, FacilityId facilityId,
            bool blockPassability = true, int direction = 0)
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
            if (facility.FacilityType == EFacilityType.Dock)
            {
                // Dock = walkable floor platform: render below GameplayYSort (on CloudOverlay,
                // between Ground and GameplayYSort) at an order below the moving ship (-10), so
                // ships/characters always draw on top of it. See DockSortingOrder.
                sr.sortingLayerName = SortingLayerUtil.CloudOverlay;
                sr.sortingOrder = DockSortingOrder;
            }
            else
            {
                sr.sortingLayerName = SortingLayerUtil.GameplayYSort;
            }
            sr.spriteSortPoint = SpriteSortPoint.Pivot;

            // Animator first (e.g. Facility_Deco_AdvancedChristmasTree.controller),
            // fall back to static Sprite, then PlaceholderSprites for deleted art.
            if (!string.IsNullOrEmpty(facility.Sprite)
                && controllerCache.TryGetValue(facility.Sprite, out RuntimeAnimatorController controller))
            {
                Animator animator = instance.GetComponent<Animator>();
                if (animator == null)
                {
                    animator = instance.AddComponent<Animator>();
                }
                animator.runtimeAnimatorController = controller;
            }
            else if (!string.IsNullOrEmpty(facility.Sprite)
                && spriteCache.TryGetValue(facility.Sprite, out Sprite art))
            {
                sr.sprite = art;
            }
            else
            {
                sr.sprite = PlaceholderSprites.For(facility.Sprite);
            }

            // direction 0 = default, 1 = flipped. The sprite pivot is bottom-center
            // (0.5, 0), so flipX mirrors around the foot anchor's x and leaves the
            // footprint position unchanged. Animator-driven facilities flip too — flipX
            // is on the SpriteRenderer the Animator drives.
            sr.flipX = direction == 1;

            AttachSmokeIfNeeded(instance, facility, direction);

            Vector3Int anchor = new Vector3Int(posX, posY, 0);
            // Iso anchor convention: footprint's south corner sits at the anchor
            // cell's world position (= grid.CellToWorld), regardless of footprint
            // size — the diamond narrows to a point at the south.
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

        /// <summary>
        /// Attaches the always-on chimney smoke child to SecondarySite/TertiarySite
        /// facilities. The smoke is a separate prefab instance (own SpriteRenderer +
        /// Animator looping the 4 steam frames) anchored at the per-facility offset
        /// from FacilityChimneyConfig; X mirrors when direction == 1 because the
        /// root's flipX does not move child transforms.
        ///
        /// Sorting: the smoke must draw above its own facility's roof, but a facility
        /// to the SOUTH must still occlude both. Plain Y-sort would hide the smoke
        /// behind its own roof (the smoke transform sits higher in world Y), and a
        /// bare sortingOrder bump would wrongly draw it over southern neighbors —
        /// so the facility root gets a SortingGroup (same layer, order 0): the group
        /// Y-sorts against the world by the root position (identical to the previous
        /// pivot sort point) while the smoke's order 1 wins only inside the group.
        /// Added only to smoke-bearing facilities — all others keep the bare-renderer
        /// path untouched.
        /// </summary>
        private void AttachSmokeIfNeeded(GameObject instance, CmsFacilityRow facility, int direction)
        {
            if (facility.ConstructCategory != EConstructCategory.SecondarySite
                && facility.ConstructCategory != EConstructCategory.TertiarySite)
            {
                return;
            }
            if (chimneyConfig == null || smokePrefab == null)
            {
                return;
            }
            if (!chimneyConfig.TryGetOffset(facility.Sprite, out Vector2 offset))
            {
                // A chimney-category facility with no authored anchor: spawn without
                // smoke, but never silently — warn once per sprite key so a newly
                // added facility surfaces in the console instead of just looking off.
                if (warnedMissingChimneyKeys.Add(facility.Sprite))
                {
                    Debug.LogWarning(
                        $"[FacilitySpawner] No FacilityChimneyConfig entry for '{facility.Sprite}' " +
                        $"(ConstructCategory {facility.ConstructCategory}) — spawning without smoke.");
                }
                return;
            }

            GameObject smoke = UnityEngine.Object.Instantiate(smokePrefab, instance.transform);
            smoke.name = "Smoke";
            FacilitySmoke facilitySmoke = smoke.GetComponent<FacilitySmoke>();
            if (facilitySmoke == null)
            {
                facilitySmoke = smoke.AddComponent<FacilitySmoke>();
            }
            facilitySmoke.Initialize(offset, chimneyConfig.SmokeScale, direction);

            if (instance.GetComponent<SortingGroup>() == null)
            {
                SortingGroup group = instance.AddComponent<SortingGroup>();
                group.sortingLayerName = SortingLayerUtil.GameplayYSort;
                group.sortingOrder = 0;
            }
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
