using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Backend;
using FS1.Cms;
using FS1.Game.Port;
using FS1.Game.World.Homestead;
using FS1.Models;
using FS1.Models.Application;
using FS1.Models.Application.Presentation;
using FS1.Network;
using FS1.Network.Core;
using FS1.Network.Errors;
using FS1.Network.L2C;
using UnityEditor;
using UnityEngine;

namespace FS1.Editor.Diagnostics
{
    // Deterministic, pure-C# diagnostics for the MQ3-final (port reward claim) + MQ4 (여관 입장)
    // guided steps and the MainQuestFlowService scene-key generalization. The new steps are
    // single-stage copies of Mq3SailPresentationStep that read ONLY the track store, so they drive
    // RunGuideLoopAsync(ct) directly against REAL App States (TutorialGuideState /
    // GameplayInputBlockState) + a tiny fake ITrackStore — proving CanRun gating, the all-6 blocker
    // profile, the terminal conditions, and leak-proof cleanup WITHOUT play mode. It also unit-tests
    // the activeSceneKey matching-key clear in MainQuestFlowService (additive Ocean→Port overlap).
    //
    // What play mode must still verify (E2E): the overlay mask/highlight rendering over the
    // PortHudView UIDocument (port-hud__building--inn resolve), the real claim/inn click chain, and
    // the full arrive→PortScene→claim→400→inn sequence through the live MainQuestFlowService.
    //
    // Fire: Unity menu "FS1/Test/Run Mq4 Port Tutorial Diagnostics". Result logged as
    // "=== RunMq4PortTutorialDiagnostics: N passed, M failed ===" and stashed in EditorPrefs.
    public static class RunMq4PortTutorialDiagnostics
    {
        private const string PassedKey = "mq4port_passed";
        private const string FailedKey = "mq4port_failed";
        private const int WaitTimeoutMs = 4000;

        private sealed class FakeTrackStore : ITrackStore
        {
            public MainQuest MainQuest { get; set; }
            public IReadOnlyList<PlayTrack> PlayTracks { get; } = new List<PlayTrack>();
            public int DailyResetTimer => 0;
            public int ActiveQuestProgress { get; set; }
            public int GetNonAccumulatingValue(ETrackingType type, int cond1, int cond2) => 0;
            public bool IsActiveMainQuestAutoFinishCompletable => false;
            public event Action Loaded { add { } remove { } }
            public event Action MainQuestChanged { add { } remove { } }
            public event Action ProgressChanged { add { } remove { } }
        }

        // Settable inn-open state for the MQ5 multi-stage resolution test.
        private sealed class FakeUiViewState : IReadOnlyUiViewState
        {
            public bool InnOpen;
            public bool IsOpen(EUiView key) => key == EUiView.Inn && InnOpen;
            public event Action Changed { add { } remove { } }
        }

        // Inert track backend for the MainQuestFlowService ordering test — the tested paths
        // (OnSceneReady/OnSceneExited with MainQuest == null) never invoke it.
        private sealed class FakeTrackBackend : ITrackBackend
        {
            public UniTask<NetworkResponse<TrackMainQuestAccept>> AcceptMainQuestAsync(
                MainQuestNo mainQuestNo,
                Action<TrackMainQuestAccept> onSuccess = null,
                Action<Proto> onError = null)
                => UniTask.FromResult<NetworkResponse<TrackMainQuestAccept>>(default);

            public UniTask<NetworkResponse<TrackMainQuestReward>> RewardMainQuestAsync(
                Action<TrackMainQuestReward> onSuccess = null,
                Action<Proto> onError = null)
                => UniTask.FromResult<NetworkResponse<TrackMainQuestReward>>(default);

            public UniTask<NetworkResponse<TrackMainQuestComplete>> CompleteMainQuestAsync(
                MainQuestNo mainQuestNo,
                Action<TrackMainQuestComplete> onSuccess = null,
                Action<Proto> onError = null)
                => UniTask.FromResult<NetworkResponse<TrackMainQuestComplete>>(default);
        }

        private static MainQuest Quest(int no, EQuestState state, bool rewarded)
        {
            return new MainQuest
            {
                No = new MainQuestNo(no),
                State = state,
                Rewarded = rewarded,
            };
        }

        private static bool AllBlockers(GameplayInputBlockState input, bool expected)
        {
            return input.IsMovementBlocked.Value == expected
                && input.IsCameraDragForced.Value == expected
                && input.IsShortcutBlocked.Value == expected
                && input.IsWorldInteractionBlocked.Value == expected
                && input.IsCameraZoomBlocked.Value == expected
                && input.IsCameraPanBlocked.Value == expected;
        }

        private static QuestPresentationRequest Req(
            int no, QuestPresentationTrigger trig, string scene)
        {
            return new QuestPresentationRequest(new MainQuestNo(no), trig, scene);
        }

        [MenuItem("FS1/Test/Run Mq4 Port Tutorial Diagnostics")]
        public static void RunAllTests()
        {
            RunAllTestsAsync().Forget();
        }

        private static async UniTaskVoid RunAllTestsAsync()
        {
            Debug.Log("=== RunMq4PortTutorialDiagnostics 시작 ===");
            EditorPrefs.DeleteKey(PassedKey);
            EditorPrefs.DeleteKey(FailedKey);

            int passed = 0;
            int failed = 0;

            // 1. MQ3 port-claim CanRun matrix.
            await Run("MQ3 port-claim CanRun matrix", async () =>
            {
                await UniTask.CompletedTask;
                var track = new FakeTrackStore { MainQuest = Quest(MainQuestNos.SailToPort, EQuestState.InProgress, false) };
                var step = new Mq3PortClaimPresentationStep(
                    new QuestPresentationPipeline(), new TutorialGuideState(),
                    new GameplayInputBlockState(), track);

                if (!step.CanRun(Req(MainQuestNos.SailToPort, QuestPresentationTrigger.AfterStartDialogue, SceneKey.Port)))
                {
                    throw new Exception("InProgress MQ3 + AfterStartDialogue + Port should run.");
                }
                track.MainQuest.State = EQuestState.Ready;
                if (!step.CanRun(Req(MainQuestNos.SailToPort, QuestPresentationTrigger.AfterStartDialogue, SceneKey.Port)))
                {
                    throw new Exception("Ready MQ3 (accept in flight) should also run.");
                }
                if (step.CanRun(Req(MainQuestNos.SailToPort, QuestPresentationTrigger.BeforeStartDialogue, SceneKey.Port)))
                {
                    throw new Exception("wrong trigger must not run.");
                }
                if (step.CanRun(Req(MainQuestNos.SailToPort, QuestPresentationTrigger.AfterStartDialogue, SceneKey.Homestead)))
                {
                    throw new Exception("wrong scene (Homestead) must not run.");
                }
                if (step.CanRun(Req(MainQuestNos.EnterInn, QuestPresentationTrigger.AfterStartDialogue, SceneKey.Port)))
                {
                    throw new Exception("wrong quest (MQ4) must not run.");
                }
                track.MainQuest.Rewarded = true;
                if (step.CanRun(Req(MainQuestNos.SailToPort, QuestPresentationTrigger.AfterStartDialogue, SceneKey.Port)))
                {
                    throw new Exception("rewarded MQ3 must not run.");
                }
            }, () => passed++, () => failed++);

            // 2. MQ3 port-claim happy path: ClaimReward stage + all-6 blockers; claim → terminate.
            await Run("MQ3 port-claim ClaimReward stage + terminate on Rewarded", async () =>
            {
                var track = new FakeTrackStore { MainQuest = Quest(MainQuestNos.SailToPort, EQuestState.InProgress, false) };
                var guide = new TutorialGuideState();
                var input = new GameplayInputBlockState();
                var step = new Mq3PortClaimPresentationStep(
                    new QuestPresentationPipeline(), guide, input, track);
                using var cts = new CancellationTokenSource();
                UniTask loop = step.RunGuideLoopAsync(cts.Token);

                if (guide.Stage.Value != TutorialGuideStage.PortClaimReward)
                {
                    throw new Exception($"stage != PortClaimReward: {guide.Stage.Value}");
                }
                if (!AllBlockers(input, true))
                {
                    throw new Exception("PortClaimReward must hold all 6 blockers.");
                }
                // Claim → server flips Rewarded=true → IsQuestActive false → terminate.
                track.MainQuest = Quest(MainQuestNos.SailToPort, EQuestState.InProgress, true);
                if (!await WaitForAsync(() => guide.Stage.Value == TutorialGuideStage.None))
                {
                    throw new Exception("claim (Rewarded) did not finish the guide.");
                }
                await loop;
                if (!AllBlockers(input, false))
                {
                    throw new Exception("blockers must all release on terminate.");
                }
            }, () => passed++, () => failed++);

            // 3. MQ4 inn CanRun matrix.
            await Run("MQ4 inn CanRun matrix", async () =>
            {
                await UniTask.CompletedTask;
                var track = new FakeTrackStore { MainQuest = Quest(MainQuestNos.EnterInn, EQuestState.InProgress, false) };
                var step = new Mq4EnterInnPresentationStep(
                    new QuestPresentationPipeline(), new TutorialGuideState(),
                    new GameplayInputBlockState(), track);

                if (!step.CanRun(Req(MainQuestNos.EnterInn, QuestPresentationTrigger.AfterStartDialogue, SceneKey.Port)))
                {
                    throw new Exception("InProgress MQ4 + AfterStartDialogue + Port should run.");
                }
                if (step.CanRun(Req(MainQuestNos.EnterInn, QuestPresentationTrigger.AfterStartDialogue, SceneKey.Homestead)))
                {
                    throw new Exception("MQ4 inn must not run in Homestead (that is the return-to-port step).");
                }
                if (step.CanRun(Req(MainQuestNos.SailToPort, QuestPresentationTrigger.AfterStartDialogue, SceneKey.Port)))
                {
                    throw new Exception("wrong quest (MQ3) must not run.");
                }
            }, () => passed++, () => failed++);

            // 4. MQ4 inn happy path: InnButton stage + all-6 blockers; inn entered (auto-finish
            //    advances off MQ4) → terminate.
            await Run("MQ4 inn InnButton stage + terminate on inn-entry", async () =>
            {
                var track = new FakeTrackStore { MainQuest = Quest(MainQuestNos.EnterInn, EQuestState.InProgress, false) };
                var guide = new TutorialGuideState();
                var input = new GameplayInputBlockState();
                var step = new Mq4EnterInnPresentationStep(
                    new QuestPresentationPipeline(), guide, input, track);
                using var cts = new CancellationTokenSource();
                UniTask loop = step.RunGuideLoopAsync(cts.Token);

                if (guide.Stage.Value != TutorialGuideStage.InnButton)
                {
                    throw new Exception($"stage != InnButton: {guide.Stage.Value}");
                }
                if (!AllBlockers(input, true))
                {
                    throw new Exception("InnButton must hold all 6 blockers.");
                }
                // Inn entered → EnterInn auto-finish advances to the next quest (MQ5).
                track.MainQuest = Quest(5, EQuestState.Ready, false);
                if (!await WaitForAsync(() => guide.Stage.Value == TutorialGuideStage.None))
                {
                    throw new Exception("inn-entry (quest advance) did not finish the guide.");
                }
                await loop;
                if (!AllBlockers(input, false))
                {
                    throw new Exception("blockers must all release on terminate.");
                }
            }, () => passed++, () => failed++);

            // 5. Inn-quest return-to-port (Homestead) — fires for BOTH MQ4 and MQ5 + SailButton + cancel.
            await Run("inn-quest return-to-port: Homestead CanRun (MQ4+MQ5) + SailButton + cancel", async () =>
            {
                var track = new FakeTrackStore { MainQuest = Quest(MainQuestNos.EnterInn, EQuestState.InProgress, false) };
                var guide = new TutorialGuideState();
                var input = new GameplayInputBlockState();
                var step = new InnQuestReturnToPortPresentationStep(
                    new QuestPresentationPipeline(), guide, input, track);

                if (!step.CanRun(Req(MainQuestNos.EnterInn, QuestPresentationTrigger.AfterStartDialogue, SceneKey.Homestead)))
                {
                    throw new Exception("InProgress MQ4 + AfterStartDialogue + Homestead should run.");
                }
                // MQ5 also returns to port via the same step.
                track.MainQuest = Quest(MainQuestNos.HireCrew, EQuestState.InProgress, false);
                if (!step.CanRun(Req(MainQuestNos.HireCrew, QuestPresentationTrigger.AfterStartDialogue, SceneKey.Homestead)))
                {
                    throw new Exception("InProgress MQ5 + AfterStartDialogue + Homestead should run.");
                }
                if (step.CanRun(Req(MainQuestNos.HireCrew, QuestPresentationTrigger.AfterStartDialogue, SceneKey.Port)))
                {
                    throw new Exception("return-to-port must not run in Port (that is the inn step).");
                }
                if (step.CanRun(Req(MainQuestNos.SailToPort, QuestPresentationTrigger.AfterStartDialogue, SceneKey.Homestead)))
                {
                    throw new Exception("non-inn quest (MQ3) must not run the inn return-to-port step.");
                }

                var cts = new CancellationTokenSource();
                UniTask loop = step.RunGuideLoopAsync(cts.Token);
                if (guide.Stage.Value != TutorialGuideStage.SailButton)
                {
                    throw new Exception($"stage != SailButton: {guide.Stage.Value}");
                }
                if (!AllBlockers(input, true))
                {
                    throw new Exception("SailButton must hold all 6 blockers.");
                }
                // Scene exit = ct cancel (the ocean-button click unloads Homestead).
                cts.Cancel();
                bool threw = false;
                try
                {
                    await loop;
                }
                catch (OperationCanceledException)
                {
                    threw = true;
                }
                cts.Dispose();
                if (!threw)
                {
                    throw new Exception("cancel must surface OperationCanceledException.");
                }
                if (!AllBlockers(input, false) || guide.Stage.Value != TutorialGuideStage.None)
                {
                    throw new Exception("cancel leaked state.");
                }
            }, () => passed++, () => failed++);

            // 5b. MQ5 hire-crew multi-stage self-healing: (hired, innOpen) → stage.
            await Run("MQ5 hire-crew: (hired,innOpen) stage resolution + terminate", async () =>
            {
                var track = new FakeTrackStore
                {
                    MainQuest = Quest(MainQuestNos.HireCrew, EQuestState.InProgress, false),
                    ActiveQuestProgress = 0, // not hired
                };
                var ui = new FakeUiViewState { InnOpen = true };
                var guide = new TutorialGuideState();
                var input = new GameplayInputBlockState();
                var step = new Mq5HireCrewPresentationStep(
                    new QuestPresentationPipeline(), guide, input, ui, track, cms: null);

                if (!step.CanRun(Req(MainQuestNos.HireCrew, QuestPresentationTrigger.AfterStartDialogue, SceneKey.Port)))
                {
                    throw new Exception("InProgress MQ5 + AfterStartDialogue + Port should run.");
                }

                using var cts = new CancellationTokenSource();
                UniTask loop = step.RunGuideLoopAsync(1, cts.Token); // QuestCount = 1

                // not hired + inn open → HireButton.
                if (!await WaitForAsync(() => guide.Stage.Value == TutorialGuideStage.HireButton))
                {
                    throw new Exception($"not-hired + inn-open must be HireButton, got {guide.Stage.Value}");
                }
                if (!AllBlockers(input, true))
                {
                    throw new Exception("HireButton must hold all 6 blockers.");
                }
                // not hired + inn closed → InnButton (re-open inn).
                ui.InnOpen = false;
                if (!await WaitForAsync(() => guide.Stage.Value == TutorialGuideStage.InnButton))
                {
                    throw new Exception($"not-hired + inn-closed must be InnButton, got {guide.Stage.Value}");
                }
                // hired + inn open → InnPopupClose.
                track.ActiveQuestProgress = 1;
                ui.InnOpen = true;
                if (!await WaitForAsync(() => guide.Stage.Value == TutorialGuideStage.InnPopupClose))
                {
                    throw new Exception($"hired + inn-open must be InnPopupClose, got {guide.Stage.Value}");
                }
                // hired + inn closed → PortClaimReward (claim at quest section).
                ui.InnOpen = false;
                if (!await WaitForAsync(() => guide.Stage.Value == TutorialGuideStage.PortClaimReward))
                {
                    throw new Exception($"hired + inn-closed must be PortClaimReward, got {guide.Stage.Value}");
                }
                // Claim → MQ5 Rewarded → terminate.
                track.MainQuest = Quest(MainQuestNos.HireCrew, EQuestState.InProgress, true);
                if (!await WaitForAsync(() => guide.Stage.Value == TutorialGuideStage.None))
                {
                    throw new Exception("claim (Rewarded) did not finish the MQ5 guide.");
                }
                await loop;
                if (!AllBlockers(input, false))
                {
                    throw new Exception("blockers must all release on terminate.");
                }
            }, () => passed++, () => failed++);

            // 6. Component 1 regression: the existing Mq3SailPresentationStep re-fires on Homestead
            //    re-entry in the post-ArrivePort reward-claimable sub-state (MQ3 stays InProgress,
            //    not Rewarded — the server never writes Complete for a tracked quest).
            await Run("Component 1: Mq3SailPresentationStep CanRun in post-ArrivePort sub-state", async () =>
            {
                await UniTask.CompletedTask;
                var track = new FakeTrackStore { MainQuest = Quest(MainQuestNos.SailToPort, EQuestState.InProgress, false) };
                var step = new Mq3SailPresentationStep(
                    new QuestPresentationPipeline(), new TutorialGuideState(),
                    new GameplayInputBlockState(), track);
                if (!step.CanRun(Req(MainQuestNos.SailToPort, QuestPresentationTrigger.AfterStartDialogue, SceneKey.Homestead)))
                {
                    throw new Exception("MQ3 InProgress-unrewarded must re-fire the Homestead sail step.");
                }
                track.MainQuest.Rewarded = true;
                if (step.CanRun(Req(MainQuestNos.SailToPort, QuestPresentationTrigger.AfterStartDialogue, SceneKey.Homestead)))
                {
                    throw new Exception("once Rewarded the recovery must stop firing.");
                }
            }, () => passed++, () => failed++);

            // 7. MainQuestFlowService additive-overlap: the single activeSceneKey field is cleared
            //    ONLY by the matching exiting key, so an Ocean→Port swap (OnSceneReady(Port) BEFORE
            //    OnSceneExited(Ocean)) leaves activeSceneKey == "Port".
            await Run("MainQuestFlowService activeSceneKey matching-key clear", async () =>
            {
                await UniTask.CompletedTask;
                var service = new MainQuestFlowService(
                    new FakeTrackStore { MainQuest = null }, new FakeTrackBackend(),
                    cms: null, dialogueService: null, new QuestPresentationPipeline(),
                    new QuestHudSectionState(), new RewardPresentationState());

                FieldInfo field = typeof(MainQuestFlowService).GetField(
                    "activeSceneKey", BindingFlags.NonPublic | BindingFlags.Instance);
                string Active() => (string)field.GetValue(service);

                // Ocean→Port additive swap: incoming (Port) marks ready BEFORE outgoing (Ocean) exits.
                service.OnSceneReady(SceneKey.Ocean);
                service.OnSceneReady(SceneKey.Port);
                service.OnSceneExited(SceneKey.Ocean);
                if (Active() != SceneKey.Port)
                {
                    throw new Exception($"Ocean exit must NOT null the incoming Port key, got: {Active()}");
                }
                // Matching exit clears it.
                service.OnSceneExited(SceneKey.Port);
                if (Active() != null)
                {
                    throw new Exception($"matching Port exit must clear activeSceneKey, got: {Active()}");
                }
                // A non-matching exit while a different scene is active is a no-op.
                service.OnSceneReady(SceneKey.Homestead);
                service.OnSceneExited(SceneKey.Ocean);
                if (Active() != SceneKey.Homestead)
                {
                    throw new Exception($"non-matching exit must not clear active key, got: {Active()}");
                }
                service.Dispose();
            }, () => passed++, () => failed++);

            string summary = $"=== RunMq4PortTutorialDiagnostics: {passed} passed, {failed} failed ===";
            Debug.Log(summary);
            EditorPrefs.SetInt(PassedKey, passed);
            EditorPrefs.SetInt(FailedKey, failed);
        }

        private static async UniTask<bool> WaitForAsync(Func<bool> condition)
        {
            using var cts = new CancellationTokenSource();
            UniTask wait = UniTask.WaitUntil(condition, cancellationToken: cts.Token);
            UniTask timeout = UniTask.Delay(
                WaitTimeoutMs, DelayType.Realtime, cancellationToken: cts.Token);
            int winner = await UniTask.WhenAny(wait, timeout);
            cts.Cancel();
            return winner == 0;
        }

        private static async UniTask Run(
            string name, Func<UniTask> body, Action onPass, Action onFail)
        {
            try
            {
                await body();
                onPass();
                Debug.Log("✓ " + name);
            }
            catch (Exception e)
            {
                onFail();
                Debug.LogError("✗ " + name + " → " + e.Message + "\n" + e.StackTrace);
            }
        }
    }
}
