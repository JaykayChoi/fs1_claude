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
    // MQ9 (정착지로 이동) guided step — PORT HALF (CLIENT_RULE §13). Structural twin of the single-stage
    // Mq6EnterInnPresentationStep; copy that contract. MQ9 has a start dialogue (CMS
    // PrevStartDialogueNo=900), so MainQuestFlowService opens it on Ready like any other guided quest
    // and fires the AfterStartDialogue guide once it closes (plus on each scene re-entry via
    // OnSceneReady's InProgress resume). When that fires in PortScene this step highlights the
    // 출항소(harbor) button so the player sails to the Ocean scene, where the 귀항 chain
    // (Mq9ReturnHomePresentationStep) continues.
    //
    // Single stage: HarborButton (port-hud__building--harbor). The only forward transition is leaving
    // the scene (the 출항소 click loads Ocean → Port unloads), which the ct (scene-exit cancel) handles.
    // MQ9 can never be Completable in Port — arriving at port 1 loads Homestead, never Port — so a
    // single stage is correct here.
    //
    // TERMINAL: !IsQuestActive (MQ9 left its window — a desync) OR ct (the normal path: 출항소 click →
    // Ocean loads → OnSceneExited(Port) cancels the cts).
    //
    // BLOCKER PROFILE: the 출항소 button is a HUD button gated by the overlay mask; block all 6 input
    // types under one key so the sibling Port HUD buttons can't leak the player elsewhere.
    public sealed class Mq9HarborPresentationStep
        : IQuestPresentationStep, IInitializable, IDisposable
    {
        private const string BlockerKey = "MainQuest7Harbor";

        private readonly IQuestPresentationPipeline pipeline;
        private readonly ITutorialGuideState guideState;
        private readonly IGameplayInputBlockState input;
        private readonly ITrackStore trackStore;

        // Double-fire absorber: the resume path can fire AfterStartDialogue more than once for the
        // same scene-life; the second RunAsync no-ops while a loop is live.
        private bool isRunning;

        public Mq9HarborPresentationStep(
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

        // Quest-state-only gate (CMS-free): AfterStartDialogue, Port, MQ9, not running, MQ9 active.
        public bool CanRun(QuestPresentationRequest request)
        {
            return request.Trigger == QuestPresentationTrigger.AfterStartDialogue
                && request.SceneKey == SceneKey.Port
                && request.QuestNo.Value == MainQuestNos.FastTravelMq9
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
                    if (!IsQuestActive())
                    {
                        break;
                    }

                    // Single stage. Blockers BEFORE the stage publish, synchronously before the first
                    // await — no input-leak frame.
                    ApplyBlockers();
                    guideState.SetStage(TutorialGuideStage.HarborButton);

                    // The 출항소 click is a scene transition, not a stage change, so the ct is the real
                    // exit; the !IsQuestActive guard covers a state desync.
                    await UniTask.WaitUntil(() => !IsQuestActive(), cancellationToken: ct);
                }
            }
            finally
            {
                isRunning = false;
                ReleaseGuide();
            }
        }

        // MQ9 in a guidable state: Ready or InProgress, never Rewarded.
        private bool IsQuestActive()
        {
            return trackStore.MainQuest is { Rewarded: false } q
                && q.No.Value == MainQuestNos.FastTravelMq9
                && (q.State == EQuestState.Ready || q.State == EQuestState.InProgress);
        }

        private void ApplyBlockers()
        {
            input.SetMovementBlocker(BlockerKey, true);
            input.SetCameraDragForce(BlockerKey, true);
            input.SetShortcutBlocker(BlockerKey, true);
            input.SetCameraZoomBlocker(BlockerKey, true);
            input.SetCameraPanBlocker(BlockerKey, true);
            input.SetWorldInteractionBlocker(BlockerKey, true);
        }

        // Idempotent full release — called from the loop's finally and Dispose. Clears the SHARED guide
        // stage ONLY while this step still owns HarborButton.
        private void ReleaseGuide()
        {
            input.SetMovementBlocker(BlockerKey, false);
            input.SetCameraDragForce(BlockerKey, false);
            input.SetShortcutBlocker(BlockerKey, false);
            input.SetCameraZoomBlocker(BlockerKey, false);
            input.SetCameraPanBlocker(BlockerKey, false);
            input.SetWorldInteractionBlocker(BlockerKey, false);
            if (guideState.Stage.Value == TutorialGuideStage.HarborButton)
            {
                guideState.SetStage(TutorialGuideStage.None);
            }
        }
    }
}
