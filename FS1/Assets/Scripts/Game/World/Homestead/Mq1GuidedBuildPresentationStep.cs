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
    // MQ1 guided-build tutorial step (CLIENT_RULE §13 — THE reference implementation for
    // guided click-chains; copy this file when building the next one). Fired on
    // AfterStartDialogue — both when MQ1's start dialogue closes AND on Homestead re-entry
    // while MQ1 is InProgress (the resume path) — and funnels the player through their
    // first build and its reward:
    //   ① construct button → ② category tab → ③ 밭 card → ④ facility-edit 확인
    //   → ⑤ bottom-tray close → ⑥ quest section click (claim reward).
    //
    // Two paths depending on reconnect state (captured once at loop start):
    //   • Normal buy  (밭 not yet in store at guide start): ① → ② → ③ → ④ → ⑤ → ⑥
    //   • Reconnect   (밭 already Inventory at guide start): ② is SKIPPED entirely.
    //     BottomTraySection.ApplyDefaultSelection auto-selects the 보관 (Storage) tab
    //     synchronously whenever an Inventory facility exists, so the category step is
    //     already satisfied when the tray opens. ResolveStage goes ConstructButton →
    //     FacilityCard directly (③ → ④ → ⑤ → ⑥).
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
    // Termination: quest left the guidable window (happy path — the ⑥ claim advances MQ1,
    // so IsQuestActive turns false; abort path — accept failed and the dialogue re-opened),
    // or ct (scene exit via MainQuestFlowService's per-scene cts). The finally releases the
    // blocker key and clears the stage on EVERY path; Dispose repeats the same idempotent
    // cleanup as the scene-teardown backstop (cinematic-runner precedent).
    //
    // Progress is quest state itself (MQ1 Ready/InProgress, not Rewarded) — no tutorial-seen
    // flag exists anywhere, per §13.
    public sealed class Mq1GuidedBuildPresentationStep
        : IQuestPresentationStep, IInitializable, IDisposable
    {
        // One key for all blocker types — multi-key pattern; coexists with the "Dialogue" /
        // "BottomTray" / "BuildPlacement" keys the underlying flows set on their own.
        private const string BlockerKey = "MainQuest1GuidedBuild";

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

        // Double-fire absorber: onClosed and the resume path can both fire AfterStartDialogue
        // for the same scene-life; the second RunAsync no-ops while a loop is live.
        private bool isRunning;

        // True when the target 밭 was already in Inventory at the moment RunGuideLoopAsync
        // started (reconnect after buy but before placement). Captured once at loop entry and
        // held for the loop's lifetime so ResolveStage stays on the 보관 path even after the
        // user opens the tray (FindInventoryTarget would otherwise flip the path mid-loop on
        // the normal buy path the moment the buy response arrives).
        private bool isReconnectPath;

        // CMS-resolved target (MQ1's PlaceFacility condition = the 밭 FacilityNo). Set per
        // run; never hardcoded so a CMS retune of the quest target keeps the guide correct.
        private int targetFacilityNo;

#if UNITY_EDITOR
        // Passive diagnostic seams (never alter behavior): StartedCount = a guide loop began;
        // CompletedCount = it ended with the target actually placed (success, not abort).
        public static int StartedCount;
        public static int CompletedCount;
#endif

        public Mq1GuidedBuildPresentationStep(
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
            IGridCoordinateService grid)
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
            return request.Trigger == QuestPresentationTrigger.AfterStartDialogue
                && request.SceneKey == SceneKey.Homestead
                && request.QuestNo.Value == MainQuestNos.FleetArrival
                && !isRunning
                && IsQuestActive();
        }

        public async UniTask RunAsync(QuestPresentationRequest request, CancellationToken ct)
        {
            CmsMainQuestRow row = cms.GetMainQuest(request.QuestNo);
            if (row == null)
            {
                Debug.LogError(
                    $"[Mq1GuidedBuildPresentationStep] CMS MainQuest row {request.QuestNo.Value} "
                    + "not found — guided build skipped.");
                return;
            }
            // ConditionValue1 of a PlaceFacility quest is the target FacilityNo (the 밭).
            await RunGuideLoopAsync(row.ConditionValue1, ct);
        }

        // Public seam for the editor diagnostic: the cms row lookup above is the ONLY
        // ICmsProvider touch, so tests drive the full loop with fake stores and cms: null.
        public async UniTask RunGuideLoopAsync(int targetNo, CancellationToken ct)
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
                // Capture reconnect flag BEFORE publishing state so ResolveStage and the
                // overlay both see a consistent path for the entire run.
                isReconnectPath = FindInventoryTarget() != null;
                // Target facility published BEFORE the first stage so the overlay can already
                // resolve the stage-③ card name when the stage value lands.
                guideState.SetTargetFacilityNo(targetNo);
                // Target category for the overlay's BuildCategoryTab highlight.
                // None = Storage sentinel (보관) on reconnect; PrimarySite on normal buy.
                guideState.SetTargetBuildCategory(isReconnectPath
                    ? EConstructCategory.None           // Storage tab (overlay maps None → "bottom-tray-tab-storage")
                    : EConstructCategory.PrimarySite);  // 기초자원 = normal buy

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
                    ApplyBlockers(stage);
                    guideState.SetStage(stage);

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
                && q.No.Value == MainQuestNos.FleetArrival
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

        // True when edit mode is on AND the edited facility is the bought 밭. The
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
        // flag captured at loop start: Infra (보관, first tab) when the 밭 was already in
        // Inventory on entry; PrimarySite (기초자원) for the normal buy path. Stage ④
        // (EditConfirm) only activates when edit mode is actually engaged — the player
        // reaches it by clicking the 밭 card in the appropriate tab. Once placed the guide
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
            bool buildTrayOpen = tray.IsOpen.Value && tray.Mode.Value == BottomTrayMode.Build;
            // Reconnect path: BottomTraySection.ApplyDefaultSelection auto-picks the 보관
            // (Storage) tab whenever an Inventory facility exists, so the category step is
            // already satisfied — skip BuildCategoryTab and highlight the farm card directly.
            // (Invariant owned by ApplyDefaultSelection; if it stops auto-selecting Storage
            // the overlay fails closed rather than mis-highlighting — safe failure mode.)
            if (isReconnectPath)
            {
                return buildTrayOpen
                    ? TutorialGuideStage.FacilityCard
                    : TutorialGuideStage.ConstructButton;
            }
            // Normal buy path: guide through the 기초자원 category tab.
            if (buildTrayOpen && tray.SelectedBuildCategory.Value == EConstructCategory.PrimarySite)
            {
                return TutorialGuideStage.FacilityCard;
            }
            if (buildTrayOpen)
            {
                return TutorialGuideStage.BuildCategoryTab;
            }
            return TutorialGuideStage.ConstructButton;
        }

        // Stage blocker profile. Stages ①–③: full lock — UI clicks are blocked by the
        // overlay mask (gameplay blockers cannot gate UI Toolkit), and worldInteraction
        // additionally kills facility taps/long-presses. Stage ④ RELEASES worldInteraction
        // only: facility dragging flows through FacilityClickHandler.Update, which
        // early-returns while that blocker is set — and dragging is required because the 밭
        // spawns at the camera-center cell, which may overlap blocked footprint cells
        // (확인 pre-checks passability and toasts).
        private void ApplyBlockers(TutorialGuideStage stage)
        {
            input.SetMovementBlocker(BlockerKey, true);
            input.SetCameraDragForce(BlockerKey, true);
            input.SetShortcutBlocker(BlockerKey, true);
            input.SetCameraZoomBlocker(BlockerKey, true);
            input.SetCameraPanBlocker(BlockerKey, true);
            input.SetWorldInteractionBlocker(
                BlockerKey, stage != TutorialGuideStage.EditConfirm);
        }

        // Idempotent full release — called from the loop's finally and Dispose.
        private void ReleaseGuide()
        {
            input.SetMovementBlocker(BlockerKey, false);
            input.SetCameraDragForce(BlockerKey, false);
            input.SetShortcutBlocker(BlockerKey, false);
            input.SetCameraZoomBlocker(BlockerKey, false);
            input.SetCameraPanBlocker(BlockerKey, false);
            input.SetWorldInteractionBlocker(BlockerKey, false);
            // Clear the SHARED guide state ONLY while we still own the displayed stage — a
            // scene-teardown Dispose must never stomp another step's active guide (the MQ3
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
