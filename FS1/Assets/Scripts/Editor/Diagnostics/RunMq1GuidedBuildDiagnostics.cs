using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Game.Camera;
using FS1.Game.World.Coords;
using FS1.Game.World.Homestead;
using FS1.Models;
using FS1.Models.Application;
using FS1.Models.Application.Presentation;
using FS1.Network;
using UnityEditor;
using UnityEngine;

namespace FS1.Editor.Diagnostics
{
    // Deterministic, pure-C# diagnostics for the MQ1 guided-build tutorial step
    // (MqPlaceFacilityPresentationStep). The step's only ICmsProvider touch is the row lookup
    // in RunAsync, so these tests drive RunGuideLoopAsync directly (cms: null) against REAL
    // App States/Services (TutorialGuideState / GameplayInputBlockState / BottomTrayState +
    // BottomTrayService / FacilityEditState + FacilityEditService) and tiny fakes for the two
    // Stores — proving the stage-resolver loop, the per-stage blocker profiles, the two-path
    // routing (normal buy → PrimarySite tab; reconnect → Storage auto-selected, FacilityCard
    // highlighted directly), and the leak-proof cleanup WITHOUT play mode. A single inert CameraFollow (temp hidden GO,
    // no follow target, so SnapToFollowTarget no-ops) satisfies the camera dependency.
    //
    // What play mode must still verify (Phase 5 E2E): the overlay mask/highlight rendering,
    // the real click chain (construct → tab → card → 확인), and the resume path through
    // MainQuestFlowService.
    //
    // Fire: Unity menu "FS1/Test/Run Mq1 GuidedBuild Diagnostics". Result logged as
    // "=== RunMq1GuidedBuildDiagnostics: N passed, M failed ===" and stashed in EditorPrefs.
    public static class RunMq1GuidedBuildDiagnostics
    {
        private const string PassedKey = "mq1guide_passed";
        private const string FailedKey = "mq1guide_failed";

        // Editor-mode async polls tick on EditorApplication.update (UniTask edit-mode
        // driver); generous timeout so a slow editor never false-fails the wait.
        private const int WaitTimeoutMs = 4000;

        private sealed class FakeTrackStore : ITrackStore
        {
            public MainQuest MainQuest { get; set; }
            public IReadOnlyList<PlayTrack> PlayTracks { get; } = new List<PlayTrack>();
            public int DailyResetTimer => 0;

            // Aggregator members the interface now requires — inert for the guided-build path
            // (this diagnostic never exercises progress).
            public int ActiveQuestProgress => 0;

            public int GetNonAccumulatingValue(ETrackingType type, int cond1, int cond2) => 0;

            public bool IsActiveMainQuestAutoFinishCompletable => false;

            // Explicit empty accessors: the fakes never raise these, and auto events would
            // emit CS0067 (event never used) warnings into the console the diagnostics
            // themselves assert clean.
            public event Action Loaded { add { } remove { } }
            public event Action MainQuestChanged { add { } remove { } }
            public event Action ProgressChanged { add { } remove { } }
        }

        private sealed class FakeOwnedArea : IOwnedAreaService
        {
            public BoundsInt CurrentBounds => new BoundsInt(90, 50, 0, 20, 20, 1);
            public BoundsInt MaxBounds => new BoundsInt(50, 50, 0, 100, 100, 1);
            public BoundsInt MapBounds => new BoundsInt(0, 0, 0, 200, 200, 1);
            public int ExpansionCount => 0;
            public int CurrentSideLength => 20;

            public bool Contains(Vector3Int cell)
            {
                return CurrentBounds.Contains(cell);
            }

            // Fixed test bounds — nothing to recompute.
            public void Refresh() { }

            public event Action<BoundsInt> BoundsChanged { add { } remove { } }
        }

        private sealed class FakeGrid : IGridCoordinateService
        {
            public Vector3Int WorldToCell(Vector3 worldPosition) => Vector3Int.zero;

            public Vector3 CellToWorld(Vector3Int cell) => new Vector3(cell.x, cell.y, 0f);

            public Vector3 CellToCenterWorld(Vector3Int cell) => new Vector3(cell.x, cell.y, 0f);

            public BoundsInt WorldAabbToCandidateCellBounds(Bounds worldAabb, int z = 0) => default;

            public BoundsInt MakeFootprintBounds(Vector3Int anchor, Vector2Int size, int z = 0)
                => default;

            public IEnumerable<Vector3Int> EnumerateCells(BoundsInt bounds)
            {
                yield break;
            }
        }

        private sealed class FakeFacilityStore : IFacilityStore
        {
            public readonly List<Facility> List = new List<Facility>();

            public IReadOnlyList<Facility> Facilities => List;
            public bool IsLoaded => true;
            public int? PlacedStorageLevel => null;
            public FacilityId? PlacedStorageFacilityId => null;
            public bool IsProducing(Facility facility) => false;
            public int CountByNo(FacilityNo no)
            {
                int count = 0;
                foreach (Facility f in List)
                {
                    if (f.No.Value == no.Value)
                    {
                        count++;
                    }
                }
                return count;
            }

            public event Action Loaded { add { } remove { } }
            public event Action FacilityUpdated { add { } remove { } }

            public void Clear()
            {
                List.Clear();
            }
        }

        // One bundle per test: fresh real states/services + fakes + the step wired exactly
        // like production (minus cms, which the loop never touches).
        private sealed class Harness
        {
            public readonly TutorialGuideState Guide = new TutorialGuideState();
            public readonly GameplayInputBlockState Input = new GameplayInputBlockState();
            public readonly BottomTrayState Tray = new BottomTrayState();
            public readonly FacilityEditState Edit = new FacilityEditState();
            public readonly FakeFacilityStore Facilities = new FakeFacilityStore();
            public readonly FakeTrackStore Track = new FakeTrackStore();
            public readonly BottomTrayService TrayService;
            public readonly FacilityEditService EditService;
            public readonly MqPlaceFacilityPresentationStep Step;

            public Harness(CameraFollow cameraFollow)
            {
                Track.MainQuest = new MainQuest
                {
                    No = new MainQuestNo(MainQuestNos.FleetArrival),
                    State = EQuestState.InProgress,
                    Rewarded = false,
                };
                TrayService = new BottomTrayService(Tray, Input);
                // facilityBackend: null mirrors cms: null below — the guided-build loop
                // never reaches ConfirmMoveAsync/KeepAsync, only Enter/Exit/state edges.
                EditService = new FacilityEditService(Edit, facilityBackend: null);
                Step = new MqPlaceFacilityPresentationStep(
                    new QuestPresentationPipeline(), Guide, Input, Tray, Edit, EditService,
                    Facilities, Track, cms: null, cameraFollow,
                    new FakeOwnedArea(), new FakeGrid(),
                    new FS1.Models.Application.FriendVisitState(),
                    new GuidedBuildQuest(MainQuestNos.FleetArrival));
            }

            public Facility AddInventoryFarm(ulong id)
            {
                var farm = new Facility
                {
                    Id = new FacilityId(id),
                    No = new FacilityNo(101),
                    State = EFacilityState.Inventory,
                };
                Facilities.List.Add(farm);
                return farm;
            }

            // The deferred-purchase facility/buy(state=Placed) lands the farm in the store ALREADY
            // Placed in one packet — no intermediate Inventory row, no separate move. Models the
            // normal-buy 확인 success for the happy-path test.
            public Facility AddPlacedFarm(ulong id)
            {
                var farm = new Facility
                {
                    Id = new FacilityId(id),
                    No = new FacilityNo(101),
                    State = EFacilityState.Placed,
                };
                Facilities.List.Add(farm);
                return farm;
            }

            // All six aggregated blocker values as a compact signature for assertions.
            public string BlockerSignature()
            {
                return $"move={Input.IsMovementBlocked.Value} "
                    + $"drag={Input.IsCameraDragForced.Value} "
                    + $"shortcut={Input.IsShortcutBlocked.Value} "
                    + $"world={Input.IsWorldInteractionBlocked.Value} "
                    + $"zoom={Input.IsCameraZoomBlocked.Value} "
                    + $"pan={Input.IsCameraPanBlocked.Value}";
            }

            public bool AllBlockersAre(bool expected)
            {
                return Input.IsMovementBlocked.Value == expected
                    && Input.IsCameraDragForced.Value == expected
                    && Input.IsShortcutBlocked.Value == expected
                    && Input.IsWorldInteractionBlocked.Value == expected
                    && Input.IsCameraZoomBlocked.Value == expected
                    && Input.IsCameraPanBlocked.Value == expected;
            }
        }

        [MenuItem("FS1/Test/Run Mq1 GuidedBuild Diagnostics")]
        public static void RunAllTests()
        {
            RunAllTestsAsync().Forget();
        }

        private static async UniTaskVoid RunAllTestsAsync()
        {
            Debug.Log("=== RunMq1GuidedBuildDiagnostics 시작 ===");
            EditorPrefs.DeleteKey(PassedKey);
            EditorPrefs.DeleteKey(FailedKey);

            int passed = 0;
            int failed = 0;

            // Shared inert CameraFollow for every harness: hidden temp GO (never saved into
            // the open scene), Camera component so CameraFollow.Awake succeeds, no follow
            // target so the step's SnapToFollowTarget call is a no-op. Destroyed in finally.
            var camGo = new GameObject("Mq1GuideDiag_Camera")
            {
                hideFlags = HideFlags.HideAndDontSave,
            };
            camGo.AddComponent<UnityEngine.Camera>();
            CameraFollow camFollow = camGo.AddComponent<CameraFollow>();

            try
            {
                // 1. CanRun matrix — quest-state gate, trigger/scene/quest filters, run latch.
                await Run("CanRun matrix", async () =>
                {
                    await UniTask.CompletedTask;
                    var h = new Harness(camFollow);
                    QuestPresentationRequest Req(
                        int no = MainQuestNos.FleetArrival,
                        QuestPresentationTrigger trig = QuestPresentationTrigger.AfterStartDialogue,
                        string scene = SceneKey.Homestead)
                    {
                        return new QuestPresentationRequest(new MainQuestNo(no), trig, scene);
                    }

                    if (!h.Step.CanRun(Req()))
                    {
                        throw new Exception("InProgress MQ1 + AfterStartDialogue should run.");
                    }
                    h.Track.MainQuest.State = EQuestState.Ready;
                    if (!h.Step.CanRun(Req()))
                    {
                        throw new Exception("Ready (accept in flight) should also run.");
                    }
                    if (h.Step.CanRun(Req(trig: QuestPresentationTrigger.BeforeStartDialogue)))
                    {
                        throw new Exception("wrong trigger must not run.");
                    }
                    if (h.Step.CanRun(Req(scene: "Ocean")))
                    {
                        throw new Exception("wrong scene must not run.");
                    }
                    if (h.Step.CanRun(Req(no: 2)))
                    {
                        throw new Exception("wrong quest no must not run.");
                    }
                    h.Track.MainQuest.Rewarded = true;
                    if (h.Step.CanRun(Req()))
                    {
                        throw new Exception("rewarded quest must not run.");
                    }
                    h.Track.MainQuest = null;
                    if (h.Step.CanRun(Req()))
                    {
                        throw new Exception("null quest must not run.");
                    }
                }, () => passed++, () => failed++);

                // 2. Happy path (deferred-purchase / normal-buy flow) — full stage chain with
                // per-stage blocker profiles. Under the deferred-purchase flow a card click does
                // NOT buy: it opens edit mode on a pending-purchase PREVIEW keyed by the reserved
                // sentinel id (FacilityEditController.PendingPurchaseSentinelId), and NO Inventory
                // facility ever appears in the store. The single facility/buy fires on 확인 with
                // state=Placed, modeled here by the farm landing in the store ALREADY Placed.
                // Also proves the first stage + blockers land SYNCHRONOUSLY and the isRunning latch
                // holds.
                await Run("happy path stages + blockers", async () =>
                {
                    var h = new Harness(camFollow);
                    using var cts = new CancellationTokenSource();
                    UniTask loop = h.Step.RunGuideLoopAsync(
                        101, EConstructCategory.PrimarySite, cts.Token);

                    if (h.Guide.Stage.Value != TutorialGuideStage.ConstructButton)
                    {
                        throw new Exception($"initial stage != ConstructButton: {h.Guide.Stage.Value}");
                    }
                    if (h.Guide.TargetFacilityNo.Value != 101)
                    {
                        throw new Exception("target no not published.");
                    }
                    if (!h.AllBlockersAre(true))
                    {
                        throw new Exception("stage① must hold all 6: " + h.BlockerSignature());
                    }
                    if (h.Step.CanRun(new QuestPresentationRequest(
                            new MainQuestNo(MainQuestNos.FleetArrival),
                            QuestPresentationTrigger.AfterStartDialogue, SceneKey.Homestead)))
                    {
                        throw new Exception("isRunning latch must reject a second fire.");
                    }

                    h.Tray.SetMode(BottomTrayMode.Build);
                    h.Tray.SetOpen(true);
                    if (!await WaitForAsync(() => h.Guide.Stage.Value == TutorialGuideStage.BuildCategoryTab))
                    {
                        throw new Exception("tray open did not advance to BuildCategoryTab.");
                    }

                    h.Tray.SetSelectedBuildCategory(EConstructCategory.PrimarySite);
                    if (!await WaitForAsync(() => h.Guide.Stage.Value == TutorialGuideStage.FacilityCard))
                    {
                        throw new Exception("기초자원 select did not advance to FacilityCard.");
                    }

                    // Deferred purchase: the card click does NOT buy — it opens edit mode on the
                    // pending-purchase preview (sentinel id), with NO Inventory facility in the
                    // store. The resolver must recognize the sentinel-keyed edit as the target
                    // edit (stage ④). Modeled by Entering with the sentinel id and an empty store.
                    if (h.Guide.Stage.Value != TutorialGuideStage.FacilityCard)
                    {
                        throw new Exception($"pre-buy stage should be FacilityCard, got: {h.Guide.Stage.Value}");
                    }
                    h.EditService.Enter(FacilityEditController.PendingPurchaseSentinelId);
                    if (!await WaitForAsync(() => h.Guide.Stage.Value == TutorialGuideStage.EditConfirm))
                    {
                        throw new Exception("card-click did not advance to EditConfirm.");
                    }
                    // Stage ④ profile: ALL SIX held (worldInteraction blocked too, so the placed
                    // facility cannot be dragged — only the overlay's 회전/확인 chrome holes respond).
                    if (!await WaitForAsync(() => h.AllBlockersAre(true)))
                    {
                        throw new Exception("stage④ blocker profile wrong: " + h.BlockerSignature());
                    }

                    // 확인 fires the single facility/buy(state=Placed): the farm is born Placed in
                    // the store (no separate move, no intermediate Inventory row). Placement no
                    // longer ends the guide — it flows into ⑤ close the tray, ⑥ claim the reward.
                    Facility farm = h.AddPlacedFarm(7);
                    h.Edit.SetEditing(false);
                    if (!await WaitForAsync(() => h.Guide.Stage.Value == TutorialGuideStage.CloseTray))
                    {
                        throw new Exception("placement did not advance to CloseTray.");
                    }
                    h.TrayService.Close();
                    if (!await WaitForAsync(() => h.Guide.Stage.Value == TutorialGuideStage.ClaimReward))
                    {
                        throw new Exception("tray close did not advance to ClaimReward.");
                    }
                    // Reward claim → server advances MQ1 to quest No.2.
                    h.Track.MainQuest = new MainQuest
                    {
                        No = new MainQuestNo(2),
                        State = EQuestState.Ready,
                        Rewarded = false,
                    };
                    if (!await WaitForAsync(() => h.Guide.Stage.Value == TutorialGuideStage.None))
                    {
                        throw new Exception("reward claim did not finish the guide.");
                    }
                    await loop;
                    if (!h.AllBlockersAre(false))
                    {
                        throw new Exception("blockers must all release on success: " + h.BlockerSignature());
                    }
                    if (h.Guide.TargetFacilityNo.Value != 0)
                    {
                        throw new Exception("target no must reset on success.");
                    }
                }, () => passed++, () => failed++);

                // 3. Cancellation (scene exit) mid-stage → OCE surfaces AND everything releases.
                await Run("cancel releases everything", async () =>
                {
                    var h = new Harness(camFollow);
                    var cts = new CancellationTokenSource();
                    UniTask loop = h.Step.RunGuideLoopAsync(
                        101, EConstructCategory.PrimarySite, cts.Token);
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
                    if (!h.AllBlockersAre(false) || h.Guide.Stage.Value != TutorialGuideStage.None)
                    {
                        throw new Exception("cancel leaked state: " + h.BlockerSignature());
                    }
                }, () => passed++, () => failed++);

                // 4. Reconnect path: tray auto-selects Storage (ApplyDefaultSelection detects
                // the Inventory farm) so the BuildCategoryTab step is skipped entirely.
                // Tray open → FacilityCard immediately. Cancel edit → back to FacilityCard.
                await Run("reconnect path: edit-cancel falls back to FacilityCard", async () =>
                {
                    var h = new Harness(camFollow);
                    using var cts = new CancellationTokenSource();
                    Facility farm = h.AddInventoryFarm(7);

                    UniTask loop = h.Step.RunGuideLoopAsync(
                        101, EConstructCategory.PrimarySite, cts.Token);

                    if (h.Guide.Stage.Value != TutorialGuideStage.ConstructButton)
                    {
                        throw new Exception($"reconnect must start at ConstructButton, got: {h.Guide.Stage.Value}");
                    }

                    // Tray open → FacilityCard directly (BuildCategoryTab skipped: Storage is
                    // already auto-selected by ApplyDefaultSelection).
                    h.Tray.SetMode(BottomTrayMode.Build);
                    h.Tray.SetOpen(true);
                    if (!await WaitForAsync(() => h.Guide.Stage.Value == TutorialGuideStage.FacilityCard))
                    {
                        throw new Exception("tray open did not advance to FacilityCard in reconnect path.");
                    }

                    // Player clicks farm card → enters edit → EditConfirm.
                    h.Edit.SetEditing(true);
                    h.Edit.SetEditingFacilityId(farm.Id);
                    if (!await WaitForAsync(() => h.Guide.Stage.Value == TutorialGuideStage.EditConfirm))
                    {
                        throw new Exception("card-click did not advance to EditConfirm.");
                    }

                    // Cancel edit — tray still open, farm still Inventory → FacilityCard.
                    h.Edit.SetEditing(false);
                    h.Edit.SetEditingFacilityId(default);
                    if (!await WaitForAsync(() => h.Guide.Stage.Value == TutorialGuideStage.FacilityCard))
                    {
                        throw new Exception($"edit-cancel should fall back to FacilityCard, got: {h.Guide.Stage.Value}");
                    }

                    // Re-enter edit and complete.
                    h.Edit.SetEditing(true);
                    h.Edit.SetEditingFacilityId(farm.Id);
                    if (!await WaitForAsync(() => h.Guide.Stage.Value == TutorialGuideStage.EditConfirm))
                    {
                        throw new Exception("re-entry did not reach EditConfirm.");
                    }

                    farm.State = EFacilityState.Placed;
                    h.Edit.SetEditing(false);
                    if (!await WaitForAsync(() => h.Guide.Stage.Value == TutorialGuideStage.CloseTray))
                    {
                        throw new Exception("late placement did not advance to CloseTray.");
                    }
                    h.TrayService.Close();
                    if (!await WaitForAsync(() => h.Guide.Stage.Value == TutorialGuideStage.ClaimReward))
                    {
                        throw new Exception("tray close did not advance to ClaimReward.");
                    }
                    h.Track.MainQuest = new MainQuest
                    {
                        No = new MainQuestNo(2),
                        State = EQuestState.Ready,
                        Rewarded = false,
                    };
                    if (!await WaitForAsync(() => h.Guide.Stage.Value == TutorialGuideStage.None))
                    {
                        throw new Exception("reward claim did not finish the guide.");
                    }
                    await loop;
                    if (!h.AllBlockersAre(false))
                    {
                        throw new Exception("re-entry path leaked blockers: " + h.BlockerSignature());
                    }
                }, () => passed++, () => failed++);

                // 5. Quest leaving the guidable window (advanced past MQ1) aborts WITHOUT
                // counting as success.
                await Run("quest-advance aborts", async () =>
                {
                    var h = new Harness(camFollow);
                    using var cts = new CancellationTokenSource();
                    int completedBefore = MqPlaceFacilityPresentationStep.CompletedCount;
                    UniTask loop = h.Step.RunGuideLoopAsync(
                        101, EConstructCategory.PrimarySite, cts.Token);

                    h.Track.MainQuest = new MainQuest
                    {
                        No = new MainQuestNo(2),
                        State = EQuestState.Ready,
                        Rewarded = false,
                    };
                    if (!await WaitForAsync(() => h.Guide.Stage.Value == TutorialGuideStage.None))
                    {
                        throw new Exception("quest advance did not abort the guide.");
                    }
                    await loop;
                    if (MqPlaceFacilityPresentationStep.CompletedCount != completedBefore)
                    {
                        throw new Exception("abort must not count as completion.");
                    }
                    if (!h.AllBlockersAre(false))
                    {
                        throw new Exception("abort leaked blockers: " + h.BlockerSignature());
                    }
                }, () => passed++, () => failed++);

                // 6. Reconnect path: a farm already in INVENTORY at loop start sets
                // isReconnectPath=true and TargetBuildCategory=None (Storage sentinel).
                // Guide: ConstructButton → FacilityCard (BuildCategoryTab skipped; Storage is
                // auto-selected by ApplyDefaultSelection when the tray opens).
                await Run("reconnect path: guides ConstructButton → FacilityCard → EditConfirm", async () =>
                {
                    var h = new Harness(camFollow);
                    using var cts = new CancellationTokenSource();
                    Facility farm = h.AddInventoryFarm(9);

                    UniTask loop = h.Step.RunGuideLoopAsync(
                        101, EConstructCategory.PrimarySite, cts.Token);

                    if (h.Guide.TargetBuildCategory.Value != EConstructCategory.None)
                    {
                        throw new Exception($"reconnect must set TargetBuildCategory=None (Storage), got: {h.Guide.TargetBuildCategory.Value}");
                    }
                    if (h.Guide.Stage.Value != TutorialGuideStage.ConstructButton)
                    {
                        throw new Exception($"reconnect must start at ConstructButton, got: {h.Guide.Stage.Value}");
                    }

                    // Tray open → FacilityCard directly (BuildCategoryTab skipped).
                    h.Tray.SetMode(BottomTrayMode.Build);
                    h.Tray.SetOpen(true);
                    if (!await WaitForAsync(() => h.Guide.Stage.Value == TutorialGuideStage.FacilityCard))
                    {
                        throw new Exception("tray open did not advance to FacilityCard in reconnect path.");
                    }

                    // Player clicks farm card → enters edit → EditConfirm.
                    h.Edit.SetEditing(true);
                    h.Edit.SetEditingFacilityId(farm.Id);
                    if (!await WaitForAsync(() => h.Guide.Stage.Value == TutorialGuideStage.EditConfirm))
                    {
                        throw new Exception("card-click did not advance to EditConfirm.");
                    }

                    farm.State = EFacilityState.Placed;
                    h.Edit.SetEditing(false);
                    if (!await WaitForAsync(() => h.Guide.Stage.Value == TutorialGuideStage.CloseTray))
                    {
                        throw new Exception("resume placement did not advance to CloseTray.");
                    }
                    h.TrayService.Close();
                    if (!await WaitForAsync(() => h.Guide.Stage.Value == TutorialGuideStage.ClaimReward))
                    {
                        throw new Exception("resume tray close did not advance to ClaimReward.");
                    }
                    h.Track.MainQuest = new MainQuest
                    {
                        No = new MainQuestNo(2),
                        State = EQuestState.Ready,
                        Rewarded = false,
                    };
                    if (!await WaitForAsync(() => h.Guide.Stage.Value == TutorialGuideStage.None))
                    {
                        throw new Exception("resume reward claim did not finish the guide.");
                    }
                    await loop;
                    if (!h.AllBlockersAre(false))
                    {
                        throw new Exception("resume path leaked blockers: " + h.BlockerSignature());
                    }
                }, () => passed++, () => failed++);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(camGo);
            }

            string summary = $"=== RunMq1GuidedBuildDiagnostics: {passed} passed, {failed} failed ===";
            Debug.Log(summary);
            EditorPrefs.SetInt(PassedKey, passed);
            EditorPrefs.SetInt(FailedKey, failed);
        }

        // WaitUntil with a realtime timeout so an editor-mode regression can never hang the
        // diagnostic — returns false on timeout instead.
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
