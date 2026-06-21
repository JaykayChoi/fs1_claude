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
    // MQ3 guided-sail tutorial — OCEAN HALF (CLIENT_RULE §13). Structural twin of
    // Mq2GuidedProducePresentationStep (the multi-stage self-healing reference); copy that
    // contract. This is the SECOND of MQ3's two scene-scoped steps — it re-fires on Ocean entry
    // (OceanQuestEntryPoint → MainQuestFlowService.OnOceanSceneReady → AfterStartDialogue,
    // SceneKey.Ocean) and funnels the player through the port-selection chain:
    //
    //   ① PortListButton — the bottom tray is NOT open in PortList mode → highlight the Ocean
    //                      port-list button (main-hud__port-list-button), which opens the tray.
    //   ② PortCard       — the tray is open in PortList mode and the target port's popup is NOT
    //                      open → highlight the target port's card
    //                      (bottom-tray-port-card-{targetPortNo}).
    //   ③ MoveButton     — the TARGET port's popup is open → highlight its 이동 button
    //                      (port-popup__action-button, Move mode).
    //
    // TARGET PORT: targetPortNo = CMS GetMainQuest(SailToPort).ConditionValue1 (never hardcoded).
    // Published to TutorialGuideState.SetTargetPortNo so the overlay resolves the dynamic card name.
    //
    // PORT IDENTITY for MoveButton (chosen design): the popup-OPEN fact is derived from the
    // visibility seam (IReadOnlyUiViewState.IsOpen(EUiView.PortPopup), set by PortPopupView via its
    // ViewKey), and the OPEN-PORT IDENTITY from the slim IReadOnlyPortPopupState.PortNo (the
    // PortPopupView is its single writer). MoveButton fires ONLY when both hold AND the open port
    // == targetPortNo — so a WRONG port's popup never mis-highlights 이동 (it falls back to the
    // PortCard stage, steering the player to the right card). This is the cheap minimal-state path
    // the spec preferred over highlight-on-any-popup, mirroring how ProductionPopup identity is a
    // separate signal from generic popup visibility.
    //
    // SELF-HEALING: each loop iteration re-derives the stage from LIVE App State (ResolveStage) —
    // never a step counter — so any unexpected transition (player closes the tray, opens a wrong
    // port, the popup closes) re-resolves to the correct stage instead of desyncing. All reads are
    // App-State cache reads; NO View access (CLIENT_RULE §13).
    //
    // FLEET-TRAVELING STAGE: departure is NOT terminal. When the fleet has DEPARTED toward the
    // target port (derived from the FleetStore's FirstFleet target — TargetPosX/Y within the target
    // port's dock radius AND a live leg toward it, i.e. not yet stationary at it), the loop resolves
    // to the new FleetTraveling stage and KEEPS RUNNING, holding all 6 input blockers engaged so the
    // player can only watch the fast travel. The 이동 click sends a fleet/target to the dock tile
    // near the port, so FleetTargetUpdated lands a fleet whose TargetPos sits inside the port's dock
    // radius — HasDepartedToTarget() then drives FleetTraveling.
    //
    // TERMINAL: the guide ends on the REAL terminal — !IsQuestActive() (MQ3 left the guidable
    // window) OR ct (the Ocean scene unloads when the fleet ARRIVES → PortScene loads, the service
    // cts cancels this step; the arrive→PortScene transition is owned by a separate lane). The
    // actual MQ3 arrival/completion (ArrivePort) is OUT OF SCOPE here; this step's job is just to
    // block input + show the traveling message until the scene tears down.
    //
    // BLOCKERS: all stages are HUD/UI (port-list button, tray card, popup button). Block all 6
    // input types under one key (MQ1's ConstructButton profile) — worldInteraction included so the
    // player must follow the guided tray path and cannot open the popup by tapping a world
    // PortMarker.
    //
    // Progress is quest state itself (MQ3 Ready/InProgress, not Rewarded) — no tutorial-seen flag.
    public sealed class Mq3PortSelectPresentationStep
        : IQuestPresentationStep, IInitializable, IDisposable
    {
        // One key for all blocker types — multi-key pattern; coexists with the keys the
        // underlying flows ("BottomTray", …) set on their own.
        private const string BlockerKey = "MainQuest3GuidedPortSelect";

        private readonly IQuestPresentationPipeline pipeline;
        private readonly ITutorialGuideState guideState;
        private readonly IGameplayInputBlockState input;
        private readonly IReadOnlyUiViewState uiViews;
        private readonly IReadOnlyBottomTrayState tray;
        private readonly IReadOnlyPortPopupState portPopup;
        private readonly IFleetStore fleetStore;
        private readonly ITrackStore trackStore;
        private readonly ICmsProvider cms;

        // Double-fire absorber: the resume path can fire AfterStartDialogue more than once for the
        // same scene-life; the second RunAsync no-ops while a loop is live.
        private bool isRunning;

        // CMS-resolved target, set per run (never hardcoded). The port the fleet must sail to —
        // MQ3's ConditionValue1.
        private int targetPortNo;
        // Cached target-port world tile coords (CMS), used by the fleet-departed terminal check.
        private int targetPortX;
        private int targetPortY;

#if UNITY_EDITOR
        // Passive diagnostic seams (never alter behavior): StartedCount = a guide loop began;
        // CompletedCount = it ended with the fleet departed toward the target (success, not abort).
        public static int StartedCount;
        public static int CompletedCount;
#endif

        public Mq3PortSelectPresentationStep(
            IQuestPresentationPipeline pipeline,
            ITutorialGuideState guideState,
            IGameplayInputBlockState input,
            IReadOnlyUiViewState uiViews,
            IReadOnlyBottomTrayState tray,
            IReadOnlyPortPopupState portPopup,
            IFleetStore fleetStore,
            ITrackStore trackStore,
            ICmsProvider cms)
        {
            this.pipeline = pipeline;
            this.guideState = guideState;
            this.input = input;
            this.uiViews = uiViews;
            this.tray = tray;
            this.portPopup = portPopup;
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
            // Scene-teardown backstop: the in-flight loop is cancelled by the service cts whose
            // OCE runs the loop's own finally — but teardown order is not guaranteed, so repeat
            // the idempotent cleanup here too.
            ReleaseGuide();
        }

        // Quest-state-only gate (deliberately CMS-free so an editor diagnostic can exercise the
        // matrix without CMS loaded): AfterStartDialogue, Ocean, MQ3, not running, MQ3 active.
        public bool CanRun(QuestPresentationRequest request)
        {
            return request.Trigger == QuestPresentationTrigger.AfterStartDialogue
                && request.SceneKey == SceneKey.Ocean
                && request.QuestNo.Value == MainQuestNos.SailToPort
                && !isRunning
                && IsQuestActive();
        }

        public async UniTask RunAsync(QuestPresentationRequest request, CancellationToken ct)
        {
            // ConditionValue1 of the SailToPort quest is the target port No.
            CmsMainQuestRow row = cms.GetMainQuest(request.QuestNo);
            if (row == null)
            {
                Debug.LogError(
                    $"[Mq3PortSelectPresentationStep] CMS MainQuest row {request.QuestNo.Value} "
                    + "not found — guided port-select skipped.");
                return;
            }
            CmsPortRow port = cms.GetPort(row.ConditionValue1);
            if (port == null)
            {
                Debug.LogError(
                    "[Mq3PortSelectPresentationStep] CMS Port row "
                    + $"{row.ConditionValue1} (MQ3 ConditionValue1) not found — guide skipped.");
                return;
            }
            await RunGuideLoopAsync(port.No, port.PosX, port.PosY, ct);
        }

        // Public seam for an editor diagnostic: the cms lookups above are the ONLY ICmsProvider
        // touch, so a test can drive the full loop with fake stores and cms: null.
        public async UniTask RunGuideLoopAsync(int portNo, int portX, int portY, CancellationToken ct)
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
                targetPortNo = portNo;
                targetPortX = portX;
                targetPortY = portY;
                // Publish the target BEFORE the first stage so the overlay can already resolve the
                // bottom-tray-port-card-{No} name when the stage value lands.
                guideState.SetTargetPortNo(portNo);

                while (true)
                {
                    ct.ThrowIfCancellationRequested();
                    // Loop-entry guard — the ONE non-ct terminal:
                    //
                    //   !IsQuestActive(): MQ3 left the guidable window (quest completed, rewarded,
                    //   or cancelled) — release and return.
                    //
                    // Departure is NO LONGER a terminal. Once HasDepartedToTarget() is true, the
                    // loop continues with stage == FleetTraveling (ResolveStage returns it at top
                    // priority), keeping all 6 blockers engaged. The real end of the traveling
                    // phase is ct: the Ocean scene unloads on fleet arrival → PortScene loads (a
                    // separate lane) → the service cts cancels this step, and the finally releases
                    // the guide.
                    //
                    // This also SUPERSEDES the old "no-op on Ocean re-entry while already departed"
                    // behavior. Previously, returning to Ocean mid-voyage broke the loop before any
                    // stage published (silent). Now re-entry while the fleet is en route correctly
                    // re-enters the loop, resolves FleetTraveling, and re-shows the fast-travel
                    // overlay + input lock — the right behavior, since the player is still mid-
                    // tutorial-voyage and must keep watching the guided fast travel.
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
                        () => ResolveStage() != current
                            || !IsQuestActive(),
                        cancellationToken: ct);
                }

#if UNITY_EDITOR
                // Real success: the fleet departed toward the target (the loop reached the traveling
                // phase). An abort exit (!IsQuestActive before departure) does NOT increment. Note
                // the happy-path end is a ct exit (Ocean unload on arrival), which throws out of the
                // loop straight to finally — so this success tally is recorded for the departed-then-
                // quest-left path; the ct path is success-by-design and needs no separate counter.
                if (HasDepartedToTarget())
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

        // MQ3 in a guidable state: Ready or InProgress, never Rewarded.
        private bool IsQuestActive()
        {
            return trackStore.MainQuest is { Rewarded: false } q
                && q.No.Value == MainQuestNos.SailToPort
                && (q.State == EQuestState.Ready || q.State == EQuestState.InProgress);
        }

        // Live-state → stage derivation (self-healing). All reads are App-State cache reads —
        // no View access (CLIENT_RULE §13).
        //
        //   fleet en route to OR arrived at target dock           → FleetTraveling
        //   else target port popup open (open AND open-port == target) → MoveButton
        //   else tray open in PortList mode                       → PortCard
        //   else                                                  → PortListButton
        //
        // FleetTraveling is checked FIRST (highest priority): once the fleet has set sail toward
        // the target port, the traveling overlay must show regardless of any lingering tray/popup
        // state — the player can no longer act on the port-select UI. Below it, the MoveButton
        // branch is checked before PortCard so that once the target popup is open the guide points
        // at 이동 regardless of the tray's underlying state. A wrong-port popup (open but open-port
        // != target) fails that branch and falls through to PortCard, steering the player back to
        // the right card.
        private TutorialGuideStage ResolveStage()
        {
            if (IsAtOrEnRouteToTargetDock())
            {
                return TutorialGuideStage.FleetTraveling;
            }
            if (IsTargetPortPopupOpen())
            {
                return TutorialGuideStage.MoveButton;
            }
            bool portListTrayOpen = tray.IsOpen.Value && tray.Mode.Value == BottomTrayMode.PortList;
            if (portListTrayOpen)
            {
                return TutorialGuideStage.PortCard;
            }
            return TutorialGuideStage.PortListButton;
        }

        // True when a port popup is open (visibility seam) AND the open port is the target. The
        // open fact comes from UiViewVisibilityState (EUiView.PortPopup, written by PortPopupView's
        // ViewKey); the identity from the slim PortPopupState (also written by PortPopupView).
        private bool IsTargetPortPopupOpen()
        {
            return uiViews.IsOpen(EUiView.PortPopup)
                && portPopup.PortNo.Value == targetPortNo;
        }

        // FleetTraveling gate: the fleet is en route to OR arrived at the target port's dock.
        // Holds the traveling overlay CONTINUOUSLY from departure through arrival until ct cancels
        // on Ocean unload — deliberately covering the 1-2 frame arrival window where the /fleet/arrive
        // response has landed (fleet now stationary at the dock) but the Ocean scene has not yet
        // unloaded. Without the arrived case, HasDepartedToTarget() flips false in that window
        // (stationary), ResolveStage would fall back to a port-select stage, and the overlay would
        // briefly swap the travel block back to a selection highlight — a visible glitch (input
        // stays blocked, so cosmetic only, but wrong: post-departure you must never see "select a
        // port" again). Two proximity tests, both the same dock-radius judgment FleetDockStatus uses:
        //   • en route   — the TARGET tile (the dock tile 이동 sent) is within the target dock radius
        //                   AND the fleet is not yet stationary at it (a live leg toward it).
        //   • arrived     — the CURRENT position is within the target dock radius (stationary or not),
        //                   so the gate stays true once the fleet reaches the dock.
        private bool IsAtOrEnRouteToTargetDock()
        {
            Fleet fleet = fleetStore.FirstFleet;
            if (fleet == null)
            {
                return false;
            }
            // Arrived: current position within the target dock radius — holds through the
            // arrival→unload window regardless of the stationary flag.
            if (OceanPortProximity.IsWithinDockRadius(
                fleet.PosX, fleet.PosY, targetPortX, targetPortY))
            {
                return true;
            }
            // En route: the live leg's target sits in the target dock radius.
            return HasDepartedToTarget();
        }

        // Departure signal: the fleet has a LIVE leg whose TARGET (the dock tile the 이동 click sent)
        // sits within the target port's dock radius AND is not yet stationary at it (PosXY != TargetXY).
        // The 이동 button sends fleet/target to a navigable dock tile NEAR the port (not exactly the
        // port tile), so the comparison is a dock-radius proximity test, not an exact-coord match —
        // the same dock-radius judgment FleetDockStatus uses. A stationary fleet already parked at
        // the target returns false HERE (no fresh departure); the ARRIVED case is handled separately
        // by IsAtOrEnRouteToTargetDock so the FleetTraveling overlay still holds at the dock. Kept as
        // its own predicate because the #if UNITY_EDITOR success tally keys off the departed fact.
        private bool HasDepartedToTarget()
        {
            Fleet fleet = fleetStore.FirstFleet;
            if (fleet == null)
            {
                return false;
            }
            bool stationary = fleet.PosX == fleet.TargetPosX && fleet.PosY == fleet.TargetPosY;
            if (stationary)
            {
                return false;
            }
            return OceanPortProximity.IsWithinDockRadius(
                fleet.TargetPosX, fleet.TargetPosY, targetPortX, targetPortY);
        }

        // Stage blocker profile. All stages are HUD/UI; block all 6 input types under one key
        // (MQ1's ConstructButton profile). worldInteraction is blocked so the player must follow
        // the guided tray path and cannot open the popup by tapping a world PortMarker.
        private void ApplyBlockers()
        {
            input.SetMovementBlocker(BlockerKey, true);
            input.SetCameraDragForce(BlockerKey, true);
            input.SetShortcutBlocker(BlockerKey, true);
            input.SetCameraZoomBlocker(BlockerKey, true);
            input.SetCameraPanBlocker(BlockerKey, true);
            input.SetWorldInteractionBlocker(BlockerKey, true);
        }

        // Idempotent full release — called from the loop's finally and Dispose. Clears the MQ3
        // TargetPortNo (Ocean-only state) back to 0.
        private void ReleaseGuide()
        {
            input.SetMovementBlocker(BlockerKey, false);
            input.SetCameraDragForce(BlockerKey, false);
            input.SetShortcutBlocker(BlockerKey, false);
            input.SetCameraZoomBlocker(BlockerKey, false);
            input.SetCameraPanBlocker(BlockerKey, false);
            input.SetWorldInteractionBlocker(BlockerKey, false);
            // Clear the SHARED guide state ONLY while we still own the displayed stage — a
            // scene-teardown Dispose must never stomp another step's active guide (the reverse
            // Ocean→Homestead handoff). Blockers above are per-key and always safe to release.
            if (OwnsCurrentStage())
            {
                guideState.SetStage(TutorialGuideStage.None);
                guideState.SetTargetPortNo(0);
            }
        }

        // True when the shared guide state currently displays one of THIS step's stages.
        private bool OwnsCurrentStage()
        {
            TutorialGuideStage s = guideState.Stage.Value;
            return s == TutorialGuideStage.PortListButton
                || s == TutorialGuideStage.PortCard
                || s == TutorialGuideStage.MoveButton
                || s == TutorialGuideStage.FleetTraveling;
        }
    }
}
