using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Models;
using FS1.Models.Application;
using FS1.Models.Application.Presentation;
using FS1.Network;
using UnityEngine;
using VContainer.Unity;

namespace FS1.Game.World.Homestead
{
    // MQ2 guided-produce tutorial step (CLIENT_RULE §13). Structural twin of
    // MqPlaceFacilityPresentationStep — copy that file's contract; this one only changes
    // WHAT it funnels the player through. Full stage chain:
    //
    //   ① ProduceFacility     — highlight the placed facility (in the WORLD) the player
    //                           built during MQ1. World tap opens its production popup.
    //   ② ProduceButton       — popup is open, target recipe not yet started — highlight
    //                           the target recipe's 생산 button.
    //   ③ CompanionAssign     — production is running but no crew assigned yet.
    //                           The overlay sequences tab→button automatically:
    //                           while the companions panel is closed it highlights the
    //                           동료 배치 tab; once it opens the first 배치 button appears
    //                           and becomes the target (see TutorialGuideOverlayView,
    //                           ResolveCompanionAssignLocalRect — the mechanics live there).
    //   ④ ProductionPopupClose — crew assigned — highlight the close button.
    //   ⑤ ClaimReward         — popup dismissed — highlight the main quest section (reuses
    //                           the MQ1 ClaimReward stage, same element main-hud__quest).
    //
    // TERMINAL: the guide runs until the quest leaves its window (MQ1 style). The old
    // "production started" terminal (IsTargetProducing) has been REMOVED — production-
    // started now advances the stage (② → ③), not the loop exit. The guide ends when
    // the player claims the quest reward and MQ2 leaves its window (IsQuestActive→false),
    // exactly like MQ1's ClaimReward exit.
    //
    // Cross-quest target read (deliberate): the target FACILITY is MQ1's ConditionValue1
    // (the facility the player just built — MQ2 only starts after MQ1 completes, so it is
    // guaranteed placed), while the target PRODUCTION is MQ2's own ConditionValue1.
    // Neither is hardcoded; both come from CMS so a quest retune keeps the guide correct.
    //
    // Self-healing stage resolver (MQ1's design): each loop iteration re-derives the stage
    // from live App State (ResolveStage) — never a step counter — applies that stage's
    // blocker profile, publishes it to TutorialGuideState (the persistent overlay renders
    // from it), then waits until the resolved stage changes or the quest leaves its window.
    //
    // BLOCKER PROFILE: worldInteraction is released ONLY for ProduceFacility (the player
    // must tap the world facility to open its popup). All other stages block it — they are
    // popup-UI interactions gated by the overlay mask (MQ1 semantics restored for stages
    // ②–⑤). A UI-Toolkit hole-mask cannot gate world taps, so taps on OTHER facilities
    // during ProduceFacility are not blocked; that is a known, accepted limitation —
    // opening a different facility's popup self-heals back to the world highlight via
    // ResolveStage + the overlay's ProduceButton→facility fallback.
    //
    // Progress is quest state itself (MQ2 Ready/InProgress, not Rewarded) — no tutorial-
    // seen flag, per §13. The finally releases the blocker key and clears the guide on
    // EVERY path; Dispose repeats the same idempotent cleanup as the scene-teardown backstop.
    public sealed class Mq2GuidedProducePresentationStep
        : IQuestPresentationStep, IInitializable, IDisposable
    {
        // One key for all blocker types — multi-key pattern; coexists with the keys the
        // underlying flows ("Dialogue", "BottomTray", …) set on their own.
        private const string BlockerKey = "MainQuest2GuidedProduce";

        private readonly IQuestPresentationPipeline pipeline;
        private readonly ITutorialGuideState guideState;
        private readonly IGameplayInputBlockState input;
        private readonly IReadOnlyUiViewState uiViews;
        private readonly IFacilityStore facilityStore;
        private readonly ITrackStore trackStore;
        private readonly ICmsProvider cms;
        // Read-only friend-visit state (project-scoped). Gates CanRun off while visiting.
        private readonly IReadOnlyFriendVisitState friendVisitState;

        // Double-fire absorber: onClosed and the InProgress resume path can both fire
        // AfterStartDialogue for the same scene-life; the second RunAsync no-ops while live.
        private bool isRunning;

        // CMS-resolved targets, set per run (never hardcoded).
        //   targetFacilityNo   = MQ1's ConditionValue1 (the facility to highlight in the world).
        //   targetProductionNo = MQ2's ConditionValue1 (the recipe whose 생산 button to highlight,
        //                        and whose start transitions stage ② → ③).
        private int targetFacilityNo;
        private int targetProductionNo;

#if UNITY_EDITOR
        // Passive diagnostic seams (never alter behavior): StartedCount = a guide loop began;
        // CompletedCount = it ended with the quest leaving its window (success, not abort).
        public static int StartedCount;
        public static int CompletedCount;
#endif

        public Mq2GuidedProducePresentationStep(
            IQuestPresentationPipeline pipeline,
            ITutorialGuideState guideState,
            IGameplayInputBlockState input,
            IReadOnlyUiViewState uiViews,
            IFacilityStore facilityStore,
            ITrackStore trackStore,
            ICmsProvider cms,
            IReadOnlyFriendVisitState friendVisitState)
        {
            this.pipeline = pipeline;
            this.guideState = guideState;
            this.input = input;
            this.uiViews = uiViews;
            this.facilityStore = facilityStore;
            this.trackStore = trackStore;
            this.cms = cms;
            this.friendVisitState = friendVisitState;
        }

        public int Priority => 100;

        public void Initialize()
        {
            pipeline.Register(this);
        }

        public void Dispose()
        {
            pipeline.Unregister(this);
            // Scene-teardown backstop: the in-flight loop is cancelled by the service cts whose
            // OCE runs the loop's own finally — but teardown order is not guaranteed, so repeat
            // the idempotent cleanup here too.
            ReleaseGuide();
        }

        // Quest-state-only gate (deliberately CMS-free so an editor diagnostic can exercise the
        // matrix without CMS loaded): Ready is accepted because on the dialogue-close fire the
        // accept roundtrip is still in flight.
        public bool CanRun(QuestPresentationRequest request)
        {
            // VISITOR READ-ONLY: never run an own-player main-quest tutorial in a friend's homestead.
            if (friendVisitState != null && friendVisitState.IsVisiting)
            {
                return false;
            }
            return request.Trigger == QuestPresentationTrigger.AfterStartDialogue
                && request.SceneKey == SceneKey.Homestead
                && request.QuestNo.Value == MainQuestNos.FirstProduction
                && !isRunning
                && IsQuestActive();
        }

        public async UniTask RunAsync(QuestPresentationRequest request, CancellationToken ct)
        {
            // The FACILITY target is a cross-quest read of MQ1's ConditionValue1 (the facility
            // the player built); the PRODUCTION target is THIS quest's (MQ2's) ConditionValue1.
            CmsMainQuestRow mq1 = cms.GetMainQuest(MainQuestNos.FleetArrival);
            CmsMainQuestRow mq2 = cms.GetMainQuest(request.QuestNo);
            if (mq1 == null || mq2 == null)
            {
                Debug.LogError(
                    "[Mq2GuidedProducePresentationStep] CMS MainQuest row missing "
                    + $"(MQ1={mq1 != null}, MQ2={mq2 != null}) — guided produce skipped.");
                return;
            }
            await RunGuideLoopAsync(mq1.ConditionValue1, mq2.ConditionValue1, ct);
        }

        // Public seam for an editor diagnostic: the cms row lookups above are the ONLY
        // ICmsProvider touch, so a test can drive the full loop with fake stores and cms: null.
        public async UniTask RunGuideLoopAsync(int facilityNo, int productionNo, CancellationToken ct)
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
                targetFacilityNo = facilityNo;
                targetProductionNo = productionNo;
                // Publish targets BEFORE the first stage so the overlay can already resolve the
                // facility world-rect / the produce-btn-{No} name when the stage value lands.
                guideState.SetTargetFacilityNo(facilityNo);
                guideState.SetTargetProductionNo(productionNo);

                while (true)
                {
                    ct.ThrowIfCancellationRequested();
                    // End when MQ2 leaves the guidable window (MQ1 style — quest claim is the
                    // terminal; the guide runs all the way through to ClaimReward).
                    if (!IsQuestActive())
                    {
                        break;
                    }

                    TutorialGuideStage stage = ResolveStage();
                    // Blockers BEFORE the stage publish, synchronously before the first await of
                    // the run — the caller fires this in the dialogue-close callstack, so there is
                    // no input-leak frame between the "Dialogue" blocker release and the guide
                    // blockers engaging.
                    ApplyBlockers(stage);
                    guideState.SetStage(stage);

                    TutorialGuideStage current = stage;
                    await UniTask.WaitUntil(
                        () => ResolveStage() != current || !IsQuestActive(),
                        cancellationToken: ct);
                }

#if UNITY_EDITOR
                // Real success: the target production is running AND crew is assigned (the guide
                // advanced all the way through). An abort exit (!IsQuestActive mid-loop) or a ct
                // exit does NOT increment. Mirrors MqPlaceFacilityPresentationStep.cs:236-239
                // which gates on IsTargetPlaced() — same pattern, different success predicate.
                Facility exitFacility = FindTargetFacility();
                bool realSuccess = exitFacility != null
                    && exitFacility.ProductionNo.Value == targetProductionNo
                    && exitFacility.AssignedCrewNo.Value != 0;
                if (realSuccess)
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

        // MQ2 in a guidable state: Ready (accept in flight right after dialogue close) or
        // InProgress, never Rewarded. Leaving this window mid-loop (accept failed → quest re-Ready
        // then dialogue re-opens ABOVE the mask, or quest advanced past MQ2) aborts the guide.
        private bool IsQuestActive()
        {
            return trackStore.MainQuest is { Rewarded: false } q
                && q.No.Value == MainQuestNos.FirstProduction
                && (q.State == EQuestState.Ready || q.State == EQuestState.InProgress);
        }

        // The first placed facility whose CMS No == the target (spec: "highlight the first match
        // only"). Null until it is loaded/placed — the loop's natural wait (MQ1 precedent) is the
        // only fallback; no special "facility missing" UI.
        private Facility FindTargetFacility()
        {
            for (int i = 0; i < facilityStore.Facilities.Count; i++)
            {
                Facility f = facilityStore.Facilities[i];
                if (f.No.Value == targetFacilityNo && f.State >= EFacilityState.Placed)
                {
                    return f;
                }
            }
            return null;
        }

        // Live-state → stage derivation (self-healing). All reads are App-State cache reads —
        // no View access (CLIENT_RULE §13).
        //
        // Decision tree (mirrors the coordinator spec):
        //   popup closed:
        //     • production running AND crew assigned → ClaimReward (popup closed, all done)
        //     • otherwise                            → ProduceFacility (tap the facility)
        //   popup open:
        //     • production not started (prodNo == 0) → ProduceButton (start the recipe)
        //     • production is target AND crew assigned → ProductionPopupClose (close popup)
        //     • production is target AND no crew      → CompanionAssign (assign a crew)
        //     • production is non-target recipe       → ProduceButton (steer to target recipe)
        //
        // "production is target" = facility.ProductionNo.Value == targetProductionNo.
        // "crew assigned"        = facility.AssignedCrewNo.Value != 0.
        private TutorialGuideStage ResolveStage()
        {
            Facility f = FindTargetFacility();
            int prodNo = f != null ? f.ProductionNo.Value : 0;
            bool crewAssigned = f != null && f.AssignedCrewNo.Value != 0;
            bool popupOpen = uiViews.IsOpen(EUiView.ProductionPopup);

            if (!popupOpen)
            {
                // Popup closed: if the target recipe is running AND crew is assigned, guide to
                // the quest claim. Any other state → send the player to tap the facility.
                if (prodNo == targetProductionNo && crewAssigned)
                {
                    return TutorialGuideStage.ClaimReward;
                }
                return TutorialGuideStage.ProduceFacility;
            }

            // Popup open: derive from production + crew state.
            if (prodNo == 0)
            {
                // No recipe running — guide to the target 생산 button.
                return TutorialGuideStage.ProduceButton;
            }
            if (prodNo == targetProductionNo)
            {
                // Target recipe is running.
                return crewAssigned
                    ? TutorialGuideStage.ProductionPopupClose
                    : TutorialGuideStage.CompanionAssign;
            }
            // A different (non-target) recipe is running — steer the player back to the
            // target recipe's produce button (same overlay self-heal as the wrong-popup case).
            return TutorialGuideStage.ProduceButton;
        }

        // Stage blocker profile. worldInteraction is released ONLY for ProduceFacility (the
        // player must tap the world facility to open its popup). All other stages block it —
        // the popup is open and the intended interaction is a UI click, so world taps would
        // be a distraction rather than the required action. This restores MQ1 semantics for
        // stages ②–⑤ and diverges only for the one stage (①) that genuinely needs a world tap.
        private void ApplyBlockers(TutorialGuideStage stage)
        {
            input.SetMovementBlocker(BlockerKey, true);
            input.SetCameraDragForce(BlockerKey, true);
            input.SetShortcutBlocker(BlockerKey, true);
            input.SetCameraZoomBlocker(BlockerKey, true);
            input.SetCameraPanBlocker(BlockerKey, true);
            // worldInteraction: released for ProduceFacility only (world tap is the required
            // action); blocked for everything else (popup-UI clicks, close button, quest claim).
            bool blockWorld = stage != TutorialGuideStage.ProduceFacility;
            input.SetWorldInteractionBlocker(BlockerKey, blockWorld);
        }

        // Idempotent full release — called from the loop's finally and Dispose. Clears all
        // MQ2-specific state fields (TargetProductionNo is MQ2-only; MQ1 never sets it).
        private void ReleaseGuide()
        {
            input.SetMovementBlocker(BlockerKey, false);
            input.SetCameraDragForce(BlockerKey, false);
            input.SetShortcutBlocker(BlockerKey, false);
            input.SetCameraZoomBlocker(BlockerKey, false);
            input.SetCameraPanBlocker(BlockerKey, false);
            input.SetWorldInteractionBlocker(BlockerKey, false);
            // Clear the SHARED guide state ONLY while we still own the displayed stage — a
            // scene-teardown Dispose must never stomp another step's active guide (the MQ5
            // cross-scene handoff). Blockers above are per-key and always safe to release.
            if (OwnsCurrentStage())
            {
                guideState.SetStage(TutorialGuideStage.None);
                guideState.SetTargetFacilityNo(0);
                guideState.SetTargetProductionNo(0);
            }
        }

        // True when the shared guide state currently displays one of THIS step's stages.
        private bool OwnsCurrentStage()
        {
            TutorialGuideStage s = guideState.Stage.Value;
            return s == TutorialGuideStage.ProduceFacility
                || s == TutorialGuideStage.ProduceButton
                || s == TutorialGuideStage.CompanionAssign
                || s == TutorialGuideStage.ProductionPopupClose
                || s == TutorialGuideStage.ClaimReward;
        }
    }
}
