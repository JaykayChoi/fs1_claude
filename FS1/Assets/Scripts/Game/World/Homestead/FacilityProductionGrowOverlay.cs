using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering;
using FS1.Cms;
using FS1.Core.Assets;
using FS1.Models;
using FS1.Network;
using FS1.Network.Core;

namespace FS1.Game.World.Homestead
{
    /// <summary>
    /// Crop-growth overlay attached by <see cref="FacilitySpawner"/> to every USER-OWNED
    /// facility (alongside <see cref="FacilityProductionVisual"/> and
    /// <see cref="FacilityProductionTicker"/>). While the facility is running a production
    /// whose CMS row carries a <c>GrowImage</c> (today only the 4x4 cropland, FacilityNo 101),
    /// it renders a stage sprite on top of the facility art that advances as the production
    /// clock runs: the cycle <c>DurationSec</c> is split into 4 equal segments, so the overlay
    /// shows stage 1 in the first quarter of the elapsed time and stage 4 in the last quarter
    /// (and stays at stage 4 once a full cycle has elapsed, until the server settles and the
    /// clock advances to the next cycle). Productions with an empty <c>GrowImage</c> (every
    /// non-cropland recipe) keep this component dormant — no child renderer is ever created.
    ///
    /// Data-driven, not facility-hardcoded: the overlay sprite addresses are
    /// <c>{GrowImage}_{stage}</c> (e.g. <c>GoodsGrow_Wheat_3</c>) in the Art_ProductionGrow
    /// Addressables group, authored as 256x164 sprites with the SAME bottom-center pivot / PPU 64
    /// as Facility_Cropland so a child at local origin overlays the field exactly. If a designer
    /// adds a GrowImage to a non-cropland production, matching-footprint art must be authored for
    /// it — the overlay simply loads whatever {GrowImage}_{stage} resolves to.
    ///
    /// Timing mirrors <see cref="FacilityProductionTicker"/>: a ~1s Update poll re-evaluates the
    /// facility (looked up fresh each tick — FacilityStore rebuilds its list on every change, so a
    /// cached reference would go stale) rather than subscribing to store events, which keeps the
    /// per-second stage recompute and the producing-start/stop transition on one cheap path.
    /// </summary>
    public sealed class FacilityProductionGrowOverlay : MonoBehaviour
    {
        // Re-evaluate stage/visibility roughly once per second. The shortest crop cycle is
        // 120s (Wheat) → 30s per stage, so sub-second cadence would only waste work; a whole-
        // second poll resolves a stage boundary within 1s, which is imperceptible for a crop.
        private const float TickIntervalSec = 1f;

        // Growth stages per crop. The source art (GoodsGrow_<crop>_1..4) and the CMS-driven
        // "split DurationSec into 4" rule are both fixed at 4, so this is a shared constant,
        // not a per-row value.
        private const int StageCount = 4;

        private FacilityId facilityId;
        private IFacilityStore facilityStore;
        private ICmsProvider cms;
        private IGameClock clock;
        private IAssetLoader assetLoader;

        // VISITOR READ-ONLY: when non-null, this is a FRIEND's facility from the visit-payload
        // snapshot (never present in the own FacilityStore). FindFacility returns it directly, so the
        // crop overlay advances from the friend's ProducingStartUnixSec against the live clock and
        // stays at the final stage past a full cycle — exactly the own-facility behaviour before the
        // server settles. Pure display: no store lookup, no mutation.
        private Facility staticFacility;

        // Lazily created on the first stage shown (a dormant facility — no GrowImage production —
        // never allocates these). overlayRenderer lives on a child of the base SpriteRenderer's
        // transform at local origin so its bottom-center pivot coincides with the facility foot.
        private SpriteRenderer overlayRenderer;

        // Tick accumulator; seeded to the interval so the first Update refreshes immediately
        // (no up-to-1s blank frame on a facility that is already mid-production at spawn).
        private float elapsed = TickIntervalSec;
        private bool initialized;

        // What the overlay currently shows, to skip redundant async loads. -1 = nothing shown
        // (hidden). Keyed by (productionNo, stage): a change in either reloads the sprite.
        private int shownProductionNo = -1;
        private int shownStage = -1;

        // Cancels an in-flight sprite load when the desired (productionNo, stage) changes again
        // before the await completes, and on destroy. Recreated per load request.
        private CancellationTokenSource loadCts;

        public void Init(
            FacilityId facilityId,
            IFacilityStore facilityStore,
            ICmsProvider cms,
            IGameClock clock,
            IAssetLoader assetLoader)
        {
            this.facilityId = facilityId;
            this.facilityStore = facilityStore;
            this.cms = cms;
            this.clock = clock;
            this.assetLoader = assetLoader;
            initialized = true;
        }

        // VISITOR READ-ONLY variant: drive the overlay from a friend's facility snapshot instead of
        // the own FacilityStore. No facilityId / store — FindFacility returns the held snapshot, so
        // the crop stage advances against the live clock exactly as the owned path does.
        public void InitStatic(
            Facility facility,
            ICmsProvider cms,
            IGameClock clock,
            IAssetLoader assetLoader)
        {
            this.staticFacility = facility;
            this.cms = cms;
            this.clock = clock;
            this.assetLoader = assetLoader;
            initialized = true;
        }

        private void Update()
        {
            // Deps arrive via Init after AddComponent; ignore frames before that (the
            // ShipController "null guards in Update" pattern, same as FacilityProductionTicker).
            if (!initialized)
            {
                return;
            }
            elapsed += Time.deltaTime;
            if (elapsed < TickIntervalSec)
            {
                return;
            }
            elapsed = 0f;
            Refresh();
        }

        // Decides whether a crop overlay should show this tick and, if so, at which stage.
        // Show condition (the "producing" 2-AND): the facility is placed, a recipe is selected
        // (ProductionNo != 0) AND a crew is assigned (AssignedCrewNo != 0) — a facility with a
        // recipe but no worker is NOT producing, so its crops must not animate. The clock must
        // also be set (ProducingStartUnixSec != 0) since the stage math needs the start time; crops
        // carry no materials, so crew + recipe + clock is the full producing predicate for them.
        // That production's CMS row must also have a GrowImage.
        private void Refresh()
        {
            Facility facility = FindFacility();
            if (facility == null
                || facility.State < EFacilityState.Placed
                || facility.ProductionNo.Value == 0
                || facility.AssignedCrewNo.Value == 0
                || facility.ProducingStartUnixSec.Value == 0)
            {
                Hide();
                return;
            }

            CmsProductionRow production = cms?.GetProduction(facility.ProductionNo);
            if (production == null
                || string.IsNullOrEmpty(production.GrowImage)
                || production.DurationSec <= 0)
            {
                Hide();
                return;
            }

            int stage = ComputeStage(facility.ProducingStartUnixSec.Value, production.DurationSec);
            ShowStage(facility.ProductionNo.Value, production.GrowImage, stage);
        }

        // Splits the cycle duration into StageCount equal segments and maps the elapsed time onto
        // a 1..StageCount stage. Clamped both ends: a negative elapsed (clock skew / start in the
        // future) shows stage 1, and an elapsed beyond one full cycle stays at the final stage
        // until the server settles and advances the clock to the next cycle.
        private int ComputeStage(long producingStartUnixSec, int durationSec)
        {
            long elapsedSec = clock.GetUnixSec() - producingStartUnixSec;
            if (elapsedSec < 0)
            {
                elapsedSec = 0;
            }
            long segment = elapsedSec * StageCount / durationSec;
            int stage = (int)segment + 1;
            if (stage < 1)
            {
                stage = 1;
            }
            else if (stage > StageCount)
            {
                stage = StageCount;
            }
            return stage;
        }

        // Loads and shows {growImage}_{stage}; no-ops when that exact sprite is already shown.
        private void ShowStage(int productionNo, string growImage, int stage)
        {
            if (overlayRenderer != null
                && overlayRenderer.enabled
                && shownProductionNo == productionNo
                && shownStage == stage)
            {
                return;
            }
            shownProductionNo = productionNo;
            shownStage = stage;
            LoadAndApplyAsync(productionNo, stage, $"{growImage}_{stage}").Forget();
        }

        private async UniTaskVoid LoadAndApplyAsync(int productionNo, int stage, string address)
        {
            loadCts?.Cancel();
            loadCts?.Dispose();
            loadCts = CancellationTokenSource.CreateLinkedTokenSource(
                this.GetCancellationTokenOnDestroy());
            CancellationToken ct = loadCts.Token;

            Sprite sprite;
            try
            {
                sprite = await assetLoader.TryLoadCachedAsync<Sprite>(address, ct);
            }
            catch (OperationCanceledException)
            {
                // Superseded by a newer stage/production or the facility was destroyed — drop it.
                return;
            }

            // A newer ShowStage may have run while awaiting; only apply if still the desired one.
            if (ct.IsCancellationRequested
                || shownProductionNo != productionNo
                || shownStage != stage)
            {
                return;
            }
            if (sprite == null)
            {
                // Missing/unregistered art (e.g. a GrowImage with no authored stage sprite):
                // hide rather than show a broken overlay. shownStage stays set so we do not
                // spin re-loading the same missing address every tick.
                if (overlayRenderer != null)
                {
                    overlayRenderer.enabled = false;
                }
                return;
            }

            EnsureOverlayRenderer();
            if (overlayRenderer == null)
            {
                return;
            }
            overlayRenderer.sprite = sprite;
            overlayRenderer.enabled = true;
        }

        private void Hide()
        {
            if (overlayRenderer != null)
            {
                overlayRenderer.enabled = false;
            }
            shownProductionNo = -1;
            shownStage = -1;
            if (loadCts != null)
            {
                loadCts.Cancel();
                loadCts.Dispose();
                loadCts = null;
            }
        }

        // Creates the child overlay renderer on first use, parented under the base SpriteRenderer
        // at local origin so the overlay's bottom-center pivot coincides with the facility foot.
        // A SortingGroup on the root makes the overlay's order-1 win ONLY within this facility
        // (drawing above the field art) while the whole facility still Y-sorts against the world
        // by its root position — the exact pattern FacilitySpawner uses for chimney smoke, so a
        // facility to the south still correctly occludes the crops.
        private void EnsureOverlayRenderer()
        {
            if (overlayRenderer != null)
            {
                return;
            }
            SpriteRenderer baseRenderer = GetComponentInChildren<SpriteRenderer>();
            if (baseRenderer == null)
            {
                return;
            }

            if (GetComponent<SortingGroup>() == null)
            {
                SortingGroup group = gameObject.AddComponent<SortingGroup>();
                group.sortingLayerName = baseRenderer.sortingLayerName;
                group.sortingOrder = 0;
            }

            var overlayGo = new GameObject("CropGrowOverlay");
            overlayGo.transform.SetParent(baseRenderer.transform, false);
            overlayRenderer = overlayGo.AddComponent<SpriteRenderer>();
            overlayRenderer.sortingLayerName = baseRenderer.sortingLayerName;
            // +1 wins only inside the SortingGroup (above the field), never against neighbors.
            overlayRenderer.sortingOrder = baseRenderer.sortingOrder + 1;
            overlayRenderer.spriteSortPoint = SpriteSortPoint.Pivot;
            // Match the facility's horizontal flip (direction 1) so a mirrored field keeps its
            // crops aligned; flipX is per-renderer, so the parent's flip does not propagate.
            overlayRenderer.flipX = baseRenderer.flipX;
        }

        // Looks the facility up by id each tick (FacilityStore rebuilds its list on every change,
        // so a cached Facility reference would go stale) — identical to the ticker's lookup.
        private Facility FindFacility()
        {
            // VISITOR READ-ONLY: a friend's facility lives only in the visit snapshot, never the own
            // store — return it directly (it never mutates, so no per-tick re-lookup is needed).
            if (staticFacility != null)
            {
                return staticFacility;
            }
            if (facilityStore == null)
            {
                return null;
            }
            var facilities = facilityStore.Facilities;
            for (int i = 0; i < facilities.Count; i++)
            {
                Facility f = facilities[i];
                if (f.Id.Value == facilityId.Value)
                {
                    return f;
                }
            }
            return null;
        }

        private void OnDestroy()
        {
            initialized = false;
            if (loadCts != null)
            {
                loadCts.Cancel();
                loadCts.Dispose();
                loadCts = null;
            }
        }
    }
}
