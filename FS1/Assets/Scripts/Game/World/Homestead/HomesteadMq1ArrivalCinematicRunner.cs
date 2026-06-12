using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Core.Config;
using FS1.Game.Camera;
using FS1.Models;
using FS1.Models.Application;
using FS1.Views.Cinematic;
using UnityEngine;

namespace FS1.Game.World.Homestead
{
    // Scene-scoped orchestrator for the MQ1 fleet-arrival cinematic. It enters a reversible
    // "cinematic presentation mode" PRE-REVEAL (camera snap to the dock + arm the ship binder to
    // hold Empty + maximum input lock + defer the HUD), then plays the slide-in when the
    // BeforeStartDialogue gate fires post-reveal. Singleton App State
    // (ICinematicPresentationState / IGameplayInputBlockState) is mutated through writable
    // interfaces; the scene-bound camera/ship via direct refs. Leak-proof: cinematic mode exits in
    // PlayAsync's finally AND Dispose, so input + HUD always restore on cancel / scene-unload /
    // exception.
    public sealed class HomesteadMq1ArrivalCinematicRunner : IDisposable
    {
        // One key string for all six blockers — set together on enter, released together on exit.
        private const string CinematicBlockerKey = "MainQuestNo1ArrivalCinematic";

        private readonly CameraFollow cameraFollow;
        private readonly HomesteadShipArrivalBinder binder;
        private readonly IGameplayInputBlockState input;
        private readonly ICinematicPresentationState cinematicState;
        private readonly ISceneReadinessGate gate;
        private readonly ITrackStore trackStore;
        private readonly IHomesteadShipArrivalConfig config;
        private readonly ITutorialConfig tutorialConfig;
        // Scene-scoped skip-button overlay (own UIDocument). Shown for the PlayAsync slide window
        // when tutorialConfig.MainQuest1SkipButtonVisibility is on; its click force-ends the
        // cinematic via the SUCCESS path. Resolved from VContainer (registered in
        // HomesteadLifetimeScope, scene-scoped, destroyed on scene unload — no cross-scene leak).
        private readonly CinematicSkipOverlayView skipOverlay;

        // Visual-commitment latch (decision #8): once the pre-reveal commit succeeds, the play
        // MUST complete or recover the ship to Docked. CanPlay = armed || ShouldPlay so a committed
        // cinematic is never re-litigated away by a later predicate re-eval.
        private bool armedForMq1;

        private object readinessToken;
        private bool readinessMarked;

#if UNITY_EDITOR
        // Editor-only diagnostic seams (passive — never alter behavior), read by the MQ1
        // cinematic diagnostic to prove the FULL pre-reveal flow ran (vs a degraded mid-scene
        // trigger or no cinematic at all): CommittedCount = pre-reveal atomic commit succeeded;
        // PlayedCount = PlayAsync drove the slide; LastDockSnapPos = the camera SnapTo target so
        // the test can assert the camera was centered on the dock.
        public static int CommittedCount;
        public static int PlayedCount;
        public static UnityEngine.Vector3 LastDockSnapPos;
        // Wall-clock seconds the last PlayAsync took (slide + hold). Lets the diagnostic confirm
        // the cinematic finishes within the intended window (≈ MainQuest1ShipArrivalSeconds +
        // ShipDockHoldSeconds, default 3 + 1), not the earlier full-lane 20s+ value.
        public static float LastPlayDurationSec;
#endif

        public HomesteadMq1ArrivalCinematicRunner(
            CameraFollow cameraFollow,
            HomesteadShipArrivalBinder binder,
            IGameplayInputBlockState input,
            ICinematicPresentationState cinematicState,
            ISceneReadinessGate gate,
            ITrackStore trackStore,
            IHomesteadShipArrivalConfig config,
            ITutorialConfig tutorialConfig,
            CinematicSkipOverlayView skipOverlay)
        {
            this.cameraFollow = cameraFollow;
            this.binder = binder;
            this.input = input;
            this.cinematicState = cinematicState;
            this.gate = gate;
            this.trackStore = trackStore;
            this.config = config;
            this.tutorialConfig = tutorialConfig;
            this.skipOverlay = skipOverlay;
        }

        // Registers the 5th scene-readiness token in the build-callback window (same synchronous
        // window as the ship/fence/player tokens) so the gate cannot complete before the cinematic
        // is accounted for. Released in PrepareBeforeRevealAsync (every path) and Dispose.
        public void BeginReadiness()
        {
            readinessToken = gate.RegisterPending("HomesteadMq1Cinematic");
        }

        // Used by Mq1FleetArrivalPresentationStep.CanRun, post-reveal at the dialogue gate. armed
        // covers the committed case even if ShouldPlay's binder check momentarily reads false.
        public bool CanPlay()
        {
            return armedForMq1 || ShouldPlayMq1Cinematic();
        }

        // Pre-reveal commit (runs under the SceneReadinessGate cover). Bails on the QUEST-STATE
        // predicate only — NOT the full ShouldPlay — because at StartAsync the dock is not yet
        // resolved (FacilitySpawner.SpawnAll is async; the binder notes TryGetDefaultFacilityObject
        // "can fail for the first few frames"), so gating the bail on binder.CanPlay here would
        // bail on EVERY MQ1 launch and the cinematic would never play. The dock-resolve race is
        // handled by the WaitUntil below (the plan annotates that wait as "resolves the dock-resolve
        // race" — only coherent if it is reachable). The commit is atomic: the ONLY fail-able async
        // op (WaitUntil) runs BEFORE the synchronous commit block; a throw rolls the whole block
        // back. MarkReadyOnce runs on EVERY path (finally) so the gate can never hang.
        //
        // Residual (does NOT block, by design): MQ1-Ready with the fleet AWAY would make WaitUntil
        // never satisfy and lean on the gate's 15s timeout. The prerequisite guarantees a brand-new
        // MQ1-Ready account has its primary fleet docked at home, so CanPlay resolves the moment the
        // dock spawns; ct + the gate timeout backstop any pathological state with a clean exception
        // the coordinator already handles. The literal plan would have silently shown no cinematic
        // in that same edge case — this is strictly better.
        public async UniTask PrepareBeforeRevealAsync(CancellationToken ct)
        {
            try
            {
                if (!IsMq1ReadyQuestState())
                {
                    return;
                }

                // The only fail-able async op, BEFORE any visual commit — resolves the dock (and
                // fleet-home) race. ct cancels it on a scene exit during pre-reveal.
                await UniTask.WaitUntil(
                    () => binder.CanPlayDockedFleetArrivalCinematic(), cancellationToken: ct);

                // Atomic commit — all-or-nothing. (Camera SnapTo is intentionally NOT reversed on
                // rollback — the dock is a legitimate camera position.)
                try
                {
                    cameraFollow.SnapTo(binder.DockedShipWorldPos());
                    binder.ArmDockedFleetArrivalCinematic();
                    EnterCinematicMode();
                    armedForMq1 = true;
#if UNITY_EDITOR
                    CommittedCount++;
                    LastDockSnapPos = binder.DockedShipWorldPos();
#endif
                }
                catch (Exception e)
                {
                    RollbackCommit();
                    Debug.LogError(
                        $"[HomesteadMq1ArrivalCinematicRunner] commit failed, rolled back: {e}");
                }
            }
            finally
            {
                // On EVERY path (bail / cancel / commit / rollback) — else the gate hangs forever.
                MarkReadyOnce();
            }
        }

        // Post-reveal: cinematic mode is already active (entered pre-reveal); drive the slide and
        // always exit mode (finally) so input releases + the deferred HUD is created regardless of
        // success/exception/cancel.
        public async UniTask PlayAsync(CancellationToken ct)
        {
#if UNITY_EDITOR
            PlayedCount++;
            float playT0 = UnityEngine.Time.realtimeSinceStartup;
#endif
            try
            {
                // Skip button: opt-in via tutorialConfig.MainQuest1SkipButtonVisibility (default
                // true). Shown for the WHOLE slide window; its click force-ends the cinematic via
                // the SUCCESS path (instant dock + start dialogue). The overlay is its own
                // UIDocument, so it receives the click even though the 6 gameplay input blockers are
                // locked. Hidden again in the finally below (skip / natural / cancel / scene exit).
                if (tutorialConfig.MainQuest1SkipButtonVisibility && skipOverlay != null)
                {
                    skipOverlay.Show(OnSkipRequested);
                }

                // Slide-in window = tutorialConfig.MainQuest1ShipArrivalSeconds (default 3s — the
                // user's "screen-load to docked" target), NOT the real arrival's 20s. The ship
                // moves at the SAME fixed homestead cruise speed (config.ShipSpeed) with the SAME
                // decel zone (config.ShipDecelerationSeconds) as a real arrival — only the cruise
                // length is shorter — so the docking looks identical, just reached sooner. Settle
                // hold reuses config.ShipDockHoldSeconds.
                await binder.PlayDockedFleetArrivalCinematicAsync(
                    tutorialConfig.MainQuest1ShipArrivalSeconds, config.ShipDockHoldSeconds, ct);
            }
            finally
            {
                // Hide the skip button on EVERY exit (skip resolves the awaiter above and returns
                // here; natural completion / cancel / exception likewise) so it never lingers past
                // the cinematic. Done before ExitCinematicMode for symmetry with Show().
                if (skipOverlay != null)
                {
                    skipOverlay.Hide();
                }
                ExitCinematicMode();
#if UNITY_EDITOR
                LastPlayDurationSec = UnityEngine.Time.realtimeSinceStartup - playT0;
#endif
            }
        }

        // Scene unload (scope teardown). Leak-proof regardless of state: release input + HUD and
        // the readiness token. The in-flight binder play is cancelled via the service CTS
        // (OnHomesteadSceneExited) → ForceEndCinematicToDocked, not here.
        public void Dispose()
        {
            ExitCinematicMode();
            MarkReadyOnce();
        }

        // Quest-state-only gate for the pre-reveal bail (no dock/fleet check — see
        // PrepareBeforeRevealAsync). MainQuest is non-null before reveal on the login path.
        private bool IsMq1ReadyQuestState()
        {
            return trackStore.MainQuest is { } q
                && q.No.Value == MainQuestNos.FleetArrival
                && q.State == EQuestState.Ready
                && !q.Rewarded;
        }

        // Full predicate: quest-state AND the dock resolved + fleet docked at home. Used by CanPlay
        // (the step's gate) where, post-reveal, the dock is resolved.
        private bool ShouldPlayMq1Cinematic()
        {
            return IsMq1ReadyQuestState() && binder.CanPlayDockedFleetArrivalCinematic();
        }

        // Skip-button click handler. Force-ends the cinematic via the SUCCESS path: instant dock
        // (binder.ForceEndCinematicAsSuccess → SetDocked + TrySetResult), which resolves the awaiter
        // inside PlayAsync so it returns normally — its finally then hides the overlay AND releases
        // all 6 input blockers (ExitCinematicMode), exactly mirroring the natural-completion
        // cleanup. The pipeline proceeds and MainQuestFlowService.OpenStartDialogue() opens the
        // start dialogue. No separate input-release here: routing through PlayAsync's existing
        // finally is the single source of truth for blocker release.
        private void OnSkipRequested()
        {
            binder.ForceEndCinematicAsSuccess();
        }

        // Maximum input lock (decision #6): movement + camera auto-follow suppress + shortcuts +
        // world tap + zoom + user drag-pan, all under one key, plus mark the cinematic active
        // (defers the HUD via Option A). CameraDragForce only suppresses auto-follow; CameraPan
        // is the one that actually blocks the user grabbing and dragging the camera — without it
        // the dock-pinned camera was still draggable mid-cinematic.
        private void EnterCinematicMode()
        {
            input.SetMovementBlocker(CinematicBlockerKey, true);
            input.SetCameraDragForce(CinematicBlockerKey, true);
            input.SetShortcutBlocker(CinematicBlockerKey, true);
            input.SetWorldInteractionBlocker(CinematicBlockerKey, true);
            input.SetCameraZoomBlocker(CinematicBlockerKey, true);
            input.SetCameraPanBlocker(CinematicBlockerKey, true);
            cinematicState.SetActive(true);
        }

        // Releases all six blockers and clears the cinematic flag (which triggers the deferred
        // CreatePersistentHud on the IsActive false-edge). Idempotent — safe to call repeatedly.
        private void ExitCinematicMode()
        {
            input.SetMovementBlocker(CinematicBlockerKey, false);
            input.SetCameraDragForce(CinematicBlockerKey, false);
            input.SetShortcutBlocker(CinematicBlockerKey, false);
            input.SetWorldInteractionBlocker(CinematicBlockerKey, false);
            input.SetCameraZoomBlocker(CinematicBlockerKey, false);
            input.SetCameraPanBlocker(CinematicBlockerKey, false);
            cinematicState.SetActive(false);
        }

        // Undo the whole atomic commit on a mid-commit throw: ship back to Docked (the fleet IS
        // home), release every input key, clear IsActive, drop the armed latch.
        private void RollbackCommit()
        {
            binder.DisarmCinematic();
            ExitCinematicMode();
            armedForMq1 = false;
        }

        // Releases the readiness token exactly once (mirrors the binder's pattern). Guarded so the
        // multiple call sites (PrepareBeforeRevealAsync.finally, Dispose) cannot double-release.
        private void MarkReadyOnce()
        {
            if (readinessMarked)
            {
                return;
            }
            readinessMarked = true;
            gate?.MarkReady(readinessToken);
        }
    }
}
