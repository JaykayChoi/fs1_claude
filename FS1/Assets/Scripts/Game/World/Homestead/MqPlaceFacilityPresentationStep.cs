using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Game.Camera;
using FS1.Game.World.Coords;
using FS1.Models;
using FS1.Models.Application;
using FS1.Models.Application.Presentation;
using FS1.Network;
using UnityEngine;
using VContainer.Unity;

namespace FS1.Game.World.Homestead
{
    // Per-quest parameter for the shared guided-build step (DI_GUIDE Rule 1: VContainer
    // cannot resolve a primitive int ctor arg, so the quest No is wrapped here and supplied
    // per registration via WithParameter). Currently only the MQ1 farm-build instance is
    // registered; other PlaceFacility quests (e.g. storage) are guided by the data-driven
    // MainQuestGuide system (CMS GuideType), not by a hardcoded instance here.
    public sealed class GuidedBuildQuest
    {
        public int QuestNo { get; }

        public GuidedBuildQuest(int questNo)
        {
            QuestNo = questNo;
        }
    }

    // Shared guided-build tutorial step (CLIENT_RULE §13 — THE reference implementation for
    // guided click-chains; the PlaceFacility-tutorial shape). Parameterized per quest via the
    // injected GuidedBuildQuest, it currently serves the MQ1 farm build (facility 101); storage
    // and other PlaceFacility quests are guided by the data-driven MainQuestGuide system
    // (CMS GuideType), not this hardcoded step. Fired on
    // AfterStartDialogue — both when the quest's start dialogue closes AND on Homestead re-entry
    // while the quest is InProgress (the resume path) — and funnels the player through their
    // build and its reward:
    //   ① construct button → ② category tab → ③ facility card → ④ facility-edit 확인
    //   → ⑤ bottom-tray close → ⑥ quest section click (claim reward).
    //
    // Two paths depending on reconnect state (captured once at loop start):
    //   • Normal buy  (facility not yet in store at guide start): ① → ② → ③ → ④ → ⑤ → ⑥
    //   • Reconnect   (facility already Inventory at guide start): ② is SKIPPED entirely.
    //     BottomTraySection.ApplyDefaultSelection auto-selects the 보관 (Storage) tab
    //     synchronously whenever an Inventory facility exists, so the category step is
    //     already satisfied when the tray opens. ResolveStage goes ConstructButton →
    //     FacilityCard directly (③ → ④ → ⑤ → ⑥).
    //
    // Per-quest variance lives entirely in two injected/derived values — never in branches:
    //   • questNo (from GuidedBuildQuest) gates CanRun/IsQuestActive and builds blockerKey
    //     ("MainQuest{N}GuidedBuild"), so each instance owns an independent blocker key set.
    //   • The normal-buy build-category tab is CMS-derived per target facility
    //     (cms.GetFacility(targetNo).ConstructCategory: farm 101 → PrimarySite), resolved in
    //     RunAsync and passed INTO the loop — never hardcoded.
    //
    // Single-active-quest invariant (why sharing one TutorialGuideState across guide writers
    // is safe): at most ONE MainQuest is active at a time (trackStore.MainQuest is a single
    // current quest; IsQuestActive gates this instance on its own questNo). Only the MQ1 farm
    // instance is registered here; storage and the other PlaceFacility quests run through the
    // data-driven MainQuestGuide system. This instance passes CanRun/IsQuestActive and runs a
    // loop only while MQ1 is the active quest; otherwise its isRunning stays false and it never
    // writes the shared TutorialGuideState. The OwnsCurrentStage() guard in ReleaseGuide further
    // ensures this instance's teardown never stomps a stage owned by another guide writer.
    //
    // Adding a NEW PlaceFacility tutorial: prefer the data-driven MainQuestGuide system (CMS
    // GuideType=PlaceFacility), as storage does — do NOT copy this file. This hardcoded step
    // remains only for the MQ1 farm build; its per-quest variance is the injected
    // GuidedBuildQuest + the CMS-derived category only.
    //
    // Design: a SELF-HEALING stage-resolver loop. Each iteration re-derives the current
    // stage from live App State (ResolveStage), applies that stage's input-blocker profile,
    // publishes the stage to TutorialGuideState (the persistent overlay renders mask +
    // highlight from it), then waits until the resolved stage changes. Deriving from live
    // state — instead of advancing a step counter — means any unexpected transition (an
    // edit-mode bail, a cancel that slipped through, state restored by a shortcut) simply
    // re-resolves to the right stage instead of desyncing the guide.
    //
    // Designing a new chain: every stage needs an AWAITABLE App State exit signal (here:
    // BottomTrayState.IsOpen/Mode/SelectedBuildCategory, FacilityEditState.IsEditing,
    // IFacilityStore facility states, ITrackStore quest state). If a click has no App State
    // signal yet, promote one through the View → VM → Service chain (the
    // SelectedBuildCategory precedent) — a step must never read Views.
    //
    // Termination: quest left the guidable window (happy path — the ⑥ claim advances the
    // quest, so IsQuestActive turns false; abort path — accept failed and the dialogue
    // re-opened), or ct (scene exit via MainQuestFlowService's per-scene cts). The finally
    // releases the blocker key and clears the stage on EVERY path; Dispose repeats the same
    // idempotent cleanup as the scene-teardown backstop (cinematic-runner precedent).
    //
    // Progress is quest state itself (Ready/InProgress, not Rewarded) — no tutorial-seen
    // flag exists anywhere, per §13.
    public sealed class MqPlaceFacilityPresentationStep
        : IQuestPresentationStep, IInitializable, IDisposable
    {
        private readonly IQuestPresentationPipeline pipeline;
        private readonly ITutorialGuideState guideState;
        private readonly IGameplayInputBlockState input;
        private readonly IReadOnlyBottomTrayState tray;
        private readonly IReadOnlyFacilityEditState editState;
        private readonly IFacilityEditService editService;
        private readonly IFacilityStore facilityStore;
        private readonly ITrackStore trackStore;
        private readonly ICmsProvider cms;
        private readonly CameraFollow cameraFollow;
        private readonly IOwnedAreaService ownedArea;
        private readonly IGridCoordinateService grid;
        // Read-only friend-visit state (project-scoped). Gates CanRun off while visiting.
        private readonly IReadOnlyFriendVisitState friendVisitState;

        // The quest this instance guides (currently only MQ1 FleetArrival farm-build; later
        // PlaceFacility quests are guided by the data-driven MainQuestGuide system via CMS GuideType).
        // Injected per registration; the gate (CanRun / IsQuestActive) compares against it.
        private readonly int questNo;

        // Per-quest blocker key, built from the injected quest No so each PlaceFacility tutorial
        // instance owns an independent multi-key set (coexists with the "Dialogue" /
        // "BottomTray" / "BuildPlacement" keys the underlying flows set on their own). N=1
        // reproduces the original "MainQuest1GuidedBuild" byte-for-byte (MQ1 regression guard).
        private readonly string blockerKey;

        // Double-fire absorber: onClosed and the resume path can both fire AfterStartDialogue
        // for the same scene-life; the second RunAsync no-ops while a loop is live.
        private bool isRunning;

        // True when the target 밭 was already in Inventory at the moment RunGuideLoopAsync
        // started (reconnect after buy but before placement). Captured once at loop entry and
        // held for the loop's lifetime so ResolveStage stays on the 보관 path even after the
        // user opens the tray (FindInventoryTarget would otherwise flip the path mid-loop on
        // the normal buy path the moment the buy response arrives).
        private bool isReconnectPath;

        // CMS-resolved target (the quest's PlaceFacility condition = the FacilityNo). Set per
        // run; never hardcoded so a CMS retune of the quest target keeps the guide correct.
        private int targetFacilityNo;

        // Normal-buy build-category tab for THIS run (CMS-derived in RunAsync; the diagnostic
        // passes it explicitly so the loop never needs CMS). Reconnect path overrides to None.
        private EConstructCategory targetBuildCategory;

#if UNITY_EDITOR
        // Passive diagnostic seams (never alter behavior): StartedCount = a guide loop began;
        // CompletedCount = it ended with the target actually placed (success, not abort).
        public static int StartedCount;
        public static int CompletedCount;
#endif

        public MqPlaceFacilityPresentationStep(
            IQuestPresentationPipeline pipeline,
            ITutorialGuideState guideState,
            IGameplayInputBlockState input,
            IReadOnlyBottomTrayState tray,
            IReadOnlyFacilityEditState editState,
            IFacilityEditService editService,
            IFacilityStore facilityStore,
            ITrackStore trackStore,
            ICmsProvider cms,
            CameraFollow cameraFollow,
            IOwnedAreaService ownedArea,
            IGridCoordinateService grid,
            IReadOnlyFriendVisitState friendVisitState,
            GuidedBuildQuest quest)
        {
            this.pipeline = pipeline;
            this.guideState = guideState;
            this.input = input;
            this.tray = tray;
            this.editState = editState;
            this.editService = editService;
            this.facilityStore = facilityStore;
            this.trackStore = trackStore;
            this.cms = cms;
            this.cameraFollow = cameraFollow;
            this.ownedArea = ownedArea;
            this.grid = grid;
            this.friendVisitState = friendVisitState;
            this.questNo = quest.QuestNo;
            this.blockerKey = $"MainQuest{quest.QuestNo}GuidedBuild";
        }

        public int Priority => 100;

        public void Initialize()
        {
            pipeline.Register(this);
        }

        public void Dispose()
        {
            pipeline.Unregister(this);
            // Scene-teardown backstop: the in-flight loop is cancelled by the service cts
            // (OnHomesteadSceneExited) whose OCE runs the loop's own finally — but teardown
            // order is not guaranteed, so repeat the idempotent cleanup here too.
            ReleaseGuide();
        }

        // Quest-state-only gate (deliberately CMS-free so the editor diagnostic can exercise
        // the matrix without CMS loaded): Ready is accepted because on the dialogue-close
        // fire the accept roundtrip is still in flight. The "밭 already placed" no-op is
        // handled by RunGuideLoopAsync's terminal check, not here — same outcome, one source.
        public bool CanRun(QuestPresentationRequest request)
        {
            // VISITOR READ-ONLY: never run an own-player main-quest tutorial in a friend's homestead.
            if (friendVisitState != null && friendVisitState.IsVisiting)
            {
                return false;
            }
            return request.Trigger == QuestPresentationTrigger.AfterStartDialogue
                && request.SceneKey == SceneKey.Homestead
                && request.QuestNo.Value == questNo
                && !isRunning
                && IsQuestActive();
        }

        public async UniTask RunAsync(QuestPresentationRequest request, CancellationToken ct)
        {
            CmsMainQuestRow row = cms.GetMainQuest(request.QuestNo);
            if (row == null)
            {
                Debug.LogError(
                    $"[MqPlaceFacilityPresentationStep] CMS MainQuest row {request.QuestNo.Value} "
                    + "not found — guided build skipped.");
                return;
            }
            // ConditionValue1 of a PlaceFacility quest is the target FacilityNo.
            int targetNo = row.ConditionValue1;
            CmsFacilityRow facility = cms.GetFacility(targetNo);
            // Build-category tab to highlight on the normal-buy path, derived per-facility
            // (farm 101 → PrimarySite, 창고 30 → Infra). Data-driven so each PlaceFacility quest
            // highlights its own catalog tab. None is reserved for the reconnect (보관/sentinel)
            // path and is decided inside the loop, not here. The facility == null fallback to
            // PrimarySite is MANDATORY: a missing row must still reproduce the legacy MQ1 default
            // (not None, which would mis-route to the sentinel tab) — so the guide runs safely.
            if (facility == null)
            {
                Debug.LogError(
                    $"[MqPlaceFacilityPresentationStep] CMS Facility row {targetNo} not found — "
                    + "falling back to PrimarySite build category.");
            }
            EConstructCategory targetCategory = facility != null
                ? facility.ConstructCategory
                : EConstructCategory.PrimarySite;
            await RunGuideLoopAsync(targetNo, targetCategory, ct);
        }

        // Public seam for the editor diagnostic: the cms row lookups above are the ONLY
        // ICmsProvider touch, so tests drive the full loop with fake stores and cms: null —
        // the resolved build category is passed IN (as targetNo already is), never read here.
        public async UniTask RunGuideLoopAsync(
            int targetNo, EConstructCategory targetCategory, CancellationToken ct)
        {
            if (isRunning)
            {
                return;
            }
            isRunning = true;
#if UNITY_EDITOR
            StartedCount++;
#endif
            try
            {
                targetFacilityNo = targetNo;
                targetBuildCategory = targetCategory;
                // Capture reconnect flag BEFORE publishing state so ResolveStage and the
                // overlay both see a consistent path for the entire run.
                isReconnectPath = FindInventoryTarget() != null;
                // Target facility published BEFORE the first stage so the overlay can already
                // resolve the stage-③ card name when the stage value lands.
                guideState.SetTargetFacilityNo(targetNo);
                // Target category for the overlay's BuildCategoryTab highlight.
                // None = Storage sentinel (보관) on reconnect; the CMS-derived catalog tab
                // (per target facility) on normal buy.
                guideState.SetTargetBuildCategory(isReconnectPath
                    ? EConstructCategory.None           // Storage tab (overlay maps None → "bottom-tray-tab-storage")
                    : targetBuildCategory);             // CMS-derived catalog tab = normal buy

                // Cut the camera to the SETTLEMENT-CENTER framing ONCE at guide start (the
                // view a fresh Homestead load shows — user-confirmed as the desired guide
                // camera). On the dialogue-close path the MQ1 cinematic left the camera parked
                // on the dock; centering the owned area both restores the expected view and
                // puts the stage-④ facility spawn (camera-center cell) in open settlement
                // ground instead of the blocked sea side. Plain SnapTo (pan latch) on purpose:
                // the camera must STAY here after the guide ends — auto-follow gliding off to
                // the player the moment the reward lands reads as a glitch (user feedback).
                BoundsInt owned = ownedArea.CurrentBounds;
                var ownedCenterCell = new Vector3Int(
                    owned.xMin + owned.size.x / 2, owned.yMin + owned.size.y / 2, 0);
                cameraFollow.SnapTo(grid.CellToCenterWorld(ownedCenterCell));

                while (true)
                {
                    ct.ThrowIfCancellationRequested();
                    // The guide ends when MQ1 leaves the guidable window — for the HAPPY path
                    // that is the ⑥ reward claim (quest advances to No.2, so the MQ1 check
                    // below fails); for the abort path, the accept-failure dialogue re-open.
                    // Success vs abort is judged AFTER the loop by whether the 밭 got placed.
                    if (!IsQuestActive())
                    {
                        break;
                    }

                    TutorialGuideStage stage = ResolveStage();
                    // Blockers BEFORE the stage publish, and synchronously before the first
                    // await of the run — the caller fires this in the dialogue-close
                    // callstack, so there is no input-leak frame between the "Dialogue"
                    // blocker release and the guide blockers engaging.
                    ApplyBlockers();
                    guideState.SetStage(stage);
                    Debug.Log($"[MQ1DBG] step resolved stage={stage} "
                        + $"worldBlocked={input.IsWorldInteractionBlocked.Value} "
                        + $"shortcutBlocked={input.IsShortcutBlocked.Value} "
                        + $"editing={editState.IsEditing.Value} placed={IsTargetPlaced()}");

                    TutorialGuideStage current = stage;
                    await UniTask.WaitUntil(
                        () => ResolveStage() != current || !IsQuestActive(),
                        cancellationToken: ct);
                }

                // Success seam: the 밭 made it onto the ground (the reward-claim exit advances
                // the quest, so the loop above ends via !IsQuestActive on the happy path too).
#if UNITY_EDITOR
                if (IsTargetPlaced())
                {
                    CompletedCount++;
                }
#endif
            }
            finally
            {
                isRunning = false;
                ReleaseGuide();
            }
        }

        // MQ1 in a guidable state: Ready (accept in flight right after dialogue close) or
        // InProgress, never Rewarded. Leaving this window mid-loop (accept failed → quest
        // re-Ready then dialogue re-opens ABOVE the mask, or quest advanced) aborts the guide.
        private bool IsQuestActive()
        {
            return trackStore.MainQuest is { Rewarded: false } q
                && q.No.Value == questNo
                && (q.State == EQuestState.Ready || q.State == EQuestState.InProgress);
        }

        // Success condition — mirrors the server's PlaceFacility completion (placed count of
        // the condition facility; TrackStore.GetNonAccumulatingValue uses the same predicate).
        private bool IsTargetPlaced()
        {
            foreach (Facility f in facilityStore.Facilities)
            {
                if (f.No.Value == targetFacilityNo && f.State >= EFacilityState.Placed)
                {
                    return true;
                }
            }
            return false;
        }

        // True when edit mode is on AND the edited facility is the target 밭. The
        // !IsEditingTarget edit case is unreachable by design (worldInteraction is blocked in
        // stages ①–③ and FacilityEditService.Enter ignores re-entry during ④), but if it
        // ever occurs the resolver just falls back to the tray stages instead of wedging.
        private bool IsEditingTarget()
        {
            if (!editState.IsEditing.Value)
            {
                return false;
            }
            FacilityId editingId = editState.EditingFacilityId.Value;
            // Normal-buy path (deferred purchase): the card click opens edit mode on a
            // pending-purchase PREVIEW keyed by the reserved sentinel id — the facility is not
            // bought yet, so it is absent from FacilityStore and cannot be matched by FacilityNo
            // below. The guide only ever opens the target's card (stages ①–③ block all other
            // input), so a sentinel-keyed edit IS the target edit (stage ④). This replaces the old
            // immediate-buy flow where the edited facility was a real Inventory store row.
            if (editingId.Equals(FacilityEditController.PendingPurchaseSentinelId))
            {
                return true;
            }
            // Reconnect path: an already-bought Inventory facility (real store row) is placed via
            // the 보관 tab → NotifyInventoryPlacementRequested, so it IS in the Store and matches
            // by FacilityNo here.
            foreach (Facility f in facilityStore.Facilities)
            {
                if (f.Id.Equals(editingId))
                {
                    return f.No.Value == targetFacilityNo;
                }
            }
            return false;
        }

        // The bought-but-unplaced 밭 (server-persisted Inventory state). Non-null when the
        // guide must skip straight to edit/confirm instead of routing through the buy stages.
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

        // Live-state → stage derivation. The target category tab depends on the reconnect
        // flag captured at loop start: None (보관/Storage sentinel) when the facility was
        // already in Inventory on entry; the CMS-derived catalog tab (targetBuildCategory)
        // for the normal buy path. Stage ④ (EditConfirm) only activates when edit mode is
        // actually engaged — the player reaches it by clicking the facility card in the
        // appropriate tab. Once placed the guide
        // flows through ⑤ close the tray (edit-Exit leaves it open by design) then ⑥ claim
        // the quest reward — the claim advances MQ1 and ends the loop via IsQuestActive.
        private TutorialGuideStage ResolveStage()
        {
            if (IsTargetPlaced())
            {
                return tray.IsOpen.Value
                    ? TutorialGuideStage.CloseTray
                    : TutorialGuideStage.ClaimReward;
            }
            if (IsEditingTarget())
            {
                return TutorialGuideStage.EditConfirm;
            }
            // The three catalog stages are derived by the SHARED resolver so this tutorial and
            // the non-blocking MainQuestGuideController cannot drift. The buildTrayOpen /
            // reconnect / Storage-auto-select semantics (BottomTraySection.ApplyDefaultSelection
            // auto-picks 보관 when an Inventory facility exists, so the category step is already
            // satisfied and the guide fails closed rather than mis-highlighting if it stops) are
            // documented on PlaceFacilityGuideStageResolver. The Step → TutorialGuideStage mapping
            // is THIS step's own (its middle stage is BuildCategoryTab, the guide's is
            // CategoryTab) — observable behavior is byte-identical to the former inline branches.
            bool buildTrayOpen = tray.IsOpen.Value && tray.Mode.Value == BottomTrayMode.Build;
            switch (PlaceFacilityGuideStageResolver.Resolve(
                buildTrayOpen,
                tray.SelectedBuildCategory.Value,
                targetBuildCategory,
                isReconnectPath))
            {
                case PlaceFacilityGuideStageResolver.Step.FacilityCard:
                    return TutorialGuideStage.FacilityCard;
                case PlaceFacilityGuideStageResolver.Step.CategoryTab:
                    return TutorialGuideStage.BuildCategoryTab;
                default:
                    return TutorialGuideStage.ConstructButton;
            }
        }

        // Stage blocker profile — ALL SIX blockers are held for EVERY guided stage (including
        // stage ④), so nothing in the world or on the HUD is interactive. UI clicks are gated by
        // the overlay mask (gameplay blockers cannot reach UI Toolkit): stages ①–③ punch ONE hole
        // (BlockingHole); stage ④ (EditConfirm) dims each chrome region and punches holes for ONLY
        // the 회전 + 확인(OK) buttons (BlockingChrome). worldInteraction stays blocked in stage ④
        // too — facility taps/drags flow through FacilityClickHandler.Update, which early-returns
        // while that blocker is set — so the placed facility CANNOT be dragged and only 회전/확인
        // respond. (The build facility spawns at the settlement-centre cell the camera is snapped
        // to — open ground in the guided flow — so repositioning is not needed; 확인 still
        // pre-checks passability and toasts as a backstop.)
        private void ApplyBlockers()
        {
            input.SetMovementBlocker(blockerKey, true);
            input.SetCameraDragForce(blockerKey, true);
            input.SetShortcutBlocker(blockerKey, true);
            input.SetCameraZoomBlocker(blockerKey, true);
            input.SetCameraPanBlocker(blockerKey, true);
            input.SetWorldInteractionBlocker(blockerKey, true);
        }

        // Idempotent full release — called from the loop's finally and Dispose.
        private void ReleaseGuide()
        {
            input.SetMovementBlocker(blockerKey, false);
            input.SetCameraDragForce(blockerKey, false);
            input.SetShortcutBlocker(blockerKey, false);
            input.SetCameraZoomBlocker(blockerKey, false);
            input.SetCameraPanBlocker(blockerKey, false);
            input.SetWorldInteractionBlocker(blockerKey, false);
            // Clear the SHARED guide state ONLY while we still own the displayed stage — a
            // scene-teardown Dispose must never stomp another step's active guide (the MQ5
            // Homestead→Ocean handoff: the Ocean step may already own its stage when this Homestead
            // step disposes). Blockers above are per-key and always safe to release.
            if (OwnsCurrentStage())
            {
                guideState.SetStage(TutorialGuideStage.None);
                guideState.SetTargetFacilityNo(0);
                guideState.SetTargetBuildCategory(EConstructCategory.None);
            }
        }

        // True when the shared guide state currently displays one of THIS step's stages.
        private bool OwnsCurrentStage()
        {
            TutorialGuideStage s = guideState.Stage.Value;
            return s == TutorialGuideStage.ConstructButton
                || s == TutorialGuideStage.BuildCategoryTab
                || s == TutorialGuideStage.FacilityCard
                || s == TutorialGuideStage.EditConfirm
                || s == TutorialGuideStage.CloseTray
                || s == TutorialGuideStage.ClaimReward;
        }
    }
}
