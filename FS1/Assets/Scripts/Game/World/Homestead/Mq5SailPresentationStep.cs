using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Models;
using FS1.Models.Application;
using FS1.Models.Application.Presentation;
using FS1.Network;
using VContainer.Unity;

namespace FS1.Game.World.Homestead
{
    // MQ5 guided-sail tutorial — HOMESTEAD HALF (CLIENT_RULE §13). Structural twin of
    // MqPlaceFacilityPresentationStep; copy that file's contract. This is the FIRST of MQ5's two
    // scene-scoped steps:
    //   • Homestead half (THIS step): after MQ5's start dialogue closes, highlight the sail/ocean
    //     button. When the player clicks it they leave Homestead for Ocean — OnHomesteadSceneExited
    //     cancels the service cts, this loop's ct fires, and the guide ends here.
    //   • Ocean half (Mq5PortSelectPresentationStep): re-fires on Ocean entry (OceanQuestEntryPoint
    //     → OnOceanSceneReady → AfterStartDialogue, SceneKey.Ocean) and funnels port-list → port
    //     card → 이동 button.
    //
    // Single stage: SailButton. There is no in-Homestead stage progression — the only forward
    // transition is leaving the scene (the sail click), which the ct (scene-exit cancel) handles.
    // The self-healing loop is therefore degenerate (one stage), but kept in the MQ1/MQ2 shape so
    // a re-resolve on any unexpected state still re-applies the SailButton stage rather than
    // desyncing.
    //
    // TERMINAL: the loop exits on !IsQuestActive (MQ5 left its window — e.g. a state desync) OR ct
    // (the normal path: the player sailed, Homestead unloads, OnHomesteadSceneExited cancels cts).
    // The finally releases the blocker key and clears the guide on EVERY path; Dispose repeats the
    // same idempotent cleanup as the scene-teardown backstop.
    //
    // BLOCKER PROFILE: the sail button is a HUD button; the overlay mask gates the click. Block all
    // 6 input types under one key (like MQ1's ConstructButton stage) — worldInteraction included so
    // a world tap cannot distract from the single guided action.
    //
    // Progress is quest state itself (MQ5 Ready/InProgress, not Rewarded) — no tutorial-seen flag,
    // per §13. The CMS row lookup is deferred to RunAsync but this step does NOT actually need
    // ConditionValue1 (the target port) for the Homestead half — only the Ocean half does. So this
    // step is CMS-free in its loop, exactly like the MQ1 quest-state gate.
    public sealed class Mq5SailPresentationStep
        : IQuestPresentationStep, IInitializable, IDisposable
    {
        // One key for all blocker types — multi-key pattern; coexists with the keys the
        // underlying flows set on their own.
        private const string BlockerKey = "MainQuest3GuidedSail";

        private readonly IQuestPresentationPipeline pipeline;
        private readonly ITutorialGuideState guideState;
        private readonly IGameplayInputBlockState input;
        private readonly ITrackStore trackStore;
        // Read-only friend-visit state (project-scoped). Gates CanRun off while visiting.
        private readonly IReadOnlyFriendVisitState friendVisitState;

        // Double-fire absorber: onClosed and the InProgress resume path can both fire
        // AfterStartDialogue for the same scene-life; the second RunAsync no-ops while live.
        private bool isRunning;

#if UNITY_EDITOR
        // Passive diagnostic seams (never alter behavior): StartedCount = a guide loop began;
        // CompletedCount = it ended with MQ5 still active and a ct exit (the player sailed —
        // the only real-success terminal for the Homestead half; a !IsQuestActive abort does not
        // increment). Mirrors the MQ1/MQ2 success-gated CompletedCount.
        public static int StartedCount;
        public static int CompletedCount;
#endif

        public Mq5SailPresentationStep(
            IQuestPresentationPipeline pipeline,
            ITutorialGuideState guideState,
            IGameplayInputBlockState input,
            ITrackStore trackStore,
            IReadOnlyFriendVisitState friendVisitState)
        {
            this.pipeline = pipeline;
            this.guideState = guideState;
            this.input = input;
            this.trackStore = trackStore;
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

        // Quest-state-only gate (CMS-free): AfterStartDialogue, Homestead, MQ5, not already running,
        // and MQ5 in its guidable window. Ready is accepted because on the dialogue-close fire the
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
                && request.QuestNo.Value == MainQuestNos.SailToPort
                && !isRunning
                && IsQuestActive();
        }

        public async UniTask RunAsync(QuestPresentationRequest request, CancellationToken ct)
        {
            await RunGuideLoopAsync(ct);
        }

        // Public seam for an editor diagnostic: this loop touches no CMS and only the track store,
        // so a test can drive it with a fake store.
        public async UniTask RunGuideLoopAsync(CancellationToken ct)
        {
            if (isRunning)
            {
                return;
            }
            isRunning = true;
#if UNITY_EDITOR
            StartedCount++;
            bool sailedExit = false;
#endif
            try
            {
                while (true)
                {
                    ct.ThrowIfCancellationRequested();
                    // End when MQ5 leaves the guidable window (a state desync — the normal exit is
                    // the ct below when the player sails and Homestead unloads).
                    if (!IsQuestActive())
                    {
                        break;
                    }

                    // Single stage. Blockers BEFORE the stage publish, synchronously before the
                    // first await — the caller fires this in the dialogue-close callstack, so there
                    // is no input-leak frame between the "Dialogue" blocker release and the guide
                    // blockers engaging.
                    ApplyBlockers();
                    guideState.SetStage(TutorialGuideStage.SailButton);

                    // Wait until MQ5 leaves its window (desync) OR the scene exits (ct). The sail
                    // click is a scene transition, not a stage change, so the ct is the real exit.
                    await UniTask.WaitUntil(() => !IsQuestActive(), cancellationToken: ct);
                }
            }
#if UNITY_EDITOR
            catch (OperationCanceledException)
            {
                // ct exit = the player sailed (Homestead unloaded) — the real-success terminal for
                // the Homestead half. Record it, then rethrow so the caller's gate still sees the OCE.
                sailedExit = IsQuestActive();
                throw;
            }
#endif
            finally
            {
                isRunning = false;
                ReleaseGuide();
#if UNITY_EDITOR
                if (sailedExit)
                {
                    CompletedCount++;
                }
#endif
            }
        }

        // MQ5 in a guidable state: Ready (accept in flight right after dialogue close) or
        // InProgress, never Rewarded.
        private bool IsQuestActive()
        {
            return trackStore.MainQuest is { Rewarded: false } q
                && q.No.Value == MainQuestNos.SailToPort
                && (q.State == EQuestState.Ready || q.State == EQuestState.InProgress);
        }

        // Stage blocker profile. The sail button is a HUD button gated by the overlay mask; block
        // all 6 input types under one key (MQ1's ConstructButton-stage profile). worldInteraction
        // is blocked too — there is no world tap in the guided action.
        private void ApplyBlockers()
        {
            input.SetMovementBlocker(BlockerKey, true);
            input.SetCameraDragForce(BlockerKey, true);
            input.SetShortcutBlocker(BlockerKey, true);
            input.SetCameraZoomBlocker(BlockerKey, true);
            input.SetCameraPanBlocker(BlockerKey, true);
            input.SetWorldInteractionBlocker(BlockerKey, true);
        }

        // Idempotent full release — called from the loop's finally and Dispose. Releases this
        // step's input blockers (per-key, always safe) and clears the SHARED guide stage only
        // when this step still owns it (see body). Does NOT touch TargetPortNo — the Ocean half
        // owns it and this Homestead step never sets it.
        private void ReleaseGuide()
        {
            input.SetMovementBlocker(BlockerKey, false);
            input.SetCameraDragForce(BlockerKey, false);
            input.SetShortcutBlocker(BlockerKey, false);
            input.SetCameraZoomBlocker(BlockerKey, false);
            input.SetCameraPanBlocker(BlockerKey, false);
            input.SetWorldInteractionBlocker(BlockerKey, false);
            // Clear the SHARED guide state ONLY while we still own the displayed stage. On the MQ5
            // Homestead→Ocean handoff the Ocean port-select step publishes its own stage
            // (PortListButton) before this Homestead step disposes on scene unload; a blind
            // SetStage(None) here would stomp the Ocean guide (the no-highlight bug). Blockers above
            // are per-key, so releasing them is always safe. This step owns only SailButton and never
            // SETS TargetPortNo, so it must not clear it — the Ocean half owns it.
            if (guideState.Stage.Value == TutorialGuideStage.SailButton)
            {
                guideState.SetStage(TutorialGuideStage.None);
            }
        }
    }
}
