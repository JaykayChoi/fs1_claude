using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering;
using FS1.Backend;
using FS1.Cms;
using FS1.Core.Assets;
using FS1.Core.Utility;
using FS1.Models;
using FS1.Models.Application;
using FS1.Network;
using FS1.Network.Core;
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
    /// IGridCoordinateService. Owned spawns also carry a FacilityProductionVisual
    /// (chimney smoke + idle/production_idle animator switch) that this spawner
    /// refreshes from IFacilityStore.IsProducing on FacilityStore.Loaded/FacilityUpdated.
    /// </summary>
    public sealed class FacilitySpawner : MonoBehaviour
    {
        [SerializeField] private Transform facilityRoot;
        [SerializeField] private GameObject facilityPrefab;

        private ICmsProvider cms;
        private IFacilityStore facilityStore;
        // Handed to each owned facility's FacilityProductionTicker (its material gate for
        // settling). The production VISUAL no longer reads it — IsProducing is clock-keyed.
        private IItemStore itemStore;
        private IGridCoordinateService grid;
        private PassabilityManager passability;
        private IObjectResolver resolver;
        private IAssetLoader assetLoader;
        private ISceneReadinessGate readinessGate;
        // Production deps handed to each owned facility's FacilityProductionTicker.
        private IFacilityBackend facilityBackend;
        private IGameClock gameClock;
        // Project-scoped bridge the tutorial overlay reads to resolve facility world bounds; this
        // scene's spawner registers itself here on load (replaces the former static Current).
        private IHomesteadFacilityLocator facilityLocator;
        // Read-only friend-visit state (project-scoped). While visiting a friend's homestead the
        // spawner renders the FRIEND's facilities from the visit payload instead of the own
        // FacilityStore, skips all own-store subscriptions, and attaches no click handlers /
        // tickers — see SpawnAllOnce.
        private IReadOnlyFriendVisitState friendVisitState;
        private bool spawned;

        // Homestead-scoped in-flight guard for the per-facility auto-settle tick. Owned HERE
        // (the spawner is not destroyed on a per-facility respawn), so the guard survives a
        // Despawn/SpawnOwnedFacility cycle and a recreated ticker cannot double-fire a settle
        // that is still in flight. Injected into every ticker via Init.
        private readonly HashSet<FacilityId> inFlightSettles = new HashSet<FacilityId>();
        // Spawner-lifetime token for the ticker settle calls: cancelled in OnDestroy (Homestead
        // teardown / scene unload), NOT on a per-facility respawn — so a respawn never cancels
        // an in-flight settle. Created in Construct.
        private CancellationTokenSource settleCts;

        // Pending token held from SpawnAll() (synchronous registration window) until the
        // true completion point at the end of SpawnAllOnce(). Null when no gate attempt
        // is in flight (e.g. a re-entrant SpawnAll after spawned == true).
        private object readinessToken;

        private readonly Dictionary<FacilityId, GameObject> facilityObjects =
            new Dictionary<FacilityId, GameObject>();

        // Storage level a facility was last spawned at, keyed by FacilityId. Used
        // by OnFacilityUpdated to detect a storage LEVEL change (level-up / cheat)
        // and respawn ONLY that instance with its new sprite — without it, the
        // FacilityUpdated event (which also fires for unrelated buy/move/keep
        // changes already handled elsewhere) would have no way to tell a real
        // level change apart and would either over-respawn or miss it.
        private readonly Dictionary<FacilityId, int> spawnedStorageLevels =
            new Dictionary<FacilityId, int>();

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
        // Self-contained animated-facility prefabs, keyed by base Sprite. A
        // "{Sprite}_Anim" prefab (e.g. SheepFence's static fence + 3 walking sheep
        // children) cannot be expressed as a flat root sprite-swap, so it ships as a
        // whole prefab the spawner instantiates as-is. Supersedes controller/sprite.
        private readonly Dictionary<string, GameObject> animPrefabCache =
            new Dictionary<string, GameObject>();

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
            IItemStore itemStore,
            IGridCoordinateService grid,
            PassabilityManager passability,
            IObjectResolver resolver,
            IAssetLoader assetLoader,
            ISceneReadinessGate readinessGate,
            IFacilityBackend facilityBackend,
            IGameClock gameClock,
            IHomesteadFacilityLocator facilityLocator,
            IReadOnlyFriendVisitState friendVisitState)
        {
            this.cms = cms;
            this.facilityStore = facilityStore;
            this.itemStore = itemStore;
            this.grid = grid;
            this.passability = passability;
            this.resolver = resolver;
            this.assetLoader = assetLoader;
            this.readinessGate = readinessGate;
            this.facilityBackend = facilityBackend;
            this.gameClock = gameClock;
            this.facilityLocator = facilityLocator;
            this.friendVisitState = friendVisitState;
            settleCts = new CancellationTokenSource();
            // Publish this scene's spawner so the persistent guided-produce overlay can resolve
            // facility world bounds. Construct runs once per scene load on the single instance.
            facilityLocator.Register(this);
        }

        public bool TryGetFacilityObject(FacilityId id, out GameObject go)
        {
            return facilityObjects.TryGetValue(id, out go);
        }

        /// <summary>
        /// World-space sprite bounds of the FIRST spawned, placed facility whose CMS No matches
        /// <paramref name="facilityNo"/>. Used by the guided-produce tutorial overlay to project
        /// the facility's on-screen rect (the spec's "highlight first match only"). Returns false
        /// when no such facility is spawned yet, its GameObject was destroyed, or it has no
        /// SpriteRenderer — every miss is the overlay's fail-closed signal (hide the highlight),
        /// never a throw. Bounds come from the live SpriteRenderer, so the rect already reflects
        /// the facility's footprint + roof and tracks the camera when the overlay re-projects.
        /// </summary>
        public bool TryGetFacilityWorldBounds(FacilityNo facilityNo, out Bounds bounds)
        {
            bounds = default;
            if (facilityStore == null)
            {
                return false;
            }
            // Match by CMS No on the store's owned list, then resolve that instance's GameObject
            // (facilityObjects is keyed by FacilityId). First match wins — the spec highlights
            // only the first placed facility of the target No.
            for (int i = 0; i < facilityStore.Facilities.Count; i++)
            {
                Facility f = facilityStore.Facilities[i];
                if (f.No.Value != facilityNo.Value || f.State < EFacilityState.Placed)
                {
                    continue;
                }
                if (!facilityObjects.TryGetValue(f.Id, out GameObject go) || go == null)
                {
                    continue;
                }
                SpriteRenderer sr = go.GetComponentInChildren<SpriteRenderer>();
                if (sr == null)
                {
                    continue;
                }
                bounds = sr.bounds;
                return true;
            }
            return false;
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
            CmsFacilityRow cmsRow = cms.GetFacility(facilityNo);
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

        // Renders a single PLACED facility that was added at RUNTIME — specifically the
        // born-Placed row produced by facility/buy with state=Placed (the deferred-purchase OK
        // path). The FacilityStore-change reaction (OnFacilityUpdated) only respawns a
        // level-changed STORAGE row; it does NOT spawn a newly-added non-storage placed facility,
        // so without this call a bought-and-placed facility would have no GO until the next full
        // SpawnAll (i.e. only after a reload). FacilityEditController calls this right after a
        // successful pending-purchase BuyPlaceAsync so the placement is visible immediately.
        // Idempotent (despawn-then-spawn): safe even if a store-change reaction already spawned
        // the row (e.g. a bought storage), guaranteeing exactly one GO for the id.
        public bool SpawnPlacedFacility(Facility f)
        {
            if (!spawned || f == null || f.State < EFacilityState.Placed)
            {
                return false;
            }
            Despawn(f.Id);
            return SpawnOwnedFacility(f);
        }

        public void Despawn(FacilityId id)
        {
            if (facilityObjects.TryGetValue(id, out GameObject go))
            {
                facilityObjects.Remove(id);
                spawnedStorageLevels.Remove(id);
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

            // VISITOR READ-ONLY: while visiting a friend's homestead the spawner sources the friend's
            // Facilities from the visit payload, NOT the own FacilityStore — so it must never defer on
            // the own store's Loaded event (that would couple the visitor render to own state and, if
            // the own store were ever unloaded, hang the readiness gate). Skip the deferral while
            // visiting; the payload is already in hand.
            bool visiting = friendVisitState != null && friendVisitState.IsVisiting;
            if (!visiting && facilityStore != null && !facilityStore.IsLoaded)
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
            foreach (CmsFacilityRow facility in cms.GetAllFacilityRows())
            {
                if (!string.IsNullOrEmpty(facility.Sprite))
                {
                    addresses.Add(facility.Sprite);
                }
            }
            // Storage facilities render a per-LEVEL sprite from CmsStorageLevel,
            // NOT their base Facility.Sprite. Those addresses (Facility_Storage1..7)
            // live only in the StorageLevel rows, so add them here or a level>1
            // respawn would fall through to PlaceholderSprites (silent art miss).
            foreach (CmsStorageLevelRow level in cms.GetAllStorageLevelRows())
            {
                if (!string.IsNullOrEmpty(level.Sprite))
                {
                    addresses.Add(level.Sprite);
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
            // Richest art first: a "{address}_Anim" prefab (e.g. the SheepFence
            // sheep-in-pen rig) bakes its own fence sprite + Animator + animated
            // child renderers, so it supersedes a bare controller/sprite. Probed for
            // every facility; almost all have none and resolve to null harmlessly.
            var animPrefab = await assetLoader.TryLoadCachedAsync<GameObject>($"{address}_Anim", ct);
            if (animPrefab != null)
            {
                animPrefabCache[address] = animPrefab;
                return;
            }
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

            foreach (CmsDefaultFacilityRow row in cms.GetAllDefaultFacilityRows())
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

            bool visiting = friendVisitState != null && friendVisitState.IsVisiting;
            if (visiting)
            {
                // VISITOR READ-ONLY: render the FRIEND's facilities from the visit payload, never the
                // own FacilityStore. facilityId: default keeps them out of the owned bookkeeping
                // (facilityObjects / click handler / respawn), while visitorFacility: f gives each one
                // read-only PRODUCTION VISUALS (smoke + producing animation + crop-grow overlay) so a
                // producing friend settlement looks alive. The auto-settle TICKER is still skipped
                // (it would settle through the visitor's OWN IFacilityBackend — a forbidden own-state
                // mutation) and no FacilityClickHandler is attached (visitor facilities are
                // non-interactive). Nothing is recorded in facilityObjects (that map keys own-store
                // bookkeeping — clicks, respawns, tutorial bounds — none of which apply while visiting).
                List<Facility> friendFacilities = friendVisitState.Current?.Facilities;
                if (friendFacilities != null)
                {
                    foreach (Facility f in friendFacilities)
                    {
                        if (f.State < EFacilityState.Placed)
                        {
                            continue;
                        }
                        CmsFacilityRow friendRow = cms.GetFacility(f.No);
                        if (friendRow == null)
                        {
                            Debug.LogWarning(
                                $"[FacilitySpawner] Visitor facility {f.Id}: FacilityNo {f.No} not found in CMS.");
                            continue;
                        }
                        // storageLevel: 0 renders the base storage sprite. The friend's per-level Opt
                        // is not resolved here — a visual-only nicety outside the read-only render's scope.
                        GameObject friendGo = SpawnFacility(
                            f.PosX, f.PosY, $"friend_{f.Id}", friendRow, facilityId: default,
                            direction: f.Direction, storageLevel: 0, visitorFacility: f);
                        if (friendGo != null)
                        {
                            ownedCount++;
                        }
                    }
                }
            }
            else if (facilityStore != null)
            {
                foreach (var f in facilityStore.Facilities)
                {
                    if (f.State < EFacilityState.Placed)
                    {
                        continue;
                    }
                    if (SpawnOwnedFacility(f))
                    {
                        ownedCount++;
                    }
                }
            }

            spawned = true;
            Debug.Log($"[FacilitySpawner] Spawned CMS:{cmsCount} + Owned:{ownedCount} facilities.");

            // Now that the initial spawn is done, listen for storage level changes
            // (level-up / cheat) so the placed storage's sprite updates live. The
            // initial-spawn-complete point is the right place to subscribe: the
            // spawnedStorageLevels baseline is populated, so OnFacilityUpdated has
            // a level to diff against. Idempotent via -= then +=.
            //
            // VISITOR READ-ONLY: skipped entirely while visiting. These subscriptions react to the
            // OWN FacilityStore (storage-level respawn + producing-visual refresh); reacting to it in a
            // friend's homestead would respawn/refresh the visitor's own facilities over the friend's
            // render. The visitor spawned no own facilities and holds no own-store bookkeeping, so
            // there is nothing to keep in sync — leave the own store completely untouched.
            if (!visiting && facilityStore != null)
            {
                facilityStore.FacilityUpdated -= OnFacilityUpdated;
                facilityStore.FacilityUpdated += OnFacilityUpdated;
                // A mid-session facility/status full reload fires Loaded (not
                // FacilityUpdated) — re-evaluate producing states then too. The
                // initial Loaded already happened before this subscription, so no
                // double work on scene start.
                facilityStore.Loaded -= RefreshProductionVisuals;
                facilityStore.Loaded += RefreshProductionVisuals;
            }
            // No ItemStore.ItemsChanged subscription: IsProducing is clock-keyed, not
            // material-keyed, so an inventory delta alone never flips producing state —
            // every transition (changeProduction / assignCrew / the material-limited stop
            // in addProducedCount / the facility/status batch settle) arrives as a
            // FacilityUpdated or Loaded, both already wired above.

            // True completion point. The token-null guard means a re-entrant SpawnAllOnce
            // (or a path where the token was already consumed by MarkFailed) does not
            // double-MarkReady — and the gate's MarkReady is itself idempotent.
            if (readinessGate != null && readinessToken != null)
            {
                readinessGate.MarkReady(readinessToken);
                readinessToken = null;
            }
        }

        // Spawns one user-owned, placed facility through the full pipeline (sprite/
        // level resolution, footprint passability, y-sort, click handler) and records
        // it in facilityObjects + spawnedStorageLevels. Returns true when an instance
        // was created. Shared by the initial SpawnAllOnce pass and the level-change
        // respawn in OnFacilityUpdated so both go through the IDENTICAL pipeline (no
        // in-place sprite swap that would bypass footprint/y-sort).
        private bool SpawnOwnedFacility(Facility f)
        {
            CmsFacilityRow facility = cms.GetFacility(f.No);
            if (facility == null)
            {
                Debug.LogWarning(
                    $"[FacilitySpawner] FacilityStore entry {f.Id}: FacilityNo {f.No} not found in CMS.");
                return false;
            }

            // Storage renders a per-level sprite. Storage is unique (Item MaxAmount=1),
            // so the single placed storage's level is FacilityStore.PlacedStorageLevel;
            // non-storage facilities pass 0 (base sprite). 0 also covers a storage whose
            // opt level is unparseable — ResolveSpriteKey then falls back to the base.
            int storageLevel = facility.FacilityType == EFacilityType.Storage
                ? (facilityStore.PlacedStorageLevel ?? 0)
                : 0;

            GameObject go = SpawnFacility(
                f.PosX, f.PosY, $"user_{f.Id}", facility, f.Id,
                direction: f.Direction, storageLevel: storageLevel);
            if (go == null)
            {
                return false;
            }

            facilityObjects[f.Id] = go;
            spawnedStorageLevels[f.Id] = storageLevel;
            if (facility.IsMovable && f.State >= EFacilityState.Placed)
            {
                AttachFacilityClickHandler(go, f.Id, facility);
            }

            // Initial producing/idle state. Spawn time is the one moment the
            // refresh subscriptions cannot cover (they are wired after the initial
            // spawn pass), so every owned spawn — initial, level-respawn — applies
            // the predicate here.
            var productionVisual = go.GetComponent<FacilityProductionVisual>();
            if (productionVisual != null)
            {
                productionVisual.SetProducing(facilityStore.IsProducing(f));
            }
            return true;
        }

        // Reacts to a FacilityStore change (fired by the FacilityLevelUpStorage /
        // CheatStorageLevel L2C ingests, among others). Respawns ONLY a placed
        // storage whose level differs from what it was last spawned at — buy / move /
        // keep changes (handled by FacilityEditController) leave the level untouched
        // and are skipped here, so this never fights the edit flow. The respawn
        // reuses the full spawn pipeline (Despawn → SpawnOwnedFacility) rather than an
        // in-place sprite swap, so footprint passability and y-sort stay correct.
        private void OnFacilityUpdated()
        {
            if (!spawned || facilityStore == null)
            {
                return;
            }

            for (int i = 0; i < facilityStore.Facilities.Count; i++)
            {
                Facility f = facilityStore.Facilities[i];
                if (f.State < EFacilityState.Placed)
                {
                    continue;
                }

                CmsFacilityRow facility = cms.GetFacility(f.No);
                if (facility == null || facility.FacilityType != EFacilityType.Storage)
                {
                    continue;
                }

                int newLevel = facilityStore.PlacedStorageLevel ?? 0;
                if (spawnedStorageLevels.TryGetValue(f.Id, out int oldLevel)
                    && oldLevel == newLevel)
                {
                    continue;
                }

                // Despawn unblocks nothing on its own; SpawnOwnedFacility re-blocks the
                // footprint. Storage footprint is unchanged across levels, but routing
                // through the pipeline keeps passability/y-sort authoritative.
                Despawn(f.Id);
                SpawnOwnedFacility(f);
            }

            // FacilityUpdated also fires on assignCrew (the derived AssignedCrewNo
            // changed on the target + pulled-from facilities) and buy/move/keep —
            // any of which can flip the producing predicate. Runs after the storage
            // respawn loop so a freshly respawned instance is refreshed too (its
            // spawn-time apply already matches, the early-out makes this free).
            RefreshProductionVisuals();
        }

        // Pushes the current IsProducing verdict into every spawned owned facility.
        // Cheap full pass (tens of entries, per-visual early-out on unchanged
        // state) — fired on FacilityStore.Loaded / FacilityUpdated, which cover every
        // producing-state transition: facility/status (batch settle), facility/assignCrew,
        // changeProduction, and the material-limited stop in addProducedCount.
        private void RefreshProductionVisuals()
        {
            if (!spawned || facilityStore == null)
            {
                return;
            }
            for (int i = 0; i < facilityStore.Facilities.Count; i++)
            {
                Facility f = facilityStore.Facilities[i];
                if (f.State < EFacilityState.Placed)
                {
                    continue;
                }
                if (!facilityObjects.TryGetValue(f.Id, out GameObject go) || go == null)
                {
                    continue;
                }
                var productionVisual = go.GetComponent<FacilityProductionVisual>();
                if (productionVisual != null)
                {
                    productionVisual.SetProducing(facilityStore.IsProducing(f));
                }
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
            bool blockPassability = true, int direction = 0, int storageLevel = 0,
            Facility visitorFacility = null)
        {
            // Storage facilities render a per-LEVEL sprite from CmsStorageLevel
            // (Facility_Storage1..7), NOT their base Facility.Sprite. Resolve the
            // effective sprite key once here; everything below (name, animator,
            // sprite, placeholder) keys off it. Falls back to facility.Sprite when
            // the facility is not a storage, the level is unknown (0), or the
            // CmsStorageLevel row/Sprite is missing — never throws (AC: no throw on
            // a missing level row/sprite).
            string spriteKey = ResolveSpriteKey(facility, storageLevel);

            // A "{Sprite}_Anim" prefab (e.g. SheepFence's 3-sheep-in-pen rig) is a
            // self-contained animated facility — instantiate it as-is and skip the
            // sprite/controller swap below (it carries its own).
            GameObject instance;
            bool usedAnimPrefab = false;
            if (!string.IsNullOrEmpty(spriteKey)
                && animPrefabCache.TryGetValue(spriteKey, out GameObject animPrefab)
                && resolver != null)
            {
                instance = resolver.Instantiate(animPrefab, facilityRoot != null ? facilityRoot : transform);
                instance.name = $"Facility_{spriteKey}_{idSuffix}";
                usedAnimPrefab = true;
            }
            else if (facilityPrefab != null && resolver != null)
            {
                instance = resolver.Instantiate(facilityPrefab, facilityRoot != null ? facilityRoot : transform);
                instance.name = $"Facility_{spriteKey}_{idSuffix}";
            }
            else
            {
                instance = new GameObject($"Facility_{spriteKey}_{idSuffix}");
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
            // spriteKey == the level sprite for storage, the base sprite otherwise.
            // The animator ref is kept past the branch: FacilityProductionVisual
            // needs it for the idle/production_idle state switch on owned spawns.
            Animator animator = null;
            if (usedAnimPrefab)
            {
                // Self-contained rig: its Animator + controller + animated child
                // renderers are baked in, and the root SpriteRenderer already holds
                // the fence art — don't swap the sprite or reassign a controller.
                // animator is kept for FacilityProductionVisual; the single-state
                // loop has no idle/production_idle states, so that component (which
                // gates on both existing) leaves it untouched.
                animator = instance.GetComponent<Animator>();
            }
            else if (!string.IsNullOrEmpty(spriteKey)
                && controllerCache.TryGetValue(spriteKey, out RuntimeAnimatorController controller))
            {
                animator = instance.GetComponent<Animator>();
                if (animator == null)
                {
                    animator = instance.AddComponent<Animator>();
                }
                animator.runtimeAnimatorController = controller;
            }
            else if (!string.IsNullOrEmpty(spriteKey)
                && spriteCache.TryGetValue(spriteKey, out Sprite art))
            {
                sr.sprite = art;
            }
            else
            {
                sr.sprite = PlaceholderSprites.For(spriteKey);
            }

            // direction 0 = default, 1 = flipped. The sprite pivot is bottom-center
            // (0.5, 0), so flipX mirrors around the foot anchor's x and leaves the
            // footprint position unchanged. Animator-driven facilities flip too — flipX
            // is on the SpriteRenderer the Animator drives.
            sr.flipX = direction == 1;

            // Smoke + the producing/idle switch exist only on user-owned spawns:
            // CMS default scenery has no production state and stays idle forever
            // (locked design decision — smoke MEANS "producing", so scenery never
            // smokes). The visual component is attached even when both handles are
            // null-ish so RefreshProductionVisuals can treat every owned instance
            // uniformly.
            // Production visuals — chimney smoke, the producing/idle animator switch, and the
            // crop-grow overlay. Attached for USER-OWNED facilities AND, in read-only VISITOR mode,
            // for a FRIEND's facilities (visitorFacility != null) so a producing friend settlement
            // looks alive. CMS default scenery (both handles null) has no production state and stays
            // idle by design. The auto-settle TICKER is OWN-ONLY: it settles production through
            // IFacilityBackend (a mutation) which must NEVER fire against a friend's facility, so the
            // visitor path skips it — the visuals are pure display and touch no Store/network state.
            bool ownedFacility = facilityId.IsValid;
            bool visitorFacilityProducing = visitorFacility != null;
            if (ownedFacility || visitorFacilityProducing)
            {
                FacilitySmoke smoke = AttachSmokeIfNeeded(instance, facility, direction);
                var productionVisual = instance.AddComponent<FacilityProductionVisual>();
                productionVisual.Initialize(smoke, animator);

                // Per-facility auto-settle tick — OWN facilities ONLY (see the block comment: it
                // mutates through IFacilityBackend, forbidden while visiting). This site is reached
                // by BOTH the initial spawn AND the SpawnOwnedFacility respawn path, so guard against
                // re-adding a second ticker onto a retained GameObject (belt-and-suspenders under any
                // future GameObject pooling). The in-flight guard set + spawner token are
                // Homestead-scoped so they survive the respawn (see field comments).
                if (ownedFacility && instance.GetComponent<FacilityProductionTicker>() == null)
                {
                    var ticker = instance.AddComponent<FacilityProductionTicker>();
                    ticker.Init(
                        facilityId, facilityBackend, facilityStore, itemStore, cms, gameClock,
                        inFlightSettles, settleCts.Token);
                }

                // Crop-growth overlay: shows the GrowImage stage sprite (advancing with the
                // production clock) on facilities whose running recipe carries a GrowImage — today
                // only the 4x4 cropland. OWN facilities read live state from FacilityStore; a friend's
                // read-only facility is driven from its visit-payload snapshot (InitStatic). Dormant
                // (no child renderer) on every non-GrowImage facility. Same no-double-add guard.
                if (instance.GetComponent<FacilityProductionGrowOverlay>() == null)
                {
                    var growOverlay = instance.AddComponent<FacilityProductionGrowOverlay>();
                    if (ownedFacility)
                    {
                        growOverlay.Init(facilityId, facilityStore, cms, gameClock, assetLoader);
                    }
                    else
                    {
                        growOverlay.InitStatic(visitorFacility, cms, gameClock, assetLoader);
                    }
                }

                // OWN facilities get their producing state pushed by SpawnOwnedFacility +
                // RefreshProductionVisuals (both wired to store events). A friend's facility has no
                // such follow-up and no store entry, so push its producing state once here — computed
                // from the snapshot via the same pure IsProducing predicate (read-only: it reads the
                // passed Facility's own fields, never the store's list).
                if (visitorFacilityProducing)
                {
                    productionVisual.SetProducing(facilityStore.IsProducing(visitorFacility));
                }
            }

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
        /// Resolves the effective sprite/animator address for a facility. Storage
        /// facilities (CMS FacilityType == Storage) render the per-level art from
        /// CmsStorageLevel[level].Sprite instead of their base Facility.Sprite, so
        /// the same facility shows a different building as it is upgraded. Returns
        /// the base Facility.Sprite when the facility is not a storage, the level is
        /// unknown (storageLevel <= 0), or the StorageLevel row / its Sprite is
        /// missing — never throws, so a missing CMS row degrades to the base sprite
        /// (and ultimately PlaceholderSprites) rather than breaking the spawn.
        /// </summary>
        private string ResolveSpriteKey(CmsFacilityRow facility, int storageLevel)
        {
            if (facility.FacilityType != EFacilityType.Storage || storageLevel <= 0)
            {
                return facility.Sprite;
            }
            CmsStorageLevelRow levelRow = cms?.GetStorageLevel(storageLevel);
            if (levelRow == null || string.IsNullOrEmpty(levelRow.Sprite))
            {
                return facility.Sprite;
            }
            return levelRow.Sprite;
        }

        /// <summary>
        /// Attaches the chimney smoke child to SecondarySite/TertiarySite facilities
        /// and returns its FacilitySmoke (null when no smoke was attached). The smoke
        /// is a separate prefab instance (own SpriteRenderer + Animator looping the 4
        /// steam frames) anchored at the per-facility offset from
        /// FacilityChimneyConfig; X mirrors when direction == 1 because the root's
        /// flipX does not move child transforms. The child starts INACTIVE — smoke is
        /// the production-idle marker, and FacilityProductionVisual activates it only
        /// while the facility is producing.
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
        private FacilitySmoke AttachSmokeIfNeeded(
            GameObject instance, CmsFacilityRow facility, int direction)
        {
            if (facility.ConstructCategory != EConstructCategory.SecondarySite
                && facility.ConstructCategory != EConstructCategory.TertiarySite)
            {
                return null;
            }
            if (chimneyConfig == null || smokePrefab == null)
            {
                return null;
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
                return null;
            }

            GameObject smoke = UnityEngine.Object.Instantiate(smokePrefab, instance.transform);
            smoke.name = "Smoke";
            FacilitySmoke facilitySmoke = smoke.GetComponent<FacilitySmoke>();
            if (facilitySmoke == null)
            {
                facilitySmoke = smoke.AddComponent<FacilitySmoke>();
            }
            facilitySmoke.Initialize(offset, chimneyConfig.SmokeScale, direction);
            // Production-gated: born hidden, FacilityProductionVisual.SetProducing
            // turns it on. Deactivating the GameObject (not just the renderer) also
            // pauses its Animator for free.
            smoke.SetActive(false);

            if (instance.GetComponent<SortingGroup>() == null)
            {
                SortingGroup group = instance.AddComponent<SortingGroup>();
                group.sortingLayerName = SortingLayerUtil.GameplayYSort;
                group.sortingOrder = 0;
            }
            return facilitySmoke;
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
            // Unregister from the locator so the guided-produce overlay fails closed between scenes
            // (a stale pointer to a torn-down spawner would otherwise resolve destroyed GameObjects).
            // Unregister is guarded so an additive Home→Home reload's newer instance isn't cleared.
            facilityLocator?.Unregister(this);
            if (facilityStore != null)
            {
                facilityStore.Loaded -= OnFacilityStoreLoaded;
                facilityStore.Loaded -= RefreshProductionVisuals;
                facilityStore.FacilityUpdated -= OnFacilityUpdated;
            }
            // Homestead teardown: cancel any in-flight ticker settles (their awaits unwind and
            // each finally clears its guard entry), then drop the token source.
            if (settleCts != null)
            {
                settleCts.Cancel();
                settleCts.Dispose();
                settleCts = null;
            }
        }
    }
}
