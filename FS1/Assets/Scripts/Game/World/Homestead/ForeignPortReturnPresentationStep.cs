using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Models;
using FS1.Models.Application;
using FS1.Models.Application.Presentation;
using VContainer.Unity;

namespace FS1.Game.World.Homestead
{
    // Homestead login-recovery step for the FOREIGN-PORT guided quests (MQ6 여관 입장, MQ7 동료 고용,
    // MQ8 목재 구매) — CLIENT_RULE §13. Structural twin of the single-stage Mq5SailPresentationStep.
    // Login always lands in HomesteadScene, so if a foreign-port quest (MainQuestNos.IsForeignPortQuest)
    // is the active quest there — the player relogged mid-quest, or walked back to the settlement —
    // push them back to the foreign port: highlight the ocean button and block everything else. Because
    // the fleet is parked at the foreign port (MQ5 already arrived), the Homestead ocean button routes
    // straight to PortScene (HomesteadBottomButtonsSection.OnOceanButtonClicked → LoadPortAsync when
    // EnterablePort != null), where the matching Port step (Mq6EnterInn / Mq7HireCrew / Mq8BuyCargo)
    // resolves the next stage from live state.
    //
    // MQ9 (정착지로 이동) is deliberately NOT covered here: its objective is to come HOME, so its
    // Homestead behavior (claim on arrival / ocean button while not yet home) lives in its own
    // Mq9HomeReturnPresentationStep, not this "return to the foreign port" recovery.
    //
    // Single stage: SailButton (= main-hud__ocean-button). The only forward transition is leaving the
    // scene (the ocean-button click), which the ct (scene-exit cancel) handles. Degenerate one-stage
    // loop kept in the MQ1/MQ5 shape so a re-resolve on any unexpected state re-applies SailButton.
    //
    // TERMINAL: !IsQuestActive (the quest left its window — a desync) OR ct (the normal path: the
    // player pressed the ocean button, Homestead unloads, OnSceneExited(Homestead) cancels the cts).
    //
    // BLOCKER PROFILE: the ocean button is a HUD button gated by the overlay mask; block all 6 input
    // types under one key.
    //
    // Progress is quest state itself (the quest Ready/InProgress, not Rewarded) — no tutorial-seen flag.
    public sealed class ForeignPortReturnPresentationStep
        : IQuestPresentationStep, IInitializable, IDisposable
    {
        private const string BlockerKey = "HomesteadForeignPortReturn";

        private readonly IQuestPresentationPipeline pipeline;
        private readonly ITutorialGuideState guideState;
        private readonly IGameplayInputBlockState input;
        private readonly ITrackStore trackStore;
        // Read-only friend-visit state (project-scoped). Gates CanRun off while visiting.
        private readonly IReadOnlyFriendVisitState friendVisitState;

        // Double-fire absorber: onClosed and the InProgress resume path can both fire
        // AfterStartDialogue for the same scene-life; the second RunAsync no-ops while live.
        private bool isRunning;

        public ForeignPortReturnPresentationStep(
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
            ReleaseGuide();
        }

        // Quest-state-only gate (CMS-free): AfterStartDialogue, Homestead, a foreign-port quest
        // (MQ6/7/8), not already running, and that quest in its guidable window.
        public bool CanRun(QuestPresentationRequest request)
        {
            // VISITOR READ-ONLY: never run an own-player main-quest tutorial in a friend's homestead.
            if (friendVisitState != null && friendVisitState.IsVisiting)
            {
                return false;
            }
            return request.Trigger == QuestPresentationTrigger.AfterStartDialogue
                && request.SceneKey == SceneKey.Homestead
                && MainQuestNos.IsForeignPortQuest(request.QuestNo.Value)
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
                    // End when the quest leaves the guidable window (a state desync — the normal exit
                    // is the ct below when the player presses the ocean button and Homestead unloads).
                    if (!IsQuestActive())
                    {
                        break;
                    }

                    // Single stage. Blockers BEFORE the stage publish, synchronously before the first
                    // await — the caller fires this on the scene-ready / dialogue-close callstack, so
                    // there is no input-leak frame.
                    ApplyBlockers();
                    guideState.SetStage(TutorialGuideStage.SailButton);

                    // Wait until the quest leaves its window (desync) OR the scene exits (ct). The
                    // ocean-button click is a scene transition, not a stage change, so the ct is the
                    // real exit.
                    await UniTask.WaitUntil(() => !IsQuestActive(), cancellationToken: ct);
                }
            }
            finally
            {
                isRunning = false;
                ReleaseGuide();
            }
        }

        // The active foreign-port quest in a guidable state: Ready or InProgress, never Rewarded.
        private bool IsQuestActive()
        {
            return trackStore.MainQuest is { Rewarded: false } q
                && MainQuestNos.IsForeignPortQuest(q.No.Value)
                && (q.State == EQuestState.Ready || q.State == EQuestState.InProgress);
        }

        // Stage blocker profile. The ocean button is a HUD button gated by the overlay mask; block all
        // 6 input types under one key (MQ5 SailButton-stage profile).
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
        // guide stage ONLY while this step still owns SailButton.
        private void ReleaseGuide()
        {
            input.SetMovementBlocker(BlockerKey, false);
            input.SetCameraDragForce(BlockerKey, false);
            input.SetShortcutBlocker(BlockerKey, false);
            input.SetCameraZoomBlocker(BlockerKey, false);
            input.SetCameraPanBlocker(BlockerKey, false);
            input.SetWorldInteractionBlocker(BlockerKey, false);
            if (guideState.Stage.Value == TutorialGuideStage.SailButton)
            {
                guideState.SetStage(TutorialGuideStage.None);
            }
        }
    }
}
