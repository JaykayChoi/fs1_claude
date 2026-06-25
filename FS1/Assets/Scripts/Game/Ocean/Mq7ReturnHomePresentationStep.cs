using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Core.Ocean;
using FS1.Models;
using FS1.Models.Application;
using FS1.Models.Application.Presentation;
using FS1.Network;
using UnityEngine;
using VContainer.Unity;

namespace FS1.Game.Ocean
{
    // MQ7 (정착지로 이동) guided step — OCEAN HALF (CLIENT_RULE §13). Structural twin of
    // Mq3PortSelectPresentationStep (the multi-stage self-healing fast-travel reference); copy that
    // contract. Re-fires on Ocean entry (OceanQuestEntryPoint → MainQuestFlowService.OnOceanSceneReady
    // → AfterStartDialogue, SceneKey.Ocean) and funnels the 귀항(return-home) chain:
    //
    //   ① ReturnHomeButton  — the fleet has NOT departed toward home AND the confirm popup is closed →
    //                         highlight the 귀항 button (main-hud__return-home-button), which opens the
    //                         return-home confirm popup.
    //   ② ReturnHomeConfirm — the confirm popup is open (and the fleet has not departed) → highlight its
    //                         확인 button (confirm-popup__confirm). On click the fleet sets sail for home.
    //   ③ FleetTraveling    — the fleet is en route to / arrived at the HOME port's dock → the SAME
    //                         block-all-input + Loc_TutorialFastTravel overlay MQ3 uses (reused, not
    //                         re-implemented). Held continuously until the Ocean scene unloads on arrival.
    //
    // FAST TRAVEL is shared with MQ3, not duplicated: MainQuestNos.IsFastTravelQuest(7) is already true,
    // so OceanSceneManager.ApplyFleetMovement sails the 귀항 leg at FastTravelFleetSpeed and the
    // arrive-too-early validation is skipped (go server + localbackend); and the FleetTraveling stage reuses the
    // overlay's block + centered fast-travel message. This step only adds the MQ7-specific early stages.
    //
    // TARGET PORT: targetPortNo = CMS GetMainQuest(FastTravelMq7).ConditionValue1 (= the homestead port
    // No 1; never hardcoded). The dock-proximity math is the same as MQ3's.
    //
    // SELF-HEALING: each loop iteration re-derives the stage from LIVE App State (ResolveStage) — never a
    // step counter — so closing the confirm popup, or a relogin landing mid-voyage, re-resolves to the
    // correct stage. All reads are App-State cache reads; NO View access (CLIENT_RULE §13).
    //
    // TERMINAL: !IsQuestActive() (MQ7 left the guidable window) OR ct (the Ocean scene unloads when the
    // fleet ARRIVES at port 1 → Homestead loads; the service cts cancels this step). The actual MQ7
    // completion (ArrivePort) + the quest-section claim happen in Homestead (Mq7HomeReturnPresentationStep).
    //
    // BLOCKERS: all stages are HUD/UI; block all 6 input types under one key (the same all-6 profile
    // covers FleetTraveling — the player only watches).
    public sealed class Mq7ReturnHomePresentationStep
        : IQuestPresentationStep, IInitializable, IDisposable
    {
        private const string BlockerKey = "MainQuest7ReturnHome";

        private readonly IQuestPresentationPipeline pipeline;
        private readonly ITutorialGuideState guideState;
        private readonly IGameplayInputBlockState input;
        private readonly IReadOnlyUiViewState uiViews;
        private readonly IFleetStore fleetStore;
        private readonly ITrackStore trackStore;
        private readonly ICmsProvider cms;

        // Double-fire absorber: the resume path can fire AfterStartDialogue more than once for the
        // same scene-life; the second RunAsync no-ops while a loop is live.
        private bool isRunning;

        // CMS-resolved home port (never hardcoded), set per run.
        private int targetPortX;
        private int targetPortY;

        public Mq7ReturnHomePresentationStep(
            IQuestPresentationPipeline pipeline,
            ITutorialGuideState guideState,
            IGameplayInputBlockState input,
            IReadOnlyUiViewState uiViews,
            IFleetStore fleetStore,
            ITrackStore trackStore,
            ICmsProvider cms)
        {
            this.pipeline = pipeline;
            this.guideState = guideState;
            this.input = input;
            this.uiViews = uiViews;
            this.fleetStore = fleetStore;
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

        // Quest-state-only gate (CMS-free so an editor diagnostic can exercise the matrix without CMS):
        // AfterStartDialogue, Ocean, MQ7, not running, MQ7 active.
        public bool CanRun(QuestPresentationRequest request)
        {
            return request.Trigger == QuestPresentationTrigger.AfterStartDialogue
                && request.SceneKey == SceneKey.Ocean
                && request.QuestNo.Value == MainQuestNos.FastTravelMq7
                && !isRunning
                && IsQuestActive();
        }

        public async UniTask RunAsync(QuestPresentationRequest request, CancellationToken ct)
        {
            // ConditionValue1 of MQ7 is the home port No (where the fleet must arrive).
            CmsMainQuestRow row = cms.GetMainQuest(request.QuestNo);
            if (row == null)
            {
                Debug.LogError(
                    $"[Mq7ReturnHomePresentationStep] CMS MainQuest row {request.QuestNo.Value} "
                    + "not found — guided return-home skipped.");
                return;
            }
            CmsPortRow port = cms.GetPort(row.ConditionValue1);
            if (port == null)
            {
                Debug.LogError(
                    "[Mq7ReturnHomePresentationStep] CMS Port row "
                    + $"{row.ConditionValue1} (MQ7 ConditionValue1) not found — guide skipped.");
                return;
            }
            await RunGuideLoopAsync(port.PosX, port.PosY, ct);
        }

        // Public seam for an editor diagnostic: the cms lookups above are the ONLY ICmsProvider touch,
        // so a test can drive the full loop with fake stores and cms: null.
        public async UniTask RunGuideLoopAsync(int homePortX, int homePortY, CancellationToken ct)
        {
            if (isRunning)
            {
                return;
            }
            isRunning = true;
            try
            {
                targetPortX = homePortX;
                targetPortY = homePortY;

                while (true)
                {
                    ct.ThrowIfCancellationRequested();
                    if (!IsQuestActive())
                    {
                        break;
                    }

                    TutorialGuideStage stage = ResolveStage();
                    // Blockers BEFORE the stage publish, synchronously before the first await — the
                    // caller fires this on the Ocean-ready callstack; no input-leak frame. The same
                    // all-6 profile covers FleetTraveling (block ALL input — the player only watches).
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
                && q.No.Value == MainQuestNos.FastTravelMq7
                && (q.State == EQuestState.Ready || q.State == EQuestState.InProgress);
        }

        // Live-state → stage derivation (self-healing). All reads are App-State cache reads — no View
        // access (CLIENT_RULE §13).
        //   fleet en route to OR arrived at home dock → FleetTraveling (highest priority)
        //   else confirm popup open                   → ReturnHomeConfirm
        //   else                                      → ReturnHomeButton
        // FleetTraveling is checked FIRST: once the fleet has set sail home the traveling overlay must
        // show regardless of any lingering confirm-popup state (the player can no longer act on it).
        private TutorialGuideStage ResolveStage()
        {
            if (IsAtOrEnRouteToHomeDock())
            {
                return TutorialGuideStage.FleetTraveling;
            }
            if (uiViews.IsOpen(EUiView.ConfirmPopup))
            {
                return TutorialGuideStage.ReturnHomeConfirm;
            }
            return TutorialGuideStage.ReturnHomeButton;
        }

        // FleetTraveling gate: the fleet is en route to OR arrived at the home port's dock. Holds the
        // traveling overlay continuously from departure through arrival until ct cancels on Ocean unload
        // — the same dock-radius judgment Mq3PortSelectPresentationStep uses (covering the 1-2 frame
        // arrival window where the fleet is stationary at the dock but the scene has not yet unloaded).
        private bool IsAtOrEnRouteToHomeDock()
        {
            Fleet fleet = fleetStore.FirstFleet;
            if (fleet == null)
            {
                return false;
            }
            // Arrived: current position within the home dock radius (stationary or not).
            if (OceanPortProximity.IsWithinDockRadius(
                fleet.PosX, fleet.PosY, targetPortX, targetPortY))
            {
                return true;
            }
            // En route: a live leg whose target sits within the home dock radius (not yet stationary).
            bool stationary = fleet.PosX == fleet.TargetPosX && fleet.PosY == fleet.TargetPosY;
            if (stationary)
            {
                return false;
            }
            return OceanPortProximity.IsWithinDockRadius(
                fleet.TargetPosX, fleet.TargetPosY, targetPortX, targetPortY);
        }

        // Stage blocker profile. All stages are HUD/UI; block all 6 input types under one key.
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
        // stage ONLY while we still own the displayed stage.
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
            return s == TutorialGuideStage.ReturnHomeButton
                || s == TutorialGuideStage.ReturnHomeConfirm
                || s == TutorialGuideStage.FleetTraveling;
        }
    }
}
