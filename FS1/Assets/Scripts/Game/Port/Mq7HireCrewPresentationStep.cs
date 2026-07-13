using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Models;
using FS1.Models.Application;
using FS1.Models.Application.Presentation;
using UnityEngine;
using VContainer.Unity;

namespace FS1.Game.Port
{
    // MQ7 (동료 고용하기) guided step — PORT, multi-stage self-healing (CLIENT_RULE §13). Structural
    // twin of the multi-stage Mq5PortSelectPresentationStep; copy that contract. Fires after MQ7's
    // start dialogue (CMS PrevStartDialogueNo=700) closes in PortScene — the generalized start-dialogue
    // gate opens 700 over the inn popup when MQ7 turns Ready (right after MQ6 auto-finishes on inn
    // entry). Funnels the player through hire → close → claim:
    //
    //   not hired + inn open   → HireButton     (highlight the tutorial crew's 고용하기 button)
    //   not hired + inn closed → InnButton      (re-open the inn — highlight port-hud__building--inn)
    //   hired     + inn open   → InnPopupClose  (highlight the inn 닫기 button)
    //   hired     + inn closed → PortClaimReward (highlight the quest section to claim the reward)
    //
    // "hired" = MQ7's HasItem condition met: trackStore.ActiveQuestProgress >= CMS QuestCount (the
    // tutorial crew item was obtained — TrackStore recomputes ActiveQuestProgress on ItemsChanged).
    // "inn open" = IReadOnlyUiViewState.IsOpen(EUiView.Inn). Both are App-State cache reads — NO View
    // access (CLIENT_RULE §13). The self-healing loop re-derives the stage from live state on every
    // change, so closing/reopening the inn, or a relogin landing mid-quest, resolves to the right stage
    // (incl. the "relogin + already hired → straight to the quest-section claim, NOT the inn" case).
    //
    // TERMINAL: !IsQuestActive() (MQ7 became Rewarded after the claim) OR ct (Port scene unload — the
    // service cts cancels this step; finally releases the guide on every path; Dispose repeats it).
    //
    // BLOCKERS: all stages are HUD/popup UI; block all 6 input types under one key. The overlay mask
    // (hole) gates which button is clickable, so the sibling inn cards and Port HUD buttons are
    // swallowed by the dim strips.
    public sealed class Mq7HireCrewPresentationStep
        : IQuestPresentationStep, IInitializable, IDisposable
    {
        private const string BlockerKey = "MainQuest5HireCrew";

        private readonly IQuestPresentationPipeline pipeline;
        private readonly ITutorialGuideState guideState;
        private readonly IGameplayInputBlockState input;
        private readonly IReadOnlyUiViewState uiViews;
        private readonly ITrackStore trackStore;
        private readonly ICmsProvider cms;

        // Double-fire absorber: the resume path can fire AfterStartDialogue more than once for the
        // same scene-life; the second RunAsync no-ops while a loop is live.
        private bool isRunning;

        // CMS QuestCount for MQ7 (the HasItem target count), cached per run — the "hired" threshold.
        private int questCount;

        public Mq7HireCrewPresentationStep(
            IQuestPresentationPipeline pipeline,
            ITutorialGuideState guideState,
            IGameplayInputBlockState input,
            IReadOnlyUiViewState uiViews,
            ITrackStore trackStore,
            ICmsProvider cms)
        {
            this.pipeline = pipeline;
            this.guideState = guideState;
            this.input = input;
            this.uiViews = uiViews;
            this.trackStore = trackStore;
            this.cms = cms;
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
        // Port, MQ7, not running, MQ7 active.
        public bool CanRun(QuestPresentationRequest request)
        {
            return request.Trigger == QuestPresentationTrigger.AfterStartDialogue
                && request.SceneKey == SceneKey.Port
                && request.QuestNo.Value == MainQuestNos.HireCrew
                && !isRunning
                && IsQuestActive();
        }

        public async UniTask RunAsync(QuestPresentationRequest request, CancellationToken ct)
        {
            CmsMainQuestRow row = cms.GetMainQuest(request.QuestNo);
            if (row == null)
            {
                Debug.LogError(
                    $"[Mq7HireCrewPresentationStep] CMS MainQuest row {request.QuestNo.Value} "
                    + "not found — guided hire skipped.");
                return;
            }
            await RunGuideLoopAsync(row.QuestCount, ct);
        }

        // Public seam for an editor diagnostic: the only ICmsProvider touch is QuestCount above, so a
        // test can drive the full loop with fake stores + a fake uiViews and cms: null.
        public async UniTask RunGuideLoopAsync(int mq5QuestCount, CancellationToken ct)
        {
            if (isRunning)
            {
                return;
            }
            isRunning = true;
            try
            {
                questCount = mq5QuestCount;
                while (true)
                {
                    ct.ThrowIfCancellationRequested();
                    if (!IsQuestActive())
                    {
                        break;
                    }

                    TutorialGuideStage stage = ResolveStage();
                    // Blockers BEFORE the stage publish, synchronously before the first await — the
                    // caller fires this on the dialogue-close / Port-ready callstack; no input-leak frame.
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

        // MQ7 in a guidable state: Ready or InProgress, never Rewarded.
        private bool IsQuestActive()
        {
            return trackStore.MainQuest is { Rewarded: false } q
                && q.No.Value == MainQuestNos.HireCrew
                && (q.State == EQuestState.Ready || q.State == EQuestState.InProgress);
        }

        // Live-state → stage derivation (self-healing). All reads are App-State cache reads — no View
        // access (CLIENT_RULE §13). hired = the HasItem condition is met (crew obtained); innOpen = the
        // inn popup is visible.
        private TutorialGuideStage ResolveStage()
        {
            bool hired = trackStore.ActiveQuestProgress >= questCount;
            bool innOpen = uiViews.IsOpen(EUiView.Inn);
            if (!hired)
            {
                return innOpen ? TutorialGuideStage.HireButton : TutorialGuideStage.InnButton;
            }
            return innOpen ? TutorialGuideStage.InnPopupClose : TutorialGuideStage.PortClaimReward;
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

        // Idempotent full release — called from the loop's finally and Dispose. Clears the SHARED
        // guide stage ONLY while it currently displays one of THIS step's stages, so a teardown Dispose
        // never stomps another step's active stage. (InnButton / PortClaimReward are also owned by the
        // MQ6 / MQ5-final steps, but those run for different quests that are already done by the time
        // MQ7 runs, so there is no concurrent owner.)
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
            return s == TutorialGuideStage.HireButton
                || s == TutorialGuideStage.InnPopupClose
                || s == TutorialGuideStage.InnButton
                || s == TutorialGuideStage.PortClaimReward;
        }
    }
}
