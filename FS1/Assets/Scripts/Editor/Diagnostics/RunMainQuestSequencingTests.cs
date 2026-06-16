using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Backend;
using FS1.Cms;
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
    // Predialogue-sequencing latch guard — the #1 regression this whole feature exists to
    // prevent: the NEXT main-quest's start dialogue opening UNDERNEATH the reward (보상 획득)
    // popup. When a reward claim advances the quest, TrackStore.MainQuestChanged fires
    // SYNCHRONOUSLY inside the claim round-trip (before the popup even opens), so the ready gate
    // would otherwise open the next quest's start dialogue immediately. MainQuestFlowService
    // must DEFER the gate while RewardPresentationState.IsPresenting is true, and re-run it the
    // instant the popup is dismissed (IsPresenting → false), opening the dialogue EXACTLY ONCE.
    //
    // Seam choice: this drives the REAL MainQuestFlowService against a REAL RewardPresentationState
    // (the actual latch) and tiny stubs for the ports it talks to — a recording StubDialogueService
    // (asserts Open() call count) + a synchronous StubPipeline (so the post-gate dialogue open
    // happens in-stack, no flakiness) + a settable StubTrackStore/StubTrackBackend + a stub
    // IQuestHudSectionState. CMS is the REAL CmsProvider over real data, and the test discovers a
    // real quest No with a non-zero PrevStartDialogueNo dynamically (resilient to designer
    // renumbering), avoiding the MQ1-only HUD-hide path (FleetArrival) so it isolates the latch.
    //
    // This is the most faithful seam that stays deterministic: it exercises the actual
    // TryRunReadyGate defer/re-run logic and the actual ReactiveProperty wiring, not a tautology.
    //
    // Run: menu "FS1/Test/Run MainQuest Sequencing Tests" or
    //   unity-cli menu "FS1/Test/Run MainQuest Sequencing Tests" --ignore-version-mismatch
    public static class RunMainQuestSequencingTests
    {
        private const string ResultKey = "FS1.Test.RunMainQuestSequencingTests.Result";

        // Records dialogueService.Open() calls — the observable proof that the next quest's
        // start dialogue opened. Open(startNo, endNo, onClosed): we only need the count + args.
        private sealed class StubDialogueService : IDialogueService
        {
            public int OpenCount;
            public int LastStartNo;
            public int LastEndNo;

            public void Open(int startNo, int endNo, Action onClosed)
            {
                OpenCount++;
                LastStartNo = startNo;
                LastEndNo = endNo;
                // Intentionally do NOT invoke onClosed: the test asserts the OPEN happened.
                // Driving onClosed would kick the accept round-trip (StubTrackBackend below
                // returns a default response), which is out of scope for the latch assertion.
            }

            public void Close()
            {
            }
        }

        // BeforeStartDialogue pipeline: completes synchronously so RunReadyGateAsync's
        // continuation (OpenStartDialogue) runs in-stack. CanRun-style matching is irrelevant
        // here — the service awaits RunAsync unconditionally, and a non-matching real pipeline
        // also returns immediately, so a synchronous no-op faithfully models the non-MQ1 path.
        private sealed class StubPipeline : IQuestPresentationPipeline
        {
            public void Register(IQuestPresentationStep step)
            {
            }

            public void Unregister(IQuestPresentationStep step)
            {
            }

            public UniTask RunAsync(QuestPresentationRequest request, CancellationToken ct)
            {
                return UniTask.CompletedTask;
            }
        }

        // Settable MainQuest cache + a manual MainQuestChanged raiser so the test can simulate
        // the synchronous quest-advance signal a reward claim emits.
        private sealed class StubTrackStore : ITrackStore
        {
            public MainQuest MainQuest { get; set; }
            public IReadOnlyList<PlayTrack> PlayTracks { get; } = new List<PlayTrack>();
            public int DailyResetTimer => 0;

            // Aggregator members the interface now requires. The sequencing tests only assert
            // the predialogue gate (MainQuestChanged-driven), never progress, so these are inert.
            public int ActiveQuestProgress => 0;

            public int GetNonAccumulatingValue(ETrackingType type, int cond1, int cond2) => 0;

            public bool IsActiveMainQuestAutoFinishCompletable => false;

            public event Action Loaded { add { } remove { } }
            public event Action MainQuestChanged;
            public event Action ProgressChanged;

            public void RaiseMainQuestChanged()
            {
                MainQuestChanged?.Invoke();
            }

            // Simulates a current-state tick (item/facility change) the aggregator broadcasts:
            // it raises ONLY ProgressChanged, never MainQuestChanged — so the predialogue gate
            // (subscribed to MainQuestChanged) must not see it.
            public void RaiseProgressChanged()
            {
                ProgressChanged?.Invoke();
            }
        }

        // Accept/reward are not exercised by the latch assertions (the dialogue onClosed that
        // would trigger accept is never driven). Records AcceptMainQuestAsync calls only so a
        // PrevStartDialogueNo==0 invariant path (which accepts immediately) is observable if hit.
        private sealed class StubTrackBackend : ITrackBackend
        {
            public int AcceptCount;

            public UniTask<NetworkResponse<TrackMainQuestAccept>> AcceptMainQuestAsync(
                MainQuestNo mainQuestNo,
                Action<TrackMainQuestAccept> onSuccess = null,
                Action<Proto> onError = null)
            {
                AcceptCount++;
                return UniTask.FromResult(default(NetworkResponse<TrackMainQuestAccept>));
            }

            public UniTask<NetworkResponse<TrackMainQuestReward>> RewardMainQuestAsync(
                Action<TrackMainQuestReward> onSuccess = null,
                Action<Proto> onError = null)
            {
                return UniTask.FromResult(default(NetworkResponse<TrackMainQuestReward>));
            }

            public UniTask<NetworkResponse<TrackMainQuestComplete>> CompleteMainQuestAsync(
                MainQuestNo mainQuestNo,
                Action<TrackMainQuestComplete> onSuccess = null,
                Action<Proto> onError = null)
            {
                return UniTask.FromResult(default(NetworkResponse<TrackMainQuestComplete>));
            }
        }

        private sealed class StubQuestHudSectionState : IQuestHudSectionState
        {
            private readonly FS1.Core.Base.ReactiveProperty<bool> isHidden =
                new FS1.Core.Base.ReactiveProperty<bool>(false);

            public FS1.Core.Base.IReadOnlyReactiveProperty<bool> IsHidden => isHidden;

            public void SetHidden(bool hidden)
            {
                isHidden.Value = hidden;
            }
        }

        // One bundle per test: real service + real latch + stubs, wired like production. The
        // service subscribes in Initialize() (DI entry-point contract), so Initialize() is called.
        private sealed class Harness
        {
            public readonly StubTrackStore Track = new StubTrackStore();
            public readonly StubTrackBackend Backend = new StubTrackBackend();
            public readonly StubDialogueService Dialogue = new StubDialogueService();
            public readonly StubPipeline Pipeline = new StubPipeline();
            public readonly StubQuestHudSectionState Hud = new StubQuestHudSectionState();
            public readonly RewardPresentationState Reward = new RewardPresentationState();
            public readonly MainQuestFlowService Service;

            public Harness(ICmsProvider cms, int questNo)
            {
                Track.MainQuest = new MainQuest
                {
                    No = new MainQuestNo(questNo),
                    State = EQuestState.Ready,
                    Rewarded = false,
                    Count = 0,
                };
                Service = new MainQuestFlowService(
                    Track, Backend, cms, Dialogue, Pipeline, Hud, Reward);
                Service.Initialize();
            }

            public void Dispose()
            {
                Service.Dispose();
            }
        }

        [MenuItem("FS1/Test/Run MainQuest Sequencing Tests")]
        public static void RunAllTests()
        {
            Debug.Log("=== MainQuest Sequencing 테스트 시작 ===");
            int passed = 0;
            int failed = 0;

            if (!CmsManager.IsInitialized)
            {
                CmsManager.Initialize();
            }

            var cms = new CmsProvider();
            int questNo;
            try
            {
                questNo = FindReadyGateableQuestNo(cms);
            }
            catch (Exception e)
            {
                Debug.LogError("✗ setup → " + e.Message);
                Debug.Log("=== MainQuest Sequencing 테스트 완료: 0 passed, 1 failed ===");
                PlayerPrefs.SetString(ResultKey, "0 passed, 1 failed");
                PlayerPrefs.Save();
                return;
            }

            Run("baseline: gate (no popup) opens the start dialogue once",
                () => TestBaselineOpensOnce(cms, questNo), ref passed, ref failed);
            Run("DEFER: IsPresenting==true → OnHomesteadSceneReady gate does NOT open dialogue",
                () => TestPresentingDefersSceneReadyGate(cms, questNo), ref passed, ref failed);
            Run("DEFER: IsPresenting==true → synchronous MainQuestChanged does NOT open dialogue",
                () => TestPresentingDefersMainQuestChanged(cms, questNo), ref passed, ref failed);
            Run("RELEASE: IsPresenting true→false fires the deferred gate, opens dialogue exactly once",
                () => TestReleaseFiresDeferredGateOnce(cms, questNo), ref passed, ref failed);
            Run("RELEASE honors homesteadReady: latch clears while not ready → no open",
                () => TestReleaseRequiresHomesteadReady(cms, questNo), ref passed, ref failed);
            Run("TICK: current-state ProgressChanged (no MainQuestChanged) does NOT open the start dialogue",
                () => TestCurrentStateTickDoesNotOpenDialogue(cms, questNo), ref passed, ref failed);

            Debug.Log($"=== MainQuest Sequencing 테스트 완료: {passed} passed, {failed} failed ===");
            PlayerPrefs.SetString(ResultKey, $"{passed} passed, {failed} failed");
            PlayerPrefs.Save();
        }

        private static void Run(string name, Action body, ref int passed, ref int failed)
        {
            try
            {
                body();
                passed++;
                Debug.Log("✓ " + name);
            }
            catch (Exception e)
            {
                failed++;
                Debug.LogError("✗ " + name + " → " + e.Message + "\n" + e.StackTrace);
            }
        }

        // A quest the ready gate will actually act on: PrevStartDialogueNo != 0 (so it opens a
        // dialogue, not the immediate-accept invariant path) and No != FleetArrival (so it is NOT
        // the MQ1-only HUD-hide path — keeps the test on the plain latch logic). Discovered
        // dynamically so designer renumbering of MainQuest.csv cannot stale-fail the test.
        private static int FindReadyGateableQuestNo(ICmsProvider cms)
        {
            CmsMainQuestRow row = cms.GetAllMainQuestRows()
                .FirstOrDefault(r =>
                    r != null && r.No != 0 &&
                    r.No != MainQuestNos.FleetArrival &&
                    r.PrevStartDialogueNo != 0);
            if (row == null)
            {
                throw new Exception(
                    "no MainQuest row with No != FleetArrival and PrevStartDialogueNo != 0 — " +
                    "cannot exercise the ready gate.");
            }
            return row.No;
        }

        private static void TestBaselineOpensOnce(ICmsProvider cms, int questNo)
        {
            var h = new Harness(cms, questNo);
            try
            {
                // No popup presenting: the scene-ready gate opens the dialogue immediately.
                h.Service.OnHomesteadSceneReady();

                if (h.Dialogue.OpenCount != 1)
                {
                    throw new Exception(
                        $"baseline gate should open the dialogue once, got {h.Dialogue.OpenCount}");
                }
                CmsMainQuestRow row = cms.GetMainQuest(questNo);
                if (h.Dialogue.LastStartNo != row.PrevStartDialogueNo)
                {
                    throw new Exception(
                        $"opened with wrong start dialogue: {h.Dialogue.LastStartNo} vs {row.PrevStartDialogueNo}");
                }
            }
            finally
            {
                h.Dispose();
            }
        }

        private static void TestPresentingDefersSceneReadyGate(ICmsProvider cms, int questNo)
        {
            var h = new Harness(cms, questNo);
            try
            {
                // Reward popup already up when the scene becomes ready: the gate must DEFER.
                h.Reward.SetPresenting(true);
                h.Service.OnHomesteadSceneReady();

                if (h.Dialogue.OpenCount != 0)
                {
                    throw new Exception(
                        $"dialogue must NOT open while the reward popup is presenting, got {h.Dialogue.OpenCount}");
                }
            }
            finally
            {
                h.Dispose();
            }
        }

        private static void TestPresentingDefersMainQuestChanged(ICmsProvider cms, int questNo)
        {
            var h = new Harness(cms, questNo);
            try
            {
                // Faithful claim sequence WITHOUT first opening a dialogue (which would set
                // isDialoguePending and mask the latch): start with the quest NOT yet Ready, mark
                // the scene ready (gate no-ops — not Ready), THEN advance the quest to Ready with
                // the popup already up and fire the synchronous MainQuestChanged the claim emits.
                h.Track.MainQuest.State = EQuestState.InProgress;
                h.Service.OnHomesteadSceneReady(); // homesteadReady = true; gate no-op (not Ready)
                if (h.Dialogue.OpenCount != 0)
                {
                    throw new Exception("precondition: non-Ready quest must not open a dialogue");
                }

                // Claim path: SetPresenting(true) BEFORE the quest advances (the popup is shown
                // for the just-claimed reward), then the next quest becomes Ready and
                // MainQuestChanged fires synchronously inside the claim round-trip.
                h.Reward.SetPresenting(true);
                h.Track.MainQuest.State = EQuestState.Ready;
                h.Track.RaiseMainQuestChanged();

                // The gate must DEFER specifically because IsPresenting is true (isDialoguePending
                // is still false here — no dialogue was opened — so this isolates the latch).
                if (h.Dialogue.OpenCount != 0)
                {
                    throw new Exception(
                        $"MainQuestChanged under the popup must not open a dialogue, got {h.Dialogue.OpenCount}");
                }
            }
            finally
            {
                h.Dispose();
            }
        }

        private static void TestReleaseFiresDeferredGateOnce(ICmsProvider cms, int questNo)
        {
            var h = new Harness(cms, questNo);
            try
            {
                // Popup up BEFORE the scene-ready gate runs → fully deferred (0 opens).
                h.Reward.SetPresenting(true);
                h.Service.OnHomesteadSceneReady();
                if (h.Dialogue.OpenCount != 0)
                {
                    throw new Exception("precondition: deferred while presenting should be 0 opens");
                }

                // Popup dismissed: the deferred gate fires now and opens the dialogue EXACTLY once.
                h.Reward.SetPresenting(false);
                if (h.Dialogue.OpenCount != 1)
                {
                    throw new Exception(
                        $"popup dismissal should open the deferred dialogue once, got {h.Dialogue.OpenCount}");
                }

                // A redundant release (no value change) must not re-open.
                h.Reward.SetPresenting(false);
                if (h.Dialogue.OpenCount != 1)
                {
                    throw new Exception(
                        $"redundant release must not re-open the dialogue, got {h.Dialogue.OpenCount}");
                }
            }
            finally
            {
                h.Dispose();
            }
        }

        // The aggregator raises ProgressChanged on every current-state (item/facility) tick, but
        // MainQuestFlowService's predialogue gate is wired ONLY to MainQuestChanged. So even with
        // the quest Ready and the scene ready, a tick (ProgressChanged with NO MainQuestChanged)
        // must never open the next quest's start dialogue — proving the gate stays narrow and a
        // mere progress recompute can't push the quest flow forward.
        private static void TestCurrentStateTickDoesNotOpenDialogue(ICmsProvider cms, int questNo)
        {
            var h = new Harness(cms, questNo);
            try
            {
                // Quest is Ready (Harness default) and the scene is ready, but no popup is up — a
                // MainQuestChanged here WOULD open the dialogue. We instead fire ONLY a tick.
                h.Service.OnHomesteadSceneReady();
                // Baseline: scene-ready with a Ready quest opens once. Reset by re-creating below
                // is overkill; instead assert the tick adds NO further opens beyond that baseline.
                int baseline = h.Dialogue.OpenCount;

                h.Track.RaiseProgressChanged();
                h.Track.RaiseProgressChanged();

                if (h.Dialogue.OpenCount != baseline)
                {
                    throw new Exception(
                        $"a current-state tick must not open a dialogue: baseline {baseline}, " +
                        $"after ticks {h.Dialogue.OpenCount}");
                }
            }
            finally
            {
                h.Dispose();
            }
        }

        private static void TestReleaseRequiresHomesteadReady(ICmsProvider cms, int questNo)
        {
            var h = new Harness(cms, questNo);
            try
            {
                // Popup toggles while the Homestead scene was never marked ready (homesteadReady
                // latch false): HandleRewardPresentationChanged must early-return, opening nothing.
                // The scene re-entry path (OnHomesteadSceneReady) is what fires the gate instead.
                h.Reward.SetPresenting(true);
                h.Reward.SetPresenting(false);

                if (h.Dialogue.OpenCount != 0)
                {
                    throw new Exception(
                        $"latch release before scene-ready must not open the dialogue, got {h.Dialogue.OpenCount}");
                }
            }
            finally
            {
                h.Dispose();
            }
        }
    }
}
