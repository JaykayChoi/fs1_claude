using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Backend;
using FS1.Cms;
using FS1.Game.Ocean;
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
    // Deterministic, pure-C# diagnostics for the PORT-CHAIN guided steps (MQ5-final port claim, MQ6
    // 여관 입장, MQ7 동료 고용, MQ8 목재 구매, MQ9 정착지로 이동 — Port/Ocean/Homestead halves) plus the
    // shared ForeignPortReturnPresentationStep and the MainQuestFlowService scene-key generalization.
    // The steps read ONLY App-State caches (a fake ITrackStore / IReadOnlyUiViewState / IFleetStore),
    // so they drive RunGuideLoopAsync(...) directly against REAL App States (TutorialGuideState /
    // GameplayInputBlockState) — proving CanRun gating, the live (state)→stage resolution, the all-6
    // blocker profile, the terminal conditions, and leak-proof cleanup WITHOUT play mode. It also
    // unit-tests the activeSceneKey matching-key clear in MainQuestFlowService (additive overlap).
    //
    // What play mode must still verify (E2E): the overlay mask/highlight rendering over the real
    // UIDocuments (교역소/수량/확인 popups, port-hud buttons, 귀항), the click chains, the HasCargo /
    // ArrivePort recompute on a real buy / arrival, and the full scene sequences through the live
    // MainQuestFlowService (incl. MQ9's no-dialogue fire-on-Ready trigger + the 귀항 fast travel).
    //
    // Fire: Unity menu "FS1/Test/Run Port Tutorial Diagnostics". Result logged as
    // "=== RunPortTutorialDiagnostics: N passed, M failed ===" and stashed in EditorPrefs.
    public static class RunPortTutorialDiagnostics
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

        // Settable popup-open state for the MQ7/MQ8/MQ9 multi-stage resolution tests.
        private sealed class FakeUiViewState : IReadOnlyUiViewState
        {
            public bool InnOpen;
            public bool MarketOpen;
            public bool ItemQuantityOpen;
            public bool ConfirmPopupOpen;

            public bool IsOpen(EUiView key)
            {
                switch (key)
                {
                    case EUiView.Inn: return InnOpen;
                    case EUiView.Market: return MarketOpen;
                    case EUiView.ItemQuantity: return ItemQuantityOpen;
                    case EUiView.ConfirmPopup: return ConfirmPopupOpen;
                    default: return false;
                }
            }

            public event Action Changed { add { } remove { } }
        }

        // Inert fleet store for the MQ9 Ocean resolution test. FirstFleet stays null, so
        // IsAtOrEnRouteToHomeDock is false (no FleetTraveling) — the test exercises the
        // ReturnHomeButton / ReturnHomeConfirm sub-states (the FleetTraveling dock-proximity math is
        // the MQ5 mechanism, covered by the MQ5 Ocean diagnostics).
        private sealed class FakeFleetStore : IFleetStore
        {
            public IReadOnlyList<Fleet> Fleets { get; } = new List<Fleet>();
            public Fleet FirstFleet => null;
            public IReadOnlyList<Ship> Ships { get; } = new List<Ship>();
            public FS1.Network.Shipyard Shipyard => null;
            public event Action Loaded { add { } remove { } }
            public event Action FleetTargetUpdated { add { } remove { } }
            public event Action<FleetWaypoints> FleetPathReceived { add { } remove { } }
            public event Action ShipUpdated { add { } remove { } }
            public event Action ShipyardChanged { add { } remove { } }
            public event Action FleetCargoChanged { add { } remove { } }
            public void Clear() { }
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

        [MenuItem("FS1/Test/Run Port Tutorial Diagnostics")]
        public static void RunAllTests()
        {
            RunAllTestsAsync().Forget();
        }

        private static async UniTaskVoid RunAllTestsAsync()
        {
            Debug.Log("=== RunPortTutorialDiagnostics 시작 ===");
            EditorPrefs.DeleteKey(PassedKey);
            EditorPrefs.DeleteKey(FailedKey);

            int passed = 0;
            int failed = 0;

            // 1. MQ5 port-claim CanRun matrix.
            await Run("MQ5 port-claim CanRun matrix", async () =>
            {
                await UniTask.CompletedTask;
                var track = new FakeTrackStore { MainQuest = Quest(MainQuestNos.SailToPort, EQuestState.InProgress, false) };
                var step = new Mq5PortClaimPresentationStep(
                    new QuestPresentationPipeline(), new TutorialGuideState(),
                    new GameplayInputBlockState(), track);

                if (!step.CanRun(Req(MainQuestNos.SailToPort, QuestPresentationTrigger.AfterStartDialogue, SceneKey.Port)))
                {
                    throw new Exception("InProgress MQ5 + AfterStartDialogue + Port should run.");
                }
                track.MainQuest.State = EQuestState.Ready;
                if (!step.CanRun(Req(MainQuestNos.SailToPort, QuestPresentationTrigger.AfterStartDialogue, SceneKey.Port)))
                {
                    throw new Exception("Ready MQ5 (accept in flight) should also run.");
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
                    throw new Exception("wrong quest (MQ6) must not run.");
                }
                track.MainQuest.Rewarded = true;
                if (step.CanRun(Req(MainQuestNos.SailToPort, QuestPresentationTrigger.AfterStartDialogue, SceneKey.Port)))
                {
                    throw new Exception("rewarded MQ5 must not run.");
                }
            }, () => passed++, () => failed++);

            // 2. MQ5 port-claim happy path: ClaimReward stage + all-6 blockers; claim → terminate.
            await Run("MQ5 port-claim ClaimReward stage + terminate on Rewarded", async () =>
            {
                var track = new FakeTrackStore { MainQuest = Quest(MainQuestNos.SailToPort, EQuestState.InProgress, false) };
                var guide = new TutorialGuideState();
                var input = new GameplayInputBlockState();
                var step = new Mq5PortClaimPresentationStep(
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

            // 3. MQ6 inn CanRun matrix.
            await Run("MQ6 inn CanRun matrix", async () =>
            {
                await UniTask.CompletedTask;
                var track = new FakeTrackStore { MainQuest = Quest(MainQuestNos.EnterInn, EQuestState.InProgress, false) };
                var step = new Mq6EnterInnPresentationStep(
                    new QuestPresentationPipeline(), new TutorialGuideState(),
                    new GameplayInputBlockState(), track);

                if (!step.CanRun(Req(MainQuestNos.EnterInn, QuestPresentationTrigger.AfterStartDialogue, SceneKey.Port)))
                {
                    throw new Exception("InProgress MQ6 + AfterStartDialogue + Port should run.");
                }
                if (step.CanRun(Req(MainQuestNos.EnterInn, QuestPresentationTrigger.AfterStartDialogue, SceneKey.Homestead)))
                {
                    throw new Exception("MQ6 inn must not run in Homestead (that is the return-to-port step).");
                }
                if (step.CanRun(Req(MainQuestNos.SailToPort, QuestPresentationTrigger.AfterStartDialogue, SceneKey.Port)))
                {
                    throw new Exception("wrong quest (MQ5) must not run.");
                }
            }, () => passed++, () => failed++);

            // 4. MQ6 inn happy path: InnButton stage + all-6 blockers; inn entered (auto-finish
            //    advances off MQ6) → terminate.
            await Run("MQ6 inn InnButton stage + terminate on inn-entry", async () =>
            {
                var track = new FakeTrackStore { MainQuest = Quest(MainQuestNos.EnterInn, EQuestState.InProgress, false) };
                var guide = new TutorialGuideState();
                var input = new GameplayInputBlockState();
                var step = new Mq6EnterInnPresentationStep(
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
                // Inn entered → EnterInn auto-finish advances to the next quest (MQ7 hire-crew).
                track.MainQuest = Quest(MainQuestNos.HireCrew, EQuestState.Ready, false);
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

            // 5. Foreign-port return (Homestead) — fires for MQ6, MQ7 AND MQ8 + SailButton + cancel.
            await Run("foreign-port return: Homestead CanRun (MQ6+MQ7+MQ8) + SailButton + cancel", async () =>
            {
                var track = new FakeTrackStore { MainQuest = Quest(MainQuestNos.EnterInn, EQuestState.InProgress, false) };
                var guide = new TutorialGuideState();
                var input = new GameplayInputBlockState();
                var step = new ForeignPortReturnPresentationStep(
                    new QuestPresentationPipeline(), guide, input, track,
                    new FS1.Models.Application.FriendVisitState());

                if (!step.CanRun(Req(MainQuestNos.EnterInn, QuestPresentationTrigger.AfterStartDialogue, SceneKey.Homestead)))
                {
                    throw new Exception("InProgress MQ6 + AfterStartDialogue + Homestead should run.");
                }
                // MQ7 also returns to the foreign port via the same step.
                track.MainQuest = Quest(MainQuestNos.HireCrew, EQuestState.InProgress, false);
                if (!step.CanRun(Req(MainQuestNos.HireCrew, QuestPresentationTrigger.AfterStartDialogue, SceneKey.Homestead)))
                {
                    throw new Exception("InProgress MQ7 + AfterStartDialogue + Homestead should run.");
                }
                // MQ8 (목재 구매) too.
                track.MainQuest = Quest(MainQuestNos.BuyCargo, EQuestState.InProgress, false);
                if (!step.CanRun(Req(MainQuestNos.BuyCargo, QuestPresentationTrigger.AfterStartDialogue, SceneKey.Homestead)))
                {
                    throw new Exception("InProgress MQ8 + AfterStartDialogue + Homestead should run.");
                }
                if (step.CanRun(Req(MainQuestNos.BuyCargo, QuestPresentationTrigger.AfterStartDialogue, SceneKey.Port)))
                {
                    throw new Exception("foreign-port return must not run in Port (that is the port step).");
                }
                if (step.CanRun(Req(MainQuestNos.SailToPort, QuestPresentationTrigger.AfterStartDialogue, SceneKey.Homestead)))
                {
                    throw new Exception("non-foreign-port quest (MQ5) must not run this step.");
                }
                // MQ9 (정착지로 이동) has its OWN Homestead step, not this one.
                if (step.CanRun(Req(MainQuestNos.FastTravelMq9, QuestPresentationTrigger.AfterStartDialogue, SceneKey.Homestead)))
                {
                    throw new Exception("MQ9 must NOT run the foreign-port return step.");
                }
                track.MainQuest = Quest(MainQuestNos.EnterInn, EQuestState.InProgress, false);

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

            // 5b. MQ7 hire-crew multi-stage self-healing: (hired, innOpen) → stage.
            await Run("MQ7 hire-crew: (hired,innOpen) stage resolution + terminate", async () =>
            {
                var track = new FakeTrackStore
                {
                    MainQuest = Quest(MainQuestNos.HireCrew, EQuestState.InProgress, false),
                    ActiveQuestProgress = 0, // not hired
                };
                var ui = new FakeUiViewState { InnOpen = true };
                var guide = new TutorialGuideState();
                var input = new GameplayInputBlockState();
                var step = new Mq7HireCrewPresentationStep(
                    new QuestPresentationPipeline(), guide, input, ui, track, cms: null);

                if (!step.CanRun(Req(MainQuestNos.HireCrew, QuestPresentationTrigger.AfterStartDialogue, SceneKey.Port)))
                {
                    throw new Exception("InProgress MQ7 + AfterStartDialogue + Port should run.");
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
                // Claim → MQ7 Rewarded → terminate.
                track.MainQuest = Quest(MainQuestNos.HireCrew, EQuestState.InProgress, true);
                if (!await WaitForAsync(() => guide.Stage.Value == TutorialGuideStage.None))
                {
                    throw new Exception("claim (Rewarded) did not finish the MQ7 guide.");
                }
                await loop;
                if (!AllBlockers(input, false))
                {
                    throw new Exception("blockers must all release on terminate.");
                }
            }, () => passed++, () => failed++);

            // 6. Component 1 regression: the existing Mq5SailPresentationStep re-fires on Homestead
            //    re-entry in the post-ArrivePort reward-claimable sub-state (MQ5 stays InProgress,
            //    not Rewarded — the server never writes Complete for a tracked quest).
            await Run("Component 1: Mq5SailPresentationStep CanRun in post-ArrivePort sub-state", async () =>
            {
                await UniTask.CompletedTask;
                var track = new FakeTrackStore { MainQuest = Quest(MainQuestNos.SailToPort, EQuestState.InProgress, false) };
                var step = new Mq5SailPresentationStep(
                    new QuestPresentationPipeline(), new TutorialGuideState(),
                    new GameplayInputBlockState(), track,
                    new FS1.Models.Application.FriendVisitState());
                if (!step.CanRun(Req(MainQuestNos.SailToPort, QuestPresentationTrigger.AfterStartDialogue, SceneKey.Homestead)))
                {
                    throw new Exception("MQ5 InProgress-unrewarded must re-fire the Homestead sail step.");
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

            // 8. MQ8 buy-cargo multi-stage self-healing: (bought, marketOpen, qtyOpen) → stage.
            await Run("MQ8 buy-cargo: (bought,marketOpen,qtyOpen) stage resolution + terminate", async () =>
            {
                var track = new FakeTrackStore
                {
                    MainQuest = Quest(MainQuestNos.BuyCargo, EQuestState.InProgress, false),
                    ActiveQuestProgress = 0, // not bought
                };
                var ui = new FakeUiViewState();
                var guide = new TutorialGuideState();
                var input = new GameplayInputBlockState();
                var step = new Mq8BuyCargoPresentationStep(
                    new QuestPresentationPipeline(), guide, input, ui, track, cms: null);

                if (!step.CanRun(Req(MainQuestNos.BuyCargo, QuestPresentationTrigger.AfterStartDialogue, SceneKey.Port)))
                {
                    throw new Exception("InProgress MQ8 + AfterStartDialogue + Port should run.");
                }
                if (step.CanRun(Req(MainQuestNos.BuyCargo, QuestPresentationTrigger.AfterStartDialogue, SceneKey.Homestead)))
                {
                    throw new Exception("MQ8 buy step must not run in Homestead.");
                }

                using var cts = new CancellationTokenSource();
                UniTask loop = step.RunGuideLoopAsync(10, 3122, cts.Token); // QuestCount=10, itemNo=3122

                // not bought + market closed → MarketButton; TargetItemNo published.
                if (!await WaitForAsync(() => guide.Stage.Value == TutorialGuideStage.MarketButton))
                {
                    throw new Exception($"not-bought + market-closed must be MarketButton, got {guide.Stage.Value}");
                }
                if (guide.TargetItemNo.Value != 3122)
                {
                    throw new Exception($"TargetItemNo must be 3122, got {guide.TargetItemNo.Value}");
                }
                if (!AllBlockers(input, true))
                {
                    throw new Exception("MarketButton must hold all 6 blockers.");
                }
                // not bought + market open + qty closed → MarketBuyItem.
                ui.MarketOpen = true;
                if (!await WaitForAsync(() => guide.Stage.Value == TutorialGuideStage.MarketBuyItem))
                {
                    throw new Exception($"not-bought + market-open must be MarketBuyItem, got {guide.Stage.Value}");
                }
                // not bought + qty popup open → MarketQtyConfirm (overlay does ×10/구매).
                ui.ItemQuantityOpen = true;
                if (!await WaitForAsync(() => guide.Stage.Value == TutorialGuideStage.MarketQtyConfirm))
                {
                    throw new Exception($"qty-open must be MarketQtyConfirm, got {guide.Stage.Value}");
                }
                // bought + market still open → MarketPopupClose.
                track.ActiveQuestProgress = 10;
                ui.ItemQuantityOpen = false;
                if (!await WaitForAsync(() => guide.Stage.Value == TutorialGuideStage.MarketPopupClose))
                {
                    throw new Exception($"bought + market-open must be MarketPopupClose, got {guide.Stage.Value}");
                }
                // bought + market closed → PortClaimReward.
                ui.MarketOpen = false;
                if (!await WaitForAsync(() => guide.Stage.Value == TutorialGuideStage.PortClaimReward))
                {
                    throw new Exception($"bought + market-closed must be PortClaimReward, got {guide.Stage.Value}");
                }
                // Claim → MQ8 Rewarded → terminate; TargetItemNo cleared.
                track.MainQuest = Quest(MainQuestNos.BuyCargo, EQuestState.InProgress, true);
                if (!await WaitForAsync(() => guide.Stage.Value == TutorialGuideStage.None))
                {
                    throw new Exception("claim (Rewarded) did not finish the MQ8 guide.");
                }
                await loop;
                if (!AllBlockers(input, false))
                {
                    throw new Exception("blockers must all release on terminate.");
                }
                if (guide.TargetItemNo.Value != 0)
                {
                    throw new Exception("TargetItemNo must reset to 0 on release.");
                }
            }, () => passed++, () => failed++);

            // 9. MQ9 harbor (Port): CanRun + HarborButton + cancel.
            await Run("MQ9 harbor: Port CanRun + HarborButton + cancel", async () =>
            {
                var track = new FakeTrackStore { MainQuest = Quest(MainQuestNos.FastTravelMq9, EQuestState.InProgress, false) };
                var guide = new TutorialGuideState();
                var input = new GameplayInputBlockState();
                var step = new Mq9HarborPresentationStep(
                    new QuestPresentationPipeline(), guide, input, track);

                if (!step.CanRun(Req(MainQuestNos.FastTravelMq9, QuestPresentationTrigger.AfterStartDialogue, SceneKey.Port)))
                {
                    throw new Exception("InProgress MQ9 + AfterStartDialogue + Port should run.");
                }
                if (step.CanRun(Req(MainQuestNos.FastTravelMq9, QuestPresentationTrigger.AfterStartDialogue, SceneKey.Ocean)))
                {
                    throw new Exception("MQ9 harbor step must not run in Ocean.");
                }

                var cts = new CancellationTokenSource();
                UniTask loop = step.RunGuideLoopAsync(cts.Token);
                if (guide.Stage.Value != TutorialGuideStage.HarborButton)
                {
                    throw new Exception($"stage != HarborButton: {guide.Stage.Value}");
                }
                if (!AllBlockers(input, true))
                {
                    throw new Exception("HarborButton must hold all 6 blockers.");
                }
                // 출항소 click = scene exit = ct cancel (Ocean loads, Port unloads).
                cts.Cancel();
                try { await loop; } catch (OperationCanceledException) { }
                cts.Dispose();
                if (!AllBlockers(input, false) || guide.Stage.Value != TutorialGuideStage.None)
                {
                    throw new Exception("cancel leaked state.");
                }
            }, () => passed++, () => failed++);

            // 10. MQ9 return-home (Ocean): (confirmOpen) stage resolution. FirstFleet null → no
            //     FleetTraveling (the dock-proximity mechanism is the MQ5 path, covered elsewhere).
            await Run("MQ9 return-home Ocean: ReturnHomeButton → ReturnHomeConfirm + terminate", async () =>
            {
                var track = new FakeTrackStore { MainQuest = Quest(MainQuestNos.FastTravelMq9, EQuestState.InProgress, false) };
                var ui = new FakeUiViewState();
                var fleet = new FakeFleetStore();
                var guide = new TutorialGuideState();
                var input = new GameplayInputBlockState();
                var step = new Mq9ReturnHomePresentationStep(
                    new QuestPresentationPipeline(), guide, input, ui, fleet, track, cms: null);

                if (!step.CanRun(Req(MainQuestNos.FastTravelMq9, QuestPresentationTrigger.AfterStartDialogue, SceneKey.Ocean)))
                {
                    throw new Exception("InProgress MQ9 + AfterStartDialogue + Ocean should run.");
                }
                if (step.CanRun(Req(MainQuestNos.FastTravelMq9, QuestPresentationTrigger.AfterStartDialogue, SceneKey.Port)))
                {
                    throw new Exception("MQ9 Ocean step must not run in Port.");
                }

                using var cts = new CancellationTokenSource();
                UniTask loop = step.RunGuideLoopAsync(9999, 9999, cts.Token); // home coords; fleet null → not traveling

                // no confirm → ReturnHomeButton.
                if (!await WaitForAsync(() => guide.Stage.Value == TutorialGuideStage.ReturnHomeButton))
                {
                    throw new Exception($"no confirm must be ReturnHomeButton, got {guide.Stage.Value}");
                }
                if (!AllBlockers(input, true))
                {
                    throw new Exception("ReturnHomeButton must hold all 6 blockers.");
                }
                // confirm popup open → ReturnHomeConfirm.
                ui.ConfirmPopupOpen = true;
                if (!await WaitForAsync(() => guide.Stage.Value == TutorialGuideStage.ReturnHomeConfirm))
                {
                    throw new Exception($"confirm-open must be ReturnHomeConfirm, got {guide.Stage.Value}");
                }
                // MQ9 Rewarded → terminate.
                track.MainQuest = Quest(MainQuestNos.FastTravelMq9, EQuestState.InProgress, true);
                if (!await WaitForAsync(() => guide.Stage.Value == TutorialGuideStage.None))
                {
                    throw new Exception("Rewarded did not finish the MQ9 Ocean guide.");
                }
                await loop;
                if (!AllBlockers(input, false))
                {
                    throw new Exception("blockers must all release on terminate.");
                }
            }, () => passed++, () => failed++);

            // 11. MQ9 home-return (Homestead): not-arrived → SailButton; arrived → ClaimReward.
            await Run("MQ9 home-return Homestead: SailButton ↔ ClaimReward + terminate", async () =>
            {
                var track = new FakeTrackStore
                {
                    MainQuest = Quest(MainQuestNos.FastTravelMq9, EQuestState.InProgress, false),
                    ActiveQuestProgress = 0, // not arrived
                };
                var guide = new TutorialGuideState();
                var input = new GameplayInputBlockState();
                var step = new Mq9HomeReturnPresentationStep(
                    new QuestPresentationPipeline(), guide, input, track, cms: null,
                    friendVisitState: new FS1.Models.Application.FriendVisitState());

                if (!step.CanRun(Req(MainQuestNos.FastTravelMq9, QuestPresentationTrigger.AfterStartDialogue, SceneKey.Homestead)))
                {
                    throw new Exception("InProgress MQ9 + AfterStartDialogue + Homestead should run.");
                }

                using var cts = new CancellationTokenSource();
                UniTask loop = step.RunGuideLoopAsync(1, cts.Token); // QuestCount = 1

                // not arrived → SailButton (relogin recovery).
                if (!await WaitForAsync(() => guide.Stage.Value == TutorialGuideStage.SailButton))
                {
                    throw new Exception($"not-arrived must be SailButton, got {guide.Stage.Value}");
                }
                if (!AllBlockers(input, true))
                {
                    throw new Exception("SailButton must hold all 6 blockers.");
                }
                // arrived → ClaimReward.
                track.ActiveQuestProgress = 1;
                if (!await WaitForAsync(() => guide.Stage.Value == TutorialGuideStage.ClaimReward))
                {
                    throw new Exception($"arrived must be ClaimReward, got {guide.Stage.Value}");
                }
                // Claim → MQ9 Rewarded → terminate.
                track.MainQuest = Quest(MainQuestNos.FastTravelMq9, EQuestState.InProgress, true);
                if (!await WaitForAsync(() => guide.Stage.Value == TutorialGuideStage.None))
                {
                    throw new Exception("claim (Rewarded) did not finish the MQ9 Homestead guide.");
                }
                await loop;
                if (!AllBlockers(input, false))
                {
                    throw new Exception("blockers must all release on terminate.");
                }
            }, () => passed++, () => failed++);

            string summary = $"=== RunPortTutorialDiagnostics: {passed} passed, {failed} failed ===";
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
