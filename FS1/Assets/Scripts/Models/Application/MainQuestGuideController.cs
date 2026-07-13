using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Core.Navigation;
using FS1.Game.World.Homestead;
using FS1.Models;
using FS1.Network;
using UnityEngine;
using UnityEngine.SceneManagement;
using VContainer.Unity;

namespace FS1.Models.Application
{
    // Workflow behind the non-blocking MainQuestGuide hint (the quest-tap contextual highlight).
    // The controller IS the IMainQuestGuideService impl (reconciling the locked
    // MainQuestGuideController name with the FS1 Service convention). It resolves the guide stage
    // from live App State, advances the catalog chain, and arbitrates the cross-scene resume —
    // modelled on MqPlaceFacilityPresentationStep's self-healing stage-resolver loop, but WITHOUT
    // any IGameplayInputBlockState blockers and WITHOUT the camera cut: this is a hint, not a
    // safety-critical input lock. It writes only MainQuestGuideState (never TutorialGuideState),
    // so the tutorial's single-writer invariant gains no second writer.
    //
    // Cancellation (Risk 8). Unlike the tutorial — whose while-loop is ended by
    // MainQuestFlowService's per-scene cts — this Singleton guide has no scene cts, so it OWNS a
    // per-RequestGuide CancellationTokenSource. Every RequestGuide/NotifyHomesteadReady cancels +
    // disposes any prior cts and creates a fresh one; Dismiss(), quest-inactive, scene-away, and
    // Dispose() cancel + dispose it; every loop await passes its token. The loops compare
    // ReferenceEquals(cts, ownCts) in their finally so a superseded (or cancelled) run can never
    // stomp a newer run's freshly-published stage.
    //
    // Scene-away vs resume (MUST-FIX 3 / MUST-FIX 1). A raw SceneManager.activeSceneChanged
    // subscription is CORRECT for scene-away CANCEL (the loading overlay covers the transition, so
    // no fail-closed dim is seen). It is NEVER used for the resume-CONSUME: that keys off the
    // Homestead scene-READY seam (HomesteadQuestEntryPoint → NotifyHomesteadReady), because raw
    // activeSceneChanged fires PRE-readiness (half-built HUD → fail-closed dim) and races the
    // SetActiveScene ordering. Scene-away clears Stage/targets but KEEPS IsResumePending; only
    // Dismiss() or a genuinely-invalid quest clears IsResumePending.
    //
    // All input this guide touches is UI Toolkit (buttons + pickable overlay strips), which routes
    // touch-safe through UITK — there is intentionally NO Mouse.current/Pointer.current world read
    // anywhere in this feature (CLIENT_RULE §10.13); do not add one.
    public sealed class MainQuestGuideController : IMainQuestGuideService, IInitializable, IDisposable
    {
        private readonly IMainQuestGuideState guideState;
        private readonly ITrackStore trackStore;
        private readonly ICmsProvider cms;
        private readonly IReadOnlyBottomTrayState tray;
        private readonly IReadOnlyFacilityEditState editState;
        private readonly IFacilityStore facilityStore;
        private readonly IReadOnlyAuctionHudState auctionHud;
        // Popup/HUD open-state facade (never HudManager/PopupManager directly, per
        // MAINQUEST_TRACKING). Drives the UnloadAllButton (창고 popup open?) and Production
        // (생산 popup open?) chain transitions.
        private readonly IReadOnlyUiViewState uiViews;
        // "모두 획득 누르면 실제로 뭔가 수확되는지" — the same derived signal the harvest-all RedDot
        // uses (placed + accrued output + fits storage headroom). Drives the HarvestAll idle-hint
        // suppression (nothing to harvest → don't nudge).
        private readonly IHarvestAllRedDotChecker harvestAllRedDot;
        // Read-only inputs for the ExpandTile affordability check (IsExpandTileCurrencyShort):
        // accountStore's live expansion count picks the next TileExpansion step, itemStore holds
        // the cost item. Display caches only — the go server/localbackend stays authoritative on
        // the actual spend; this read just decides whether the idle nudge is worth showing.
        private readonly IItemStore itemStore;
        private readonly IAccountStore accountStore;

        // Per-RequestGuide cancellation. Non-null while a guide loop is live; the loops capture
        // their own source and compare ReferenceEquals against this field to know whether they
        // still own the state (a cancel/re-request nulls or replaces it).
        private CancellationTokenSource cts;

        // The scene the current run's highlighted target lives in. When the active scene changes
        // AWAY from it the target is gone → cancel; changing TO it (the cross-scene resume, which
        // starts the Homestead chain BEFORE activeSceneChanged(→Homestead) fires) must NOT cancel.
        private string runSceneName;

        // The MainQuest No the current run is guiding. IsQuestActive requires the live MainQuest to
        // still match it, so an advance/claim to a different quest ends the guide.
        private int guideQuestNo;

        // The target facility (PlaceFacility ConditionValue1) and its CMS-derived catalog category
        // for the current run. targetBuildCategory always holds the CMS category (never the Storage
        // None sentinel, which is published to the state only) so the shared resolver's normal-buy
        // compare stays correct.
        private int targetFacilityNo;
        private EConstructCategory targetBuildCategory;

        // The CMS Production No the Production guide steers toward (its quest's ConditionValue1);
        // targetFacilityNo is that production's FacilityNo. Set per Production run.
        private int targetProductionNo;

        // Captured ONCE at Homestead chain start: the target was already Inventory (bought but not
        // placed). Held for the run so a normal-buy response landing mid-loop cannot flip the path
        // (mirror the tutorial's isReconnectPath rationale). Steering an already-bought target back
        // through the catalog would drive a DUPLICATE purchase, so the reconnect path routes
        // construct → card directly via the Storage/보관 sentinel.
        private bool isReconnectPath;

        // Raised by Dismiss() (user off-target tap). The idle auto-trigger subscribes to advance
        // its backoff; see IMainQuestGuideService.GuideDismissed. Not raised on completion or a
        // scene-away teardown — those clear Stage/targets without a user dismiss.
        public event Action GuideDismissed;

        public MainQuestGuideController(
            IMainQuestGuideState guideState,
            ITrackStore trackStore,
            ICmsProvider cms,
            IReadOnlyBottomTrayState tray,
            IReadOnlyFacilityEditState editState,
            IFacilityStore facilityStore,
            IReadOnlyAuctionHudState auctionHud,
            IReadOnlyUiViewState uiViews,
            IHarvestAllRedDotChecker harvestAllRedDot,
            IItemStore itemStore,
            IAccountStore accountStore)
        {
            this.guideState = guideState;
            this.trackStore = trackStore;
            this.cms = cms;
            this.tray = tray;
            this.editState = editState;
            this.facilityStore = facilityStore;
            this.auctionHud = auctionHud;
            this.uiViews = uiViews;
            this.harvestAllRedDot = harvestAllRedDot;
            this.itemStore = itemStore;
            this.accountStore = accountStore;
        }

        public void Initialize()
        {
            SceneManager.activeSceneChanged += OnActiveSceneChanged;
        }

        public void Dispose()
        {
            SceneManager.activeSceneChanged -= OnActiveSceneChanged;
            // Teardown backstop: cancel any in-flight loop (its finally is a no-op backstop).
            CancelRun();
        }

        // Entry point from the quest-tap handler (HudHeaderSection.OnQuestClicked), called only
        // when the quest is not reward-claimable. No-ops on no active quest / rewarded / missing
        // CMS row / GuideType None (AC-1) — the caller does not pre-filter, so the View stays a
        // thin adapter. Re-tapping restarts the guide cleanly from the beginning.
        public void RequestGuide()
        {
            // Cancel-then-recreate: a re-tap (or a still-live prior run) is restarted cleanly
            // rather than stacking loops (this Singleton has no scene cts to end a prior loop).
            CancelRun();

            MainQuest mq = trackStore.MainQuest;
            if (mq == null || mq.Rewarded)
            {
                return;
            }
            CmsMainQuestRow row = cms.GetMainQuest(mq.No);
            if (row == null)
            {
                return;
            }
            guideQuestNo = mq.No.Value;
            switch (row.GuideType)
            {
                case EMainQuestGuideType.PlaceFacility:
                    RequestPlaceFacilityGuide(row);
                    break;
                case EMainQuestGuideType.EnterAuction:
                    // Single-step: highlight the auction button until the auction HUD opens.
                    runSceneName = SceneManager.GetActiveScene().name;
                    guideState.SetStage(MainQuestGuideStage.AuctionButton);
                    cts = new CancellationTokenSource();
                    RunAuctionWaitAsync(cts).Forget();
                    break;
                case EMainQuestGuideType.HarvestAllButton:
                    // Single-step (Homestead): highlight the 모두 획득 button until the quest leaves
                    // its window (the harvest satisfies the tracking). No target payload needed.
                    if (!EnsureHomestead())
                    {
                        break;
                    }
                    StartResolverLoop(ResolveHarvestAllStage);
                    break;
                case EMainQuestGuideType.UnloadAllButton:
                    // Two-step (Homestead): 창고 button → (storage popup opens) → 모두 하역 button.
                    if (!EnsureHomestead())
                    {
                        break;
                    }
                    StartResolverLoop(ResolveUnloadAllStage);
                    break;
                case EMainQuestGuideType.Production:
                    if (!EnsureHomestead())
                    {
                        break;
                    }
                    RequestProductionGuide(row);
                    break;
                case EMainQuestGuideType.ExpandTile:
                    if (!EnsureHomestead())
                    {
                        break;
                    }
                    RequestExpandTileGuide();
                    break;
                default:
                    // EMainQuestGuideType.None (AC-1) or any future/unknown value → no guide.
                    // Reset any stale Stage/targets a just-cancelled prior run left behind —
                    // hardens against a future programmatic caller; unreachable via UI today.
                    ClearStageAndTargets();
                    break;
            }
        }

        // Idle auto-trigger entry (IMainQuestGuideService.RequestQuestSectionHint): the first
        // highlight is ALWAYS the quest section itself, not a guide target. Sets the QuestSection
        // stage synchronously (so the driver sees a live highlight the same frame) and holds it via
        // a single-step wait. The player tapping the highlighted quest section runs OnQuestClicked
        // → RequestGuide (InProgress) or reward claim (Completable); RequestGuide's CancelRun ends
        // this run and starts the real guide, so this wait never detects the tap itself. Same
        // no-op gates as RequestGuide (no active quest / rewarded / missing row / GuideType None).
        public void RequestQuestSectionHint()
        {
            CancelRun();

            MainQuest mq = trackStore.MainQuest;
            if (mq == null || mq.Rewarded)
            {
                return;
            }
            CmsMainQuestRow row = cms.GetMainQuest(mq.No);
            if (row == null || row.GuideType == EMainQuestGuideType.None)
            {
                // Ineligible → reset any stale Stage/targets a just-cancelled prior run left behind.
                ClearStageAndTargets();
                return;
            }
            guideQuestNo = mq.No.Value;
            runSceneName = SceneManager.GetActiveScene().name;
            guideState.SetStage(MainQuestGuideStage.QuestSection);
            cts = new CancellationTokenSource();
            RunQuestSectionWaitAsync(cts).Forget();
        }

        // Idle hint suppression (IMainQuestGuideService): true when the idle auto-trigger must not
        // nudge for the current live state even though the quest is otherwise eligible. Two cases,
        // both evaluated live so the hint resumes when the condition clears:
        //   • Production — the target recipe is ALREADY running on its facility (player is already
        //     producing the item).
        //   • HarvestAllButton — there is NOTHING to harvest (pressing 모두 획득 would collect
        //     nothing), reusing the harvest-all RedDot's "would this collect anything?" signal.
        public bool IsIdleHintSuppressed()
        {
            MainQuest mq = trackStore.MainQuest;
            if (mq == null)
            {
                return false;
            }
            CmsMainQuestRow row = cms.GetMainQuest(mq.No);
            if (row == null)
            {
                return false;
            }
            switch (row.GuideType)
            {
                case EMainQuestGuideType.Production:
                    return IsProductionAlreadyRunning(row);
                case EMainQuestGuideType.HarvestAllButton:
                    return !harvestAllRedDot.IsRedDotVisible.Value;
                default:
                    return false;
            }
        }

        // Production idle-hint suppression: the quest's target recipe (ConditionValue1) is already
        // running on its facility. Evaluated live against FacilityStore.
        private bool IsProductionAlreadyRunning(CmsMainQuestRow row)
        {
            int productionNo = row.ConditionValue1;
            CmsProductionRow production = cms.GetProduction(productionNo);
            if (production == null)
            {
                return false;
            }
            Facility f = FindPlacedFacility(production.FacilityNo);
            return f != null && f.ProductionNo.Value == productionNo;
        }

        // ExpandTile affordability (IMainQuestGuideService): true only when the active quest is an
        // ExpandTile guide AND the player cannot cover the NEXT expansion step's cost item. Mirrors
        // GoverPopupViewModel.Recompute's CurrencyShort (the 영토 확장 popup's display twin): the
        // next step is HomesteadExpansionCount + 1, and a step with no next row (max reached) or a
        // free step (ItemNo/ItemAmount unset — the go server's row.ItemNo.IsInvalid() || ItemAmount
        // == 0 "no consume" case) is never "short". Evaluated live so the shortfall clears the
        // instant the player earns the cost item.
        public bool IsExpandTileCurrencyShort()
        {
            MainQuest mq = trackStore.MainQuest;
            if (mq == null)
            {
                return false;
            }
            CmsMainQuestRow row = cms.GetMainQuest(mq.No);
            if (row == null || row.GuideType != EMainQuestGuideType.ExpandTile)
            {
                return false;
            }
            int next = accountStore.HomesteadExpansionCount + 1;
            if (!cms.ContainsTileExpansion(next))
            {
                // No next step — already fully expanded, so there is nothing to nudge toward.
                return false;
            }
            CmsTileExpansionRow step = cms.GetTileExpansion(next);
            if (step.ItemNo == 0 || step.ItemAmount <= 0)
            {
                // Free step — the go server/localbackend skips the consume, so it is never short.
                return false;
            }
            return itemStore.GetItemAmount(new ItemNo(step.ItemNo)) < step.ItemAmount;
        }

        // User-facing off-target dismiss (a pointer-down outside the highlighted target, wired
        // from the overlay's DismissRequested). Ends the guide with no other side effect. This is
        // the ONLY caller allowed to clear IsResumePending — a scene-away teardown must KEEP it so
        // the Ocean/Port→Homestead resume survives the scene load.
        public void Dismiss()
        {
            // Cancel first so any in-flight loop's finally sees cts == null and skips its own
            // clear (no double-work); then clear everything, IsResumePending included.
            CancelRun();
            ClearStageAndTargets();
            guideState.SetResumePending(false);
            // Notify the idle auto-trigger AFTER state is cleared, so its backoff advances only on
            // a genuine user dismiss (Stage is already None here).
            GuideDismissed?.Invoke();
        }

        // The player tapped the highlighted TERMINAL button (모두 획득 / 전량 하역 / 동료 배치 탭 /
        // 영토 확장), reported by the overlay. The guided action was taken → end the run now. Unlike
        // Dismiss this is a COMPLETION, not a give-up: it does NOT raise GuideDismissed (the idle
        // backoff must not treat engagement as a dismiss) and does NOT touch IsResumePending (no
        // terminal-tap stage arms a resume). No-op when no run is live.
        public void NotifyStepButtonTapped()
        {
            if (cts == null)
            {
                return;
            }
            CancelRun();
            ClearStageAndTargets();
        }

        // Cross-scene resume consume seam (Step f), called by HomesteadQuestEntryPoint right after
        // the scene-readiness gate resolves (Homestead scene-READY). Non-lossy (MUST-FIX 1): the
        // seam INVOCATION itself is the "Homestead ready" fact, so it never re-reads
        // GetActiveScene() (this runs as a continuation of the readiness gate that only LATER calls
        // SetActiveScene, so a scene re-read could still see the OLD Ocean/Port scene and
        // mis-route).
        public void NotifyHomesteadReady()
        {
            if (!guideState.IsResumePending.Value)
            {
                return;
            }
            MainQuest mq = trackStore.MainQuest;
            CmsMainQuestRow row = mq != null && !mq.Rewarded ? cms.GetMainQuest(mq.No) : null;
            if (row == null || row.GuideType != EMainQuestGuideType.PlaceFacility)
            {
                // Pending but the quest is genuinely invalid (inactive / rewarded / no longer
                // PlaceFacility) → drop the resume without resuming. There is NO "otherwise clear"
                // branch, so a transient miss can never lose a valid resume.
                guideState.SetResumePending(false);
                return;
            }
            // Valid PlaceFacility resume: consume the flag and start the Homestead chain at
            // ConstructButton (cancel-then-recreate cts like RequestGuide).
            guideQuestNo = mq.No.Value;
            guideState.SetResumePending(false);
            CancelRun();
            DeriveTargets(row);
            StartHomesteadChain();
        }

        private void RequestPlaceFacilityGuide(CmsMainQuestRow row)
        {
            DeriveTargets(row);
            string activeScene = SceneManager.GetActiveScene().name;
            if (activeScene == SceneNames.Homestead)
            {
                StartHomesteadChain();
            }
            else if (activeScene == SceneNames.Ocean || activeScene == SceneNames.Port)
            {
                // Single-stage HomesteadButton display + arm the cross-scene resume. The catalog
                // chain resumes in Homestead via NotifyHomesteadReady (Step f); here we only point
                // the player back home. The tap → LoadHomestead transition is handled as a
                // scene-away CANCEL (OnActiveSceneChanged), which KEEPS IsResumePending.
                runSceneName = activeScene;
                guideState.SetTargetFacilityNo(targetFacilityNo);
                guideState.SetTargetBuildCategory(targetBuildCategory);
                guideState.SetStage(MainQuestGuideStage.HomesteadButton);
                guideState.SetResumePending(true);
                cts = new CancellationTokenSource();
                RunHomesteadButtonWaitAsync(cts).Forget();
            }
            else
            {
                // Any other active scene (Login/Bootstrap) has no HUD quest surface → clear any
                // stale stage a just-cancelled prior run left behind (symmetry with the default
                // branch).
                ClearStageAndTargets();
            }
        }

        // Production guide: ConditionValue1 is the CMS Production No; the facility to steer
        // toward is that production's FacilityNo. Publishes both targets before the loop so the
        // overlay can resolve the facility world-rect / produce-btn-{No} name the instant a stage
        // lands.
        private void RequestProductionGuide(CmsMainQuestRow row)
        {
            int productionNo = row.ConditionValue1;
            CmsProductionRow production = cms.GetProduction(productionNo);
            if (production == null)
            {
                Debug.LogError(
                    $"[MainQuestGuideController] CMS Production row {productionNo} not found — "
                    + "production guide skipped.");
                // Clear any stale stage a just-cancelled prior run left behind (symmetry with the
                // RequestGuide default branch).
                ClearStageAndTargets();
                return;
            }
            targetProductionNo = productionNo;
            targetFacilityNo = production.FacilityNo;
            guideState.SetTargetFacilityNo(targetFacilityNo);
            guideState.SetTargetProductionNo(targetProductionNo);
            StartResolverLoop(ResolveProductionStage);
        }

        // The HarvestAll / UnloadAll / Production guide types are Homestead-only (their target
        // surfaces — 모두 획득 / 창고 / production popup — exist only in Homestead). The quest chrome
        // is tappable in Ocean/Port too, so guard here: outside Homestead, no-op and clear any
        // stale stage a just-cancelled prior run left behind, rather than starting a loop that
        // would fail-closed to a full-screen dim over a hidden target. Unlike PlaceFacility these
        // are NOT designed to route home + resume across a scene load (per the guide spec); the
        // player simply re-taps the quest once in Homestead.
        private bool EnsureHomestead()
        {
            if (SceneManager.GetActiveScene().name == SceneNames.Homestead)
            {
                return true;
            }
            ClearStageAndTargets();
            return false;
        }

        // Common entry for the resolver-driven guide types: stamp the run scene (so a scene-away
        // cancels the run), create the cts, and start the generic loop.
        private void StartResolverLoop(Func<MainQuestGuideStage> resolve)
        {
            runSceneName = SceneManager.GetActiveScene().name;
            cts = new CancellationTokenSource();
            RunResolverLoopAsync(resolve, cts).Forget();
        }

        private MainQuestGuideStage ResolveHarvestAllStage()
        {
            return MainQuestGuideStage.HarvestAllButton;
        }

        private MainQuestGuideStage ResolveUnloadAllStage()
        {
            // 창고 popup closed → point at the 창고 button; open → point at 모두 하역.
            return uiViews.IsOpen(EUiView.Storage)
                ? MainQuestGuideStage.UnloadAllButton
                : MainQuestGuideStage.StorageButton;
        }

        // Live-state → Production guide stage (self-healing; mirrors
        // Mq2GuidedProducePresentationStep.ResolveStage minus blockers). Steers facility (world) →
        // 생산 button → 동료 배치 category, ending once the target recipe is running AND a crew is
        // assigned. Per the guide spec it stops at the crew CATEGORY — it never points at a
        // specific crew.
        private MainQuestGuideStage ResolveProductionStage()
        {
            Facility f = FindPlacedFacility(targetFacilityNo);
            bool popupOpen = uiViews.IsOpen(EUiView.ProductionPopup);
            if (!popupOpen)
            {
                // Popup closed. No placed facility → nothing to point at. Otherwise, until the
                // goal (target recipe running + crew assigned) is met, send the player to tap the
                // facility to (re)open its popup — covering both the "not producing" first tap and
                // the "producing but still needs crew" re-entry.
                if (f == null)
                {
                    return MainQuestGuideStage.None;
                }
                bool goalMet = f.ProductionNo.Value == targetProductionNo
                    && f.AssignedCrewNo.Value != 0;
                return goalMet ? MainQuestGuideStage.None : MainQuestGuideStage.ProductionFacility;
            }
            // Popup open.
            if (f == null)
            {
                return MainQuestGuideStage.None;
            }
            if (f.ProductionNo.Value != targetProductionNo)
            {
                // No recipe selected, or a different one running — steer to the target 생산 button.
                return MainQuestGuideStage.ProduceButton;
            }
            // Target recipe running: guide to the 동료 배치 category only while no crew is assigned;
            // once assigned there is nothing left to guide.
            return f.AssignedCrewNo.Value == 0
                ? MainQuestGuideStage.CrewCategory
                : MainQuestGuideStage.None;
        }

        // ExpandTile guide: only runs when a 총독부(Gover-type) facility is placed. Publishes its
        // No as the world-highlight target and starts the resolver loop. No CMS ConditionValue1 is
        // used — the 총독부 is identified by facility TYPE (EFacilityType.Gover), the same self-gate
        // GoverPopupFactory uses.
        private void RequestExpandTileGuide()
        {
            Facility gover = FindGoverFacility();
            if (gover == null)
            {
                // Spec: only operate when a Gover facility is placed. None placed → clear any stale
                // stage a just-cancelled prior run left behind and no-op.
                ClearStageAndTargets();
                return;
            }
            targetFacilityNo = gover.No.Value;
            guideState.SetTargetFacilityNo(targetFacilityNo);
            StartResolverLoop(ResolveExpandTileStage);
        }

        // Live-state → ExpandTile guide stage. 총독부 popup closed → highlight the 총독부 facility
        // (world) so the player opens it; open → highlight the 영토 확장 button. Returns None (→ the
        // loop ends) if the Gover facility is gone.
        private MainQuestGuideStage ResolveExpandTileStage()
        {
            if (FindGoverFacility() == null)
            {
                return MainQuestGuideStage.None;
            }
            return uiViews.IsOpen(EUiView.Gover)
                ? MainQuestGuideStage.ExpandTileButton
                : MainQuestGuideStage.GoverFacility;
        }

        // The first placed 총독부 facility (CMS FacilityType == Gover). Mirrors
        // GoverPopupFactory.IsGoverFacility — the popup opens only for this type. Null when none
        // placed.
        private Facility FindGoverFacility()
        {
            foreach (Facility f in facilityStore.Facilities)
            {
                if (f.State < EFacilityState.Placed)
                {
                    continue;
                }
                CmsFacilityRow row = cms.GetFacility(f.No);
                if (row != null && row.FacilityType == EFacilityType.Gover)
                {
                    return f;
                }
            }
            return null;
        }

        // The first placed facility whose CMS No == the target (mirror
        // Mq2GuidedProducePresentationStep.FindTargetFacility). Null until placed.
        private Facility FindPlacedFacility(int facilityNo)
        {
            foreach (Facility f in facilityStore.Facilities)
            {
                if (f.No.Value == facilityNo && f.State >= EFacilityState.Placed)
                {
                    return f;
                }
            }
            return null;
        }

        // Derive the target facility + its catalog category from the quest row (mirror
        // MqPlaceFacilityPresentationStep.RunAsync). ConditionValue1 of a PlaceFacility quest is
        // the target FacilityNo. The facility == null fallback to PrimarySite is MANDATORY: a
        // missing row must still run the guide with the legacy default catalog tab (not None,
        // which would mis-route to the Storage sentinel tab).
        private void DeriveTargets(CmsMainQuestRow row)
        {
            int targetNo = row.ConditionValue1;
            CmsFacilityRow facility = cms.GetFacility(targetNo);
            if (facility == null)
            {
                Debug.LogError(
                    $"[MainQuestGuideController] CMS Facility row {targetNo} not found — falling "
                    + "back to PrimarySite build category.");
            }
            targetFacilityNo = targetNo;
            targetBuildCategory = facility != null
                ? facility.ConstructCategory
                : EConstructCategory.PrimarySite;
        }

        private void StartHomesteadChain()
        {
            // The Homestead catalog chain only ever runs in HomesteadScene — set explicitly (not
            // via GetActiveScene) because on the resume path NotifyHomesteadReady runs while the
            // active scene may still read as Ocean/Port (SetActiveScene has not run yet).
            runSceneName = SceneNames.Homestead;
            // Publish the target facility BEFORE the first stage so the overlay can resolve the
            // bottom-tray-card-{No} element name the instant FacilityCard lands.
            guideState.SetTargetFacilityNo(targetFacilityNo);
            // Capture the reconnect flag ONCE here and hold it for the run (see field comment).
            isReconnectPath = FindInventoryTarget() != null;
            // None = the Storage/보관 sentinel the overlay maps to "bottom-tray-tab-storage"
            // (auto-selected on the reconnect path); the CMS-derived catalog tab on normal buy.
            guideState.SetTargetBuildCategory(isReconnectPath
                ? EConstructCategory.None
                : targetBuildCategory);
            cts = new CancellationTokenSource();
            RunHomesteadChainAsync(cts).Forget();
        }

        // Homestead catalog chain (mirror MqPlaceFacilityPresentationStep.RunGuideLoopAsync, minus
        // blockers/camera). Each iteration derives the stage from live App State via the SHARED
        // resolver, publishes it, then waits until the resolved stage changes, the quest leaves the
        // guidable window, or the FacilityCard terminal opens the edit preview.
        private async UniTaskVoid RunHomesteadChainAsync(CancellationTokenSource ownCts)
        {
            CancellationToken token = ownCts.Token;
            try
            {
                while (true)
                {
                    token.ThrowIfCancellationRequested();
                    // Terminal (ii): quest left the guidable window (claimed / advanced / aborted).
                    if (!IsQuestActive())
                    {
                        break;
                    }
                    // Terminal (i): the facility-edit preview opened on the target — the FacilityCard
                    // was tapped. The guide MUST end AT/BEFORE the edit preview; it NEVER highlights
                    // the facility-edit action bar (AC-9). The purchase/edit flow proceeds unguided.
                    if (IsEditingTarget())
                    {
                        break;
                    }
                    MainQuestGuideStage stage = ResolveStage();
                    guideState.SetStage(stage);

                    MainQuestGuideStage current = stage;
                    await UniTask.WaitUntil(
                        () => ResolveStage() != current || !IsQuestActive() || IsEditingTarget(),
                        cancellationToken: token);
                }
            }
            catch (OperationCanceledException)
            {
                // Clean cancel (Dismiss / scene-away / re-request / Dispose). The canceller already
                // set the correct terminal state (or intentionally kept IsResumePending); the
                // ownership guard below also skips because cts no longer == ownCts.
            }
            finally
            {
                CompleteRun(ownCts, clearResumePending: false);
            }
        }

        // Generic resolver-driven hint loop (HarvestAll / UnloadAll / Production). Each iteration
        // re-derives the stage from live App State, publishes it, and waits until the resolved
        // stage changes, the quest leaves its window, or the run is cancelled. A resolved None
        // means the guide has nothing left to show (goal met / no target) → end the hint. Unlike
        // RunHomesteadChainAsync there is no IsEditingTarget terminal — these chains have no
        // facility-edit step.
        private async UniTaskVoid RunResolverLoopAsync(
            Func<MainQuestGuideStage> resolve, CancellationTokenSource ownCts)
        {
            CancellationToken token = ownCts.Token;
            try
            {
                while (true)
                {
                    token.ThrowIfCancellationRequested();
                    if (!IsQuestActive())
                    {
                        break;
                    }
                    MainQuestGuideStage stage = resolve();
                    if (stage == MainQuestGuideStage.None)
                    {
                        break;
                    }
                    guideState.SetStage(stage);

                    MainQuestGuideStage current = stage;
                    await UniTask.WaitUntil(
                        () => resolve() != current || !IsQuestActive(),
                        cancellationToken: token);
                }
            }
            catch (OperationCanceledException)
            {
            }
            finally
            {
                CompleteRun(ownCts, clearResumePending: false);
            }
        }

        // Ocean/Port single-stage HomesteadButton display. Holds the highlight until the quest
        // leaves the guidable window (genuinely invalid → the resume is moot, so IsResumePending
        // is cleared too) or the run is cancelled. The tap → LoadHomestead scene change is NOT
        // handled here — it is a scene-away CANCEL (OnActiveSceneChanged), which KEEPS
        // IsResumePending so NotifyHomesteadReady resumes the chain.
        private async UniTaskVoid RunHomesteadButtonWaitAsync(CancellationTokenSource ownCts)
        {
            CancellationToken token = ownCts.Token;
            try
            {
                await UniTask.WaitUntil(() => !IsQuestActive(), cancellationToken: token);
            }
            catch (OperationCanceledException)
            {
            }
            finally
            {
                CompleteRun(ownCts, clearResumePending: true);
            }
        }

        // EnterAuction single-step. Ends the guide the instant the auction HUD opens (IsActive →
        // true); without this terminal the guide would hold AuctionButton and fail-closed dim OVER
        // the opened auction HUD (AC-11). Also ends if the quest leaves the window or on cancel.
        private async UniTaskVoid RunAuctionWaitAsync(CancellationTokenSource ownCts)
        {
            CancellationToken token = ownCts.Token;
            try
            {
                await UniTask.WaitUntil(
                    () => auctionHud.IsActive.Value || !IsQuestActive(),
                    cancellationToken: token);
            }
            catch (OperationCanceledException)
            {
            }
            finally
            {
                CompleteRun(ownCts, clearResumePending: false);
            }
        }

        // Quest-section hint single-step (the idle auto-trigger's first stage). Holds the highlight
        // on the quest section until the quest leaves the guidable window or the run is cancelled.
        // A user tap on the highlight enters RequestGuide/claim via OnQuestClicked; RequestGuide's
        // CancelRun supersedes this run, so there is no tap terminal to detect here. clearResumePending
        // is false — this hint never arms a cross-scene resume (only the HomesteadButton stage does).
        private async UniTaskVoid RunQuestSectionWaitAsync(CancellationTokenSource ownCts)
        {
            CancellationToken token = ownCts.Token;
            try
            {
                await UniTask.WaitUntil(() => !IsQuestActive(), cancellationToken: token);
            }
            catch (OperationCanceledException)
            {
            }
            finally
            {
                CompleteRun(ownCts, clearResumePending: false);
            }
        }

        // Idempotent terminal cleanup, but ONLY if THIS run still owns the live cts. A Dismiss /
        // scene-away / fresh RequestGuide replaces (or nulls) cts before a stale finally runs, so
        // clearing here can never stomp a newer run's freshly-published stage (mirror the
        // tutorial's OwnsCurrentStage discipline, within the guide's own state). On a natural
        // terminal (a loop break) cts still == ownCts, so the stage/targets are cleared here.
        private void CompleteRun(CancellationTokenSource ownCts, bool clearResumePending)
        {
            if (!ReferenceEquals(cts, ownCts))
            {
                return;
            }
            if (guideState.Stage.Value != MainQuestGuideStage.None)
            {
                ClearStageAndTargets();
            }
            if (clearResumePending)
            {
                // The Ocean/Port wait ended on a genuinely-invalid quest (a cancel would have
                // skipped via the guard above), so the pending resume is moot — this is a
                // "genuinely-invalid quest" clear, not a user Dismiss.
                guideState.SetResumePending(false);
            }
            ownCts.Dispose();
            cts = null;
        }

        private void OnActiveSceneChanged(Scene previous, Scene next)
        {
            // No active run → nothing to cancel.
            if (cts == null)
            {
                return;
            }
            // The active run belongs to the scene we just ENTERED (the resume starts the Homestead
            // chain — runSceneName = HomesteadScene — and this may fire for that same transition).
            // Entering the run's own scene must NOT cancel it; only LEAVING it does.
            if (next.name == runSceneName)
            {
                return;
            }
            // Left the run's scene: cancel + clear Stage/targets, but KEEP IsResumePending so the
            // Ocean/Port→Homestead resume survives the scene load (only Dismiss() or a
            // genuinely-invalid quest clears IsResumePending).
            CancelRun();
            ClearStageAndTargets();
        }

        // Live-state → guide stage, via the shared resolver. Only the three catalog stages are
        // produced here; the FacilityCard terminal (IsEditingTarget) and quest-inactive exits are
        // handled in the loop, so the guide never advances past the card.
        private MainQuestGuideStage ResolveStage()
        {
            bool buildTrayOpen = tray.IsOpen.Value && tray.Mode.Value == BottomTrayMode.Build;
            switch (PlaceFacilityGuideStageResolver.Resolve(
                buildTrayOpen,
                tray.SelectedBuildCategory.Value,
                targetBuildCategory,
                isReconnectPath))
            {
                case PlaceFacilityGuideStageResolver.Step.FacilityCard:
                    return MainQuestGuideStage.FacilityCard;
                case PlaceFacilityGuideStageResolver.Step.CategoryTab:
                    return MainQuestGuideStage.CategoryTab;
                default:
                    return MainQuestGuideStage.ConstructButton;
            }
        }

        // The guided quest is still in its guidable window: not rewarded, still the quest we
        // started guiding, and Ready or InProgress (mirror MqPlaceFacilityPresentationStep).
        private bool IsQuestActive()
        {
            MainQuest mq = trackStore.MainQuest;
            return mq is { Rewarded: false }
                && mq.No.Value == guideQuestNo
                && (mq.State == EQuestState.Ready || mq.State == EQuestState.InProgress);
        }

        // True when edit mode is on AND the edited facility is the target (the FacilityCard tap
        // terminal). Mirrors MqPlaceFacilityPresentationStep.IsEditingTarget, incl. the
        // pending-purchase sentinel case.
        private bool IsEditingTarget()
        {
            if (!editState.IsEditing.Value)
            {
                return false;
            }
            FacilityId editingId = editState.EditingFacilityId.Value;
            // Normal-buy deferred purchase: the card click opens edit mode on a pending-purchase
            // PREVIEW keyed by the reserved sentinel id — the facility is not bought yet, so it is
            // absent from FacilityStore and cannot be matched by FacilityNo below. The guide only
            // ever surfaces the target's card, so a sentinel-keyed edit IS the target edit.
            if (editingId.Equals(FacilityEditController.PendingPurchaseSentinelId))
            {
                return true;
            }
            // Reconnect path: an already-bought Inventory facility (a real store row) placed via
            // the 보관 tab IS in the Store and matches by FacilityNo.
            foreach (Facility f in facilityStore.Facilities)
            {
                if (f.Id.Equals(editingId))
                {
                    return f.No.Value == targetFacilityNo;
                }
            }
            return false;
        }

        // The bought-but-unplaced target (server-persisted Inventory state). Non-null when the
        // guide must route straight to the card via the Storage/보관 reconnect path instead of the
        // catalog tab (mirror MqPlaceFacilityPresentationStep.FindInventoryTarget).
        private Facility FindInventoryTarget()
        {
            foreach (Facility f in facilityStore.Facilities)
            {
                if (f.No.Value == targetFacilityNo && f.State == EFacilityState.Inventory)
                {
                    return f;
                }
            }
            return null;
        }

        private void ClearStageAndTargets()
        {
            guideState.SetStage(MainQuestGuideStage.None);
            guideState.SetTargetFacilityNo(0);
            guideState.SetTargetBuildCategory(EConstructCategory.None);
            guideState.SetTargetProductionNo(0);
        }

        private void CancelRun()
        {
            if (cts == null)
            {
                return;
            }
            // Cancel then dispose; null the field so any in-flight loop's finally (which compares
            // ReferenceEquals(cts, ownCts)) skips its terminal clear — the caller that cancelled
            // owns the resulting state (Dismiss clears everything; scene-away keeps IsResumePending).
            cts.Cancel();
            cts.Dispose();
            cts = null;
        }
    }
}
