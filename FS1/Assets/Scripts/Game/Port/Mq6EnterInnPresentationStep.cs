using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Models;
using FS1.Models.Application;
using FS1.Models.Application.Presentation;
using VContainer.Unity;

namespace FS1.Game.Port
{
    // MQ6 guided-enter-inn step (CLIENT_RULE §13). Structural twin of the single-stage
    // Mq5SailPresentationStep; copy that file's contract. Fires in PortScene after MQ6's start
    // dialogue (CMS PrevStartDialogueNo=600) closes: the generalized start-dialogue gate opens 600
    // in PortScene when MQ6 turns Ready (after the MQ5 reward is claimed), and on close
    // RunPostDialogueGuideAsync(SceneKey.Port) fires this step.
    //
    // Single stage: InnButton (port-hud__building--inn). The step highlights the 여관 building button
    // and blocks every other input so the player can only enter the inn. Opening the Inn view
    // satisfies the EnterInn tracking → MainQuestAutoFinishService auto-completes MQ6 (no reward,
    // IsAutoFinishOnComplete), advancing to the next quest. 여관 내부(동료 고용)는 별도 퀘스트(MQ7)라
    // 이 스텝의 범위 밖이다.
    //
    // TERMINAL: !IsQuestActive — the moment MQ6 leaves its window (auto-finished on inn entry, so
    // trackStore.MainQuest advances off MQ6) — OR ct (the Port scene unloads). The finally releases
    // the blocker key and clears the guide on EVERY path; Dispose repeats it as the teardown backstop.
    //
    // BLOCKER PROFILE: InnButton is a single-stage = HOLE-mode stage. The overlay draws dim strips
    // around the inn button's hole; the sibling LIVE Port HUD buttons (출항소→Ocean, 교역소, 총독부)
    // fall OUTSIDE the hole and are swallowed by the strips, so the player cannot leak back to Ocean
    // by tapping 출항소. (It is the overlay MASK that gates sibling UI buttons, not the all-6
    // IGameplayInputBlockState, which gates world/camera/shortcut.) ESC is doubly inert:
    // PortHudView.OnBackRequested returns true AND this step sets SetShortcutBlocker. Block all 6
    // input types under one key (MQ1's ConstructButton profile).
    //
    // Progress is quest state itself (MQ6 Ready/InProgress, not Rewarded) — no tutorial-seen flag.
    public sealed class Mq6EnterInnPresentationStep
        : IQuestPresentationStep, IInitializable, IDisposable
    {
        private const string BlockerKey = "MainQuest4EnterInn";

        private readonly IQuestPresentationPipeline pipeline;
        private readonly ITutorialGuideState guideState;
        private readonly IGameplayInputBlockState input;
        private readonly ITrackStore trackStore;

        // Double-fire absorber: the resume path can fire AfterStartDialogue more than once for the
        // same scene-life; the second RunAsync no-ops while a loop is live.
        private bool isRunning;

        public Mq6EnterInnPresentationStep(
            IQuestPresentationPipeline pipeline,
            ITutorialGuideState guideState,
            IGameplayInputBlockState input,
            ITrackStore trackStore)
        {
            this.pipeline = pipeline;
            this.guideState = guideState;
            this.input = input;
            this.trackStore = trackStore;
        }

        public int Priority => 100;

        public void Initialize()
        {
            pipeline.Register(this);
        }

        public void Dispose()
        {
            pipeline.Unregister(this);
            ReleaseGuide();
        }

        // Quest-state-only gate (CMS-free): AfterStartDialogue, Port, MQ6, not already running, MQ6
        // active. Ready is accepted because on the dialogue-close fire the accept roundtrip is still
        // in flight.
        public bool CanRun(QuestPresentationRequest request)
        {
            return request.Trigger == QuestPresentationTrigger.AfterStartDialogue
                && request.SceneKey == SceneKey.Port
                && request.QuestNo.Value == MainQuestNos.EnterInn
                && !isRunning
                && IsQuestActive();
        }

        public async UniTask RunAsync(QuestPresentationRequest request, CancellationToken ct)
        {
            await RunGuideLoopAsync(ct);
        }

        // Public seam for an editor diagnostic: this loop touches no CMS and only the track store.
        public async UniTask RunGuideLoopAsync(CancellationToken ct)
        {
            if (isRunning)
            {
                return;
            }
            isRunning = true;
            try
            {
                while (true)
                {
                    ct.ThrowIfCancellationRequested();
                    // End when MQ6 leaves the guidable window — the normal exit is the player
                    // entering the inn (EnterInn → auto-finish advances off MQ6), with the ct as the
                    // scene-unload backstop.
                    if (!IsQuestActive())
                    {
                        break;
                    }

                    // Single stage. Blockers BEFORE the stage publish, synchronously before the first
                    // await — the caller fires this in the dialogue-close callstack, so there is no
                    // input-leak frame between the Dialogue blocker release and the guide blockers.
                    ApplyBlockers();
                    guideState.SetStage(TutorialGuideStage.InnButton);

                    // Wait until MQ6 leaves its window (inn entered → auto-finish) OR scene exit (ct).
                    await UniTask.WaitUntil(() => !IsQuestActive(), cancellationToken: ct);
                }
            }
            finally
            {
                isRunning = false;
                ReleaseGuide();
            }
        }

        // MQ6 in a guidable state: Ready or InProgress, never Rewarded.
        private bool IsQuestActive()
        {
            return trackStore.MainQuest is { Rewarded: false } q
                && q.No.Value == MainQuestNos.EnterInn
                && (q.State == EQuestState.Ready || q.State == EQuestState.InProgress);
        }

        // Stage blocker profile. InnButton is a HUD button gated by the overlay mask; block all 6
        // input types under one key.
        private void ApplyBlockers()
        {
            input.SetMovementBlocker(BlockerKey, true);
            input.SetCameraDragForce(BlockerKey, true);
            input.SetShortcutBlocker(BlockerKey, true);
            input.SetCameraZoomBlocker(BlockerKey, true);
            input.SetCameraPanBlocker(BlockerKey, true);
            input.SetWorldInteractionBlocker(BlockerKey, true);
        }

        // Idempotent full release — called from the loop's finally and Dispose. Clears the SHARED
        // guide stage ONLY while this step still owns InnButton, so a teardown Dispose never stomps
        // another step's active stage.
        private void ReleaseGuide()
        {
            input.SetMovementBlocker(BlockerKey, false);
            input.SetCameraDragForce(BlockerKey, false);
            input.SetShortcutBlocker(BlockerKey, false);
            input.SetCameraZoomBlocker(BlockerKey, false);
            input.SetCameraPanBlocker(BlockerKey, false);
            input.SetWorldInteractionBlocker(BlockerKey, false);
            if (guideState.Stage.Value == TutorialGuideStage.InnButton)
            {
                guideState.SetStage(TutorialGuideStage.None);
            }
        }
    }
}
