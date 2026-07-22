using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Models;
using FS1.Models.Application;
using FS1.Models.Application.Presentation;
using UnityEngine;
using VContainer.Unity;

namespace FS1.Game.World.Homestead
{
    // MQ9 (정착지로 이동) guided step — HOMESTEAD HALF (CLIENT_RULE §13). Structural twin of the
    // multi-stage Mq7HireCrewPresentationStep; copy that contract. Two roles, by live state:
    //
    //   arrived (Completable) → ClaimReward — the fleet has reached port 1 (ArrivePort satisfied), so
    //                           the 귀항 voyage ended by loading Homestead (OceanSceneManager arrival →
    //                           LoadHomesteadFromGameAsync). Highlight the quest section to claim the
    //                           MQ9 reward. This is the NORMAL forward end of the MQ9 chain.
    //   not arrived           → SailButton — relogin recovery: the player relogged while MQ9 was still
    //                           InProgress and the fleet was NOT yet home, so they land in Homestead with
    //                           the fleet parked at the foreign port. Highlight the ocean button — which
    //                           routes to PortScene (fleet parked there) → 출항소 → Ocean → 귀항 — to send
    //                           them back out to complete the return.
    //
    // "arrived" = trackStore.ActiveQuestProgress >= CMS QuestCount (ArrivePort current-state; TrackStore
    // recomputes on FleetTargetUpdated, so the dock commit on arrival flips this). All reads are
    // App-State cache reads — NO View access (CLIENT_RULE §13). The self-healing loop re-derives the
    // stage on every change.
    //
    // ClaimReward / SailButton are SHARED stage values (MQ1/MQ2 own ClaimReward; Mq5Sail /
    // ForeignPortReturn own SailButton), but those quests are long done by the time MQ9 runs, so there
    // is no concurrent owner — only this step manipulates the stage while MQ9 is active.
    //
    // TERMINAL: !IsQuestActive() (MQ9 became Rewarded after the claim) OR ct (Homestead unload — the
    // SailButton recovery path: the player pressed the ocean button and Homestead unloads).
    //
    // BLOCKERS: both stages are HUD buttons gated by the overlay mask; block all 6 input types.
    public sealed class Mq9HomeReturnPresentationStep
        : IQuestPresentationStep, IInitializable, IDisposable
    {
        private const string BlockerKey = "MainQuest7HomeReturn";

        private readonly IQuestPresentationPipeline pipeline;
        private readonly ITutorialGuideState guideState;
        private readonly IGameplayInputBlockState input;
        private readonly ITrackStore trackStore;
        private readonly ICmsProvider cms;
        // Read-only friend-visit state (project-scoped). Gates CanRun off while visiting.
        private readonly IReadOnlyFriendVisitState friendVisitState;

        // Double-fire absorber: the resume path can fire AfterStartDialogue more than once for the
        // same scene-life; the second RunAsync no-ops while a loop is live.
        private bool isRunning;

        // CMS QuestCount for MQ9 (ArrivePort target = 1), cached per run — the "arrived" threshold.
        private int questCount;

        public Mq9HomeReturnPresentationStep(
            IQuestPresentationPipeline pipeline,
            ITutorialGuideState guideState,
            IGameplayInputBlockState input,
            ITrackStore trackStore,
            ICmsProvider cms,
            IReadOnlyFriendVisitState friendVisitState)
        {
            this.pipeline = pipeline;
            this.guideState = guideState;
            this.input = input;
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
            ReleaseGuide();
        }

        // Quest-state-only gate (the single CMS touch is QuestCount in RunAsync): AfterStartDialogue,
        // Homestead, MQ9, not running, MQ9 active.
        public bool CanRun(QuestPresentationRequest request)
        {
            // VISITOR READ-ONLY: never run an own-player main-quest tutorial in a friend's homestead.
            if (friendVisitState != null && friendVisitState.IsVisiting)
            {
                return false;
            }
            return request.Trigger == QuestPresentationTrigger.AfterStartDialogue
                && request.SceneKey == SceneKey.Homestead
                && request.QuestNo.Value == MainQuestNos.FastTravelMq9
                && !isRunning
                && IsQuestActive();
        }

        public async UniTask RunAsync(QuestPresentationRequest request, CancellationToken ct)
        {
            CmsMainQuestRow row = cms.GetMainQuest(request.QuestNo);
            if (row == null)
            {
                Debug.LogError(
                    $"[Mq9HomeReturnPresentationStep] CMS MainQuest row {request.QuestNo.Value} "
                    + "not found — guided home-return skipped.");
                return;
            }
            await RunGuideLoopAsync(row.QuestCount, ct);
        }

        // Public seam for an editor diagnostic: the CMS QuestCount touch above is the only ICmsProvider
        // use, so a test can drive the full loop with a fake track store and cms: null.
        public async UniTask RunGuideLoopAsync(int mq7QuestCount, CancellationToken ct)
        {
            if (isRunning)
            {
                return;
            }
            isRunning = true;
            try
            {
                questCount = mq7QuestCount;
                while (true)
                {
                    ct.ThrowIfCancellationRequested();
                    if (!IsQuestActive())
                    {
                        break;
                    }

                    TutorialGuideStage stage = ResolveStage();
                    // Blockers BEFORE the stage publish, synchronously before the first await — no
                    // input-leak frame.
                    ApplyBlockers();
                    guideState.SetStage(stage);

                    TutorialGuideStage current = stage;
                    await UniTask.WaitUntil(
                        () => ResolveStage() != current || !IsQuestActive(),
                        cancellationToken: ct);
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

        // arrived → claim at the quest section; not arrived → ocean button (relogin recovery).
        private TutorialGuideStage ResolveStage()
        {
            bool arrived = trackStore.ActiveQuestProgress >= questCount;
            return arrived ? TutorialGuideStage.ClaimReward : TutorialGuideStage.SailButton;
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
        // stage ONLY while it currently displays one of THIS step's stages.
        private void ReleaseGuide()
        {
            input.SetMovementBlocker(BlockerKey, false);
            input.SetCameraDragForce(BlockerKey, false);
            input.SetShortcutBlocker(BlockerKey, false);
            input.SetCameraZoomBlocker(BlockerKey, false);
            input.SetCameraPanBlocker(BlockerKey, false);
            input.SetWorldInteractionBlocker(BlockerKey, false);
            if (OwnsCurrentStage())
            {
                guideState.SetStage(TutorialGuideStage.None);
            }
        }

        private bool OwnsCurrentStage()
        {
            TutorialGuideStage s = guideState.Stage.Value;
            return s == TutorialGuideStage.ClaimReward || s == TutorialGuideStage.SailButton;
        }
    }
}
