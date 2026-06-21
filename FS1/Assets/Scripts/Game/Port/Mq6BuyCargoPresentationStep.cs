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
    // MQ6 (목재 구매) guided step — PORT, multi-stage self-healing (CLIENT_RULE §13). Structural twin
    // of Mq5HireCrewPresentationStep / Mq3PortSelectPresentationStep; copy that contract. Fires after
    // MQ6's start dialogue (CMS PrevStartDialogueNo=600) closes in PortScene — the generalized
    // start-dialogue gate opens 600 when MQ6 turns Ready (right after MQ5 is rewarded). Funnels the
    // 교역소(market) buy flow by live (bought, marketOpen, qtyOpen) state:
    //
    //   not bought + market closed          → MarketButton     (highlight 교역소 building button)
    //   not bought + market open + qty closed → MarketBuyItem   (highlight the target item's 구매 button)
    //   not bought + qty popup open          → MarketQtyConfirm (overlay 2-state: ×10 chip → 구매 confirm)
    //   bought     + market open             → MarketPopupClose (highlight the 교역소 닫기 button)
    //   bought     + market closed           → PortClaimReward  (highlight the quest section to claim)
    //
    // "bought" = MQ6's HasCargo condition met: trackStore.ActiveQuestProgress >= CMS QuestCount (the
    // required amount of the ConditionValue1 item is held in the fleet's 선창 — TrackStore recomputes
    // ActiveQuestProgress on FleetCargoChanged, which a trade/buy raises). "market open" /
    // "qty popup open" are the popup visibility seam (IReadOnlyUiViewState.IsOpen(EUiView.Market /
    // EUiView.ItemQuantity), written by the two PopupViewBase ViewKey overrides). All reads are
    // App-State cache reads — NO View access (CLIENT_RULE §13). The self-healing loop re-derives the
    // stage on every change, so closing/reopening 교역소 or a relogin landing mid-quest resolves to the
    // right stage (incl. "relogin + already bought → straight to the quest-section claim").
    //
    // TARGET ITEM: targetItemNo = CMS GetMainQuest(BuyCargo).ConditionValue1 (never hardcoded).
    // Published to TutorialGuideState.SetTargetItemNo so the overlay resolves the dynamic
    // market-buy-btn-{No} name for the MarketBuyItem stage.
    //
    // TERMINAL: !IsQuestActive() (MQ6 became Rewarded after the claim) OR ct (Port scene unload — the
    // service cts cancels this step; finally releases the guide on every path; Dispose repeats it).
    //
    // BLOCKERS: all stages are HUD/popup UI; block all 6 input types under one key. The overlay mask
    // (hole) gates which button is clickable, so sibling Port HUD buttons / market rows / qty controls
    // outside the hole are swallowed by the dim strips.
    public sealed class Mq6BuyCargoPresentationStep
        : IQuestPresentationStep, IInitializable, IDisposable
    {
        private const string BlockerKey = "MainQuest6BuyCargo";

        private readonly IQuestPresentationPipeline pipeline;
        private readonly ITutorialGuideState guideState;
        private readonly IGameplayInputBlockState input;
        private readonly IReadOnlyUiViewState uiViews;
        private readonly ITrackStore trackStore;
        private readonly ICmsProvider cms;

        // Double-fire absorber: the resume path can fire AfterStartDialogue more than once for the
        // same scene-life; the second RunAsync no-ops while a loop is live.
        private bool isRunning;

        // CMS QuestCount for MQ6 (the HasCargo target amount), cached per run — the "bought" threshold.
        private int questCount;

        public Mq6BuyCargoPresentationStep(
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

        // Quest-state-only gate (the CMS touch is QuestCount + ConditionValue1 in RunAsync):
        // AfterStartDialogue, Port, MQ6, not running, MQ6 active.
        public bool CanRun(QuestPresentationRequest request)
        {
            return request.Trigger == QuestPresentationTrigger.AfterStartDialogue
                && request.SceneKey == SceneKey.Port
                && request.QuestNo.Value == MainQuestNos.BuyCargo
                && !isRunning
                && IsQuestActive();
        }

        public async UniTask RunAsync(QuestPresentationRequest request, CancellationToken ct)
        {
            CmsMainQuestRow row = cms.GetMainQuest(request.QuestNo);
            if (row == null)
            {
                Debug.LogError(
                    $"[Mq6BuyCargoPresentationStep] CMS MainQuest row {request.QuestNo.Value} "
                    + "not found — guided buy skipped.");
                return;
            }
            await RunGuideLoopAsync(row.QuestCount, row.ConditionValue1, ct);
        }

        // Public seam for an editor diagnostic: the CMS touch above is the only ICmsProvider use, so a
        // test can drive the full loop with a fake track store + fake uiViews and cms: null.
        public async UniTask RunGuideLoopAsync(int mq6QuestCount, int targetItemNo, CancellationToken ct)
        {
            if (isRunning)
            {
                return;
            }
            isRunning = true;
            try
            {
                questCount = mq6QuestCount;
                // Publish the target BEFORE the first stage so the overlay can already resolve the
                // market-buy-btn-{No} name when the MarketBuyItem stage lands.
                guideState.SetTargetItemNo(targetItemNo);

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

        // MQ6 in a guidable state: Ready or InProgress, never Rewarded.
        private bool IsQuestActive()
        {
            return trackStore.MainQuest is { Rewarded: false } q
                && q.No.Value == MainQuestNos.BuyCargo
                && (q.State == EQuestState.Ready || q.State == EQuestState.InProgress);
        }

        // Live-state → stage derivation (self-healing). All reads are App-State cache reads — no View
        // access (CLIENT_RULE §13). bought = the HasCargo condition is met; marketOpen / qtyOpen are
        // the two popup visibility seams.
        private TutorialGuideStage ResolveStage()
        {
            bool bought = trackStore.ActiveQuestProgress >= questCount;
            bool marketOpen = uiViews.IsOpen(EUiView.Market);
            bool qtyOpen = uiViews.IsOpen(EUiView.ItemQuantity);

            if (bought)
            {
                return marketOpen
                    ? TutorialGuideStage.MarketPopupClose
                    : TutorialGuideStage.PortClaimReward;
            }
            // Not bought. The quantity popup sits ON TOP of the market popup, so check it FIRST: while
            // it is open the player is choosing the amount (×10 → 구매), regardless of the market behind.
            if (qtyOpen)
            {
                return TutorialGuideStage.MarketQtyConfirm;
            }
            return marketOpen
                ? TutorialGuideStage.MarketBuyItem
                : TutorialGuideStage.MarketButton;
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
        // stage + TargetItemNo ONLY while it currently displays one of THIS step's stages, so a
        // teardown Dispose never stomps another step's active stage. (PortClaimReward is also owned by
        // the MQ3-final step, but that quest is long done by the time MQ6 runs — no concurrent owner.)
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
                guideState.SetTargetItemNo(0);
            }
        }

        private bool OwnsCurrentStage()
        {
            TutorialGuideStage s = guideState.Stage.Value;
            return s == TutorialGuideStage.MarketButton
                || s == TutorialGuideStage.MarketBuyItem
                || s == TutorialGuideStage.MarketQtyConfirm
                || s == TutorialGuideStage.MarketPopupClose
                || s == TutorialGuideStage.PortClaimReward;
        }
    }
}
