#if FS1_INCLUDE_LOCALBACKEND
using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Backend.Dto;
using FS1.Backend.Local;
using FS1.Backend.Local.World;
using FS1.Network;
using FS1.Network.Core;
using FS1.Network.Errors;
using FS1.Network.L2C;
using UnityEditor;
using UnityEngine;
using LocalBackendImpl = FS1.Backend.Local.LocalBackend;

namespace FS1.Editor.Diagnostics
{
    // Track localbackend 도메인 테스트 — 3개 층위:
    //   1. TrackAccumulator 순수 단위 (fake CmsMainQuestRow — 현재 CMS 에 GetItem/
    //      UsePlayTrack 행이 없어 실데이터만으로는 적립 규칙을 검증할 수 없다)
    //   2. LocalTrackBackend 로드: rowless → lazy 기본값 publish (행 INSERT 없음, 서버
    //      R1 미러), 시드된 행 → 값/JSON 왕복
    //   3. end-to-end same-tx 적립: cheat 지급 → main_quests/play_tracks 가 cheat tx 와
    //      함께 영속화 + TrackStatus publish (QuestRowsOverride 로 fake 퀘스트 주입)
    //
    // 실행: "FS1/Test/Run LocalTrack Tests" (러너는 한 번에 하나씩 — LOCALBACKEND.md 테스트 절)
    public static class RunLocalTrackTests
    {
        // 다른 러너와 DB 파일을 공유하지 않도록 고유 SteamID.
        private const ulong TestSteamId = 8642097531246809UL;
        private const string ResultKey = "FS1.Test.RunLocalTrackTests.Result";

        [MenuItem("FS1/Test/Run LocalTrack Tests")]
        public static void RunAllTests()
        {
            RunAllTestsAsync().Forget();
        }

        private static async UniTaskVoid RunAllTestsAsync()
        {
            Debug.Log("=== LocalTrack 테스트 시작 ===");
            int passed = 0;
            int failed = 0;

            CmsManager.Initialize();

            // --- 1) TrackAccumulator 순수 단위 (fake CMS 행) ---
            RunSync("적립: 현재 GetItem 퀘스트 카운트 + QuestCount 캡",
                TestAccumulateCurrentQuestWithCap, ref passed, ref failed);
            RunSync("적립: 타입 불일치(Production 퀘스트) → 미적립",
                TestAccumulateTypeMismatch, ref passed, ref failed);
            RunSync("적립: UsePlayTrack 퀘스트는 자체 카운트 미적립 (play track 으로만)",
                TestAccumulateUsePlayTrackSkipsOwnCount, ref passed, ref failed);
            RunSync("적립: rewarded 상태 → 미적립",
                TestAccumulateRewardedSkips, ref passed, ref failed);
            RunSync("적립: play track 사전 적립 (미래 퀘스트 포함) + 중복 키 행 dedup",
                TestPlayTrackPreAccumulationAndDedup, ref passed, ref failed);
            RunSync("적립: rowless(quest no 0) → 첫 퀘스트로 적립",
                TestAccumulateRowlessDefaultsToFirstQuest, ref passed, ref failed);

            // --- 2) 로드 + 3) end-to-end (실 DB) ---
            await Run("로드: rowless → lazy 기본값 publish + 행 INSERT 없음 (R1 미러)",
                TestLoadRowlessLazyDefault, v => passed += v, e => failed += e);
            await Run("로드: 시드된 행/JSON → 값 왕복",
                TestLoadSeededRows, v => passed += v, e => failed += e);
            await Run("end-to-end: cheat 지급 → same-tx 영속화 + TrackStatus publish",
                TestCheatGrantAccumulatesSameTx, v => passed += v, e => failed += e);
            await Run("보상: 진행/지급/거부/마지막 퀘스트/goto 풀 플로우",
                TestRewardAndGoToFlow, v => passed += v, e => failed += e);
            await Run("완료(auto-finish): reward 거부 → 미충족 거부 → 충족 시 무지급 전진 → 비-auto-finish 거부",
                TestCompleteAutoFinishFlow, v => passed += v, e => failed += e);
            await Run("보상: PlaceFacility(상태형) 배치 시설 수 판정 (인벤토리/타입 제외)",
                TestPlaceFacilityRewardCompletion, v => passed += v, e => failed += e);
            await Run("로더 R10: 전체 완료 후 CMS 확장 → 다음 순번 재개 + 영속화",
                TestLoaderR10Advance, v => passed += v, e => failed += e);
            await Run("ready/accept: 파생 → ready 적립(state 보존) → accept 전이 → 멱등 → 전진 state",
                TestReadyAcceptFlow, v => passed += v, e => failed += e);
            await Run("정규화: prev==0 퀘스트의 ready 행 → 로드 시 in_progress 메모리 보정",
                TestNoDialogueNormalizeOnLoad, v => passed += v, e => failed += e);
            await Run("accept: 스테일 quest-no → no-op 성공 (DB write 없음)",
                TestAcceptStaleQuestNo, v => passed += v, e => failed += e);
            await Run("완료판정: Production — crewed 시설 수 (미충족 거부 → 충족 성공)",
                TestProductionCompletionFlow, v => passed += v, e => failed += e);
            await Run("완료판정: ArrivePort — FirstFleet 도착 판정 (미도착 거부 → 도착 성공)",
                TestArrivePortCompletionFlow, v => passed += v, e => failed += e);
            await Run("완료판정: HasCargo — fleet idx 선창 수량 판정 (미충족 거부 → 충족 성공)",
                TestHasCargoCompletionFlow, v => passed += v, e => failed += e);
            await Run("완료판정: HasItem(facility-type) — 시설 소유 수 판정 (미충족 거부 → 충족 성공)",
                TestHasItemFacilityCompletionFlow, v => passed += v, e => failed += e);
            await Run("완료판정: HasItem(crew-type) — 선원 소유 판정 (미소유 거부 → 소유 성공)",
                TestHasItemCrewCompletionFlow, v => passed += v, e => failed += e);

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            Debug.Log($"=== LocalTrack 테스트 완료: {passed} passed, {failed} failed ===");
            PlayerPrefs.SetString(ResultKey, $"{passed} passed, {failed} failed");
        }

        private static void RunSync(string name, Action body, ref int passed, ref int failed)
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

        private static async UniTask Run(
            string name, Func<UniTask> body, Action<int> pass, Action<int> fail)
        {
            try
            {
                await body();
                pass(1);
                Debug.Log("✓ " + name);
            }
            catch (Exception e)
            {
                fail(1);
                Debug.LogError("✗ " + name + " → " + e.Message + "\n" + e.StackTrace);
            }
        }

        // --- fake CMS rows (서버 wtrack 테스트의 fake CMS 주입과 동일 발상) ---

        private static CmsMainQuestRow GetItemQuest(
            int no, int cond1, int questCount, bool usePlayTrack = false,
            int prevStartDialogueNo = 0)
        {
            return new CmsMainQuestRow
            {
                No = no,
                TrackingType = ETrackingType.GetItem,
                ConditionValue1 = cond1,
                QuestCount = questCount,
                UsePlayTrack = usePlayTrack,
                PrevStartDialogueNo = prevStartDialogueNo,
            };
        }

        private static Dictionary<int, long> Grant(int itemNo, long amount)
        {
            return new Dictionary<int, long> { { itemNo, amount } };
        }

        private static readonly Dictionary<string, long> EmptyTracks =
            new Dictionary<string, long>();

        // --- 1) TrackAccumulator 단위 ---

        private static void TestAccumulateCurrentQuestWithCap()
        {
            var rows = new List<CmsMainQuestRow> { GetItemQuest(1, 100, 5) };

            TrackAccumulationResult r = TrackAccumulator.AccumulateGetItems(
                rows, 1, 0, false, EmptyTracks, Grant(100, 3));
            if (!r.MainQuestChanged || r.MainQuestNo != 1 || r.NewMainQuestCount != 3)
            {
                throw new Exception($"expected count 3, got {r.NewMainQuestCount} (changed={r.MainQuestChanged})");
            }

            // 캡: 기존 3 에서 +10 → 5
            r = TrackAccumulator.AccumulateGetItems(
                rows, 1, 3, false, EmptyTracks, Grant(100, 10));
            if (!r.MainQuestChanged || r.NewMainQuestCount != 5)
            {
                throw new Exception($"expected cap 5, got {r.NewMainQuestCount}");
            }

            // 조건 불일치 (다른 아이템)
            r = TrackAccumulator.AccumulateGetItems(
                rows, 1, 0, false, EmptyTracks, Grant(999, 3));
            if (r.HasAny)
            {
                throw new Exception("condition mismatch should not accumulate");
            }
        }

        private static void TestAccumulateTypeMismatch()
        {
            var rows = new List<CmsMainQuestRow>
            {
                new CmsMainQuestRow
                {
                    No = 1, TrackingType = ETrackingType.Production,
                    ConditionValue1 = 100, QuestCount = 5,
                },
            };
            TrackAccumulationResult r = TrackAccumulator.AccumulateGetItems(
                rows, 1, 0, false, EmptyTracks, Grant(100, 3));
            if (r.HasAny)
            {
                throw new Exception("Production quest should not accumulate on GetItem grant");
            }
        }

        private static void TestAccumulateUsePlayTrackSkipsOwnCount()
        {
            var rows = new List<CmsMainQuestRow> { GetItemQuest(1, 100, 5, usePlayTrack: true) };
            TrackAccumulationResult r = TrackAccumulator.AccumulateGetItems(
                rows, 1, 0, false, EmptyTracks, Grant(100, 3));
            if (r.MainQuestChanged)
            {
                throw new Exception("UsePlayTrack quest must not accumulate its own count");
            }
            // 대신 play track 키로 적립된다
            string key = TrackAccumulator.PlayTrackKey(ETrackingType.GetItem, 100, 0);
            if (!r.PlayTrackNewValues.TryGetValue(key, out long v) || v != 3)
            {
                throw new Exception($"expected play track {key}=3, got {v}");
            }
        }

        private static void TestAccumulateRewardedSkips()
        {
            var rows = new List<CmsMainQuestRow> { GetItemQuest(1, 100, 5) };
            TrackAccumulationResult r = TrackAccumulator.AccumulateGetItems(
                rows, 1, 0, true, EmptyTracks, Grant(100, 3));
            if (r.MainQuestChanged)
            {
                throw new Exception("rewarded quest should not accumulate");
            }
        }

        private static void TestPlayTrackPreAccumulationAndDedup()
        {
            var rows = new List<CmsMainQuestRow>
            {
                GetItemQuest(1, 100, 5),                       // 현재 퀘스트 (비 UPT)
                GetItemQuest(2, 200, 7, usePlayTrack: true),   // 미래 퀘스트 — 사전 적립 대상
                GetItemQuest(3, 200, 9, usePlayTrack: true),   // 같은 (cond1, cond2) — dedup
            };

            // 현재 퀘스트는 1 인데 미래 퀘스트(2,3)의 아이템 200 지급 → 키 "2:200:0" 에
            // 정확히 1회(=4) 적립 (중복 행이라고 8 이 되면 안 된다)
            TrackAccumulationResult r = TrackAccumulator.AccumulateGetItems(
                rows, 1, 0, false, EmptyTracks, Grant(200, 4));
            string key = TrackAccumulator.PlayTrackKey(ETrackingType.GetItem, 200, 0);
            if (r.MainQuestChanged)
            {
                throw new Exception("grant of a future quest's item must not bump current count");
            }
            long v = 0;
            if (r.PlayTrackNewValues.Count != 1 ||
                !r.PlayTrackNewValues.TryGetValue(key, out v) || v != 4)
            {
                throw new Exception(
                    $"expected single play track {key}=4 (dedup), got {r.PlayTrackNewValues.Count} keys, v={v}");
            }

            // 기존 누적값에서 이어서
            var current = new Dictionary<string, long> { { key, 4 } };
            r = TrackAccumulator.AccumulateGetItems(
                rows, 1, 0, false, current, Grant(200, 2));
            if (r.PlayTrackNewValues[key] != 6)
            {
                throw new Exception($"expected accumulated 6, got {r.PlayTrackNewValues[key]}");
            }
        }

        private static void TestAccumulateRowlessDefaultsToFirstQuest()
        {
            var rows = new List<CmsMainQuestRow> { GetItemQuest(1, 100, 5), GetItemQuest(2, 200, 5) };
            // currentQuestNo 0 (rowless) → 첫 퀘스트(1)로 적립 (서버 MainQuestArr[0] 미러)
            TrackAccumulationResult r = TrackAccumulator.AccumulateGetItems(
                rows, 0, 0, false, EmptyTracks, Grant(100, 2));
            if (!r.MainQuestChanged || r.MainQuestNo != 1 || r.NewMainQuestCount != 2)
            {
                throw new Exception($"rowless should accumulate on quest 1, got no={r.MainQuestNo} count={r.NewMainQuestCount}");
            }
        }

        // --- 2) 로드 ---

        private static async UniTask TestLoadRowlessLazyDefault()
        {
            (LocalBackendImpl backend, long userId) = await NewBackendWithSave();
            try
            {
                var bus = new NetworkEventBus();
                TrackStatus captured = null;
                Action<TrackStatus> handler = s => captured = s;
                bus.Subscribe(handler);

                var track = NewTrackBackend(backend, bus, null);
                await track.LoadAndPublishAsync();

                if (captured == null)
                {
                    throw new Exception("TrackStatus was not published");
                }
                // lazy 기본값: 첫 CMS 퀘스트, count 0, rewarded false, play tracks 비어 있음
                int firstNo = FirstCmsQuestNo();
                if (captured.MainQuest == null || captured.MainQuest.No.Value != firstNo ||
                    captured.MainQuest.Count != 0 || captured.MainQuest.Rewarded)
                {
                    throw new Exception($"lazy default mismatch: {captured.MainQuest?.No.Value}/" +
                        $"{captured.MainQuest?.Count}/{captured.MainQuest?.Rewarded}");
                }
                if (captured.PlayTracks == null || captured.PlayTracks.Count != 0)
                {
                    throw new Exception("rowless play tracks should be empty");
                }

                // R1 미러: 로드가 행을 INSERT 하지 않는다
                await LocalBackendTestSupport.DrainAndResetPoolAsync();
                using (var raw = OpenRaw())
                {
                    int mq = raw.ExecuteScalar<int>(
                        "SELECT COUNT(*) FROM main_quests WHERE user_id = ?", userId);
                    int pt = raw.ExecuteScalar<int>(
                        "SELECT COUNT(*) FROM play_tracks WHERE user_id = ?", userId);
                    if (mq != 0 || pt != 0)
                    {
                        throw new Exception($"load must not insert rows (main_quests={mq}, play_tracks={pt})");
                    }
                }
            }
            finally
            {
                await LocalBackendTestSupport.DrainAndResetPoolAsync();
            }
        }

        private static async UniTask TestLoadSeededRows()
        {
            (LocalBackendImpl backend, long userId) = await NewBackendWithSave();
            try
            {
                // 시드: 진행 중(미보상) 행 + play_tracks JSON. rewarded=0 이어야 한다 —
                // rewarded 인 현재 퀘스트는 "완료" 로 간주되어 로더가 다음 퀘스트로 전진·
                // 영속하므로(LocalTrackBackend RefreshMainQuest 케이스 b, 서버 재개 미러),
                // 시드한 No 가 그대로 왕복되려면 미보상 진행중이어야 한다.
                await LocalBackendTestSupport.DrainAndResetPoolAsync();
                using (var raw = OpenRaw())
                {
                    raw.Execute(
                        "INSERT INTO main_quests (user_id, main_quest_no, count, rewarded, state) " +
                        "VALUES (?, ?, ?, ?, ?)", userId, 2, 4, 0, (int)EQuestState.InProgress);
                    raw.Execute(
                        "INSERT INTO play_tracks (user_id, data) VALUES (?, ?)",
                        userId, "{\"2:100:0\":7}");
                }
                await LocalBackendTestSupport.DrainAndResetPoolAsync();

                var bus = new NetworkEventBus();
                TrackStatus captured = null;
                Action<TrackStatus> handler = s => captured = s;
                bus.Subscribe(handler);

                var track = NewTrackBackend(backend, bus, null);
                await track.LoadAndPublishAsync();

                if (captured == null || captured.MainQuest.No.Value != 2 ||
                    captured.MainQuest.Count != 4 || captured.MainQuest.Rewarded ||
                    captured.MainQuest.State != EQuestState.InProgress)
                {
                    throw new Exception($"seeded row mismatch: {captured?.MainQuest?.No.Value}/" +
                        $"{captured?.MainQuest?.Count}/{captured?.MainQuest?.Rewarded}/" +
                        $"{captured?.MainQuest?.State}");
                }
                if (captured.PlayTracks.Count != 1 || captured.PlayTracks[0].Key != "2:100:0" ||
                    captured.PlayTracks[0].Value != 7)
                {
                    throw new Exception("seeded play_tracks JSON did not round-trip");
                }
            }
            finally
            {
                await LocalBackendTestSupport.DrainAndResetPoolAsync();
            }
        }

        // --- 3) end-to-end same-tx 적립 (cheat 지급 경로) ---

        private static async UniTask TestCheatGrantAccumulatesSameTx()
        {
            (LocalBackendImpl backend, long userId) = await NewBackendWithSave();
            try
            {
                int stackItemNo = FirstStackItemNo();

                var bus = new NetworkEventBus();
                var cms = new CmsProvider();
                var itemDb = new LocalItemDatabase(backend);
                var itemModel = new LocalItemModel();
                List<ItemRow> itemRows = await itemDb.GetActiveSaveItemRowsAsync();
                itemModel.LoadFrom(itemRows, backend.ActiveSaveId.GetValueOrDefault());

                // fake 퀘스트 주입: 현재 퀘스트(1)=GetItem(cond=stackItemNo, cap 5),
                // 미래 퀘스트(2)=UsePlayTrack — 동시 검증 (현재 카운트 + 사전 적립)
                var track = NewTrackBackend(backend, bus, new List<CmsMainQuestRow>
                {
                    GetItemQuest(1, stackItemNo, 5),
                    GetItemQuest(2, stackItemNo, 9, usePlayTrack: true),
                }, itemModel);
                await track.LoadAndPublishAsync();

                // 적립 경로(ApplyAndPublish)는 온라인 패리티로 TrackDiffEvent 를 publish 한다
                // (전체 TrackStatus 스냅샷이 아니라 변경 delta). TrackStore.HandleTrackDiff 가
                // 온라인/localbackend 단일 병합 경로.
                FS1.Network.TrackDiffEvent captured = null;
                Action<FS1.Network.TrackDiffEvent> handler = e => captured = e;
                bus.Subscribe(handler);

                var mailDb = new LocalMailDatabase(backend, itemDb);
                // Fresh facility model/backend — these track tests don't place a storage
                // facility, so the storage gate's capacity is 0; the wiring just satisfies the
                // new ctor deps (cheat storageLevel delegates to the facility backend).
                var facilityModel = new LocalFacilityModel();
                var crewDb = new LocalCrewDatabase(backend); // satisfies the new assignCrew ctor deps
                var crewModel = new LocalCrewModel();
                var fleetModel = new LocalFleetModel();
                var rebuilder = new LocalAssignmentRebuilder(backend, crewDb, crewModel, facilityModel, fleetModel, cms);
                var facilityFleetDb = new LocalFleetDatabase(backend);
                var facilityBackend = new LocalFacilityBackend(
                    backend, new LocalFacilityDatabase(backend, itemDb, crewDb, facilityFleetDb), bus, cms,
                    itemModel, facilityModel, track,
                    crewModel, crewDb, rebuilder, fleetModel, facilityFleetDb, new LocalItemWorld(itemModel, cms), new LocalFleetWorld(fleetModel, cms, rebuilder), new LocalFacilityWorld(rebuilder));
                var mailModel = new LocalMailModel();
                var mail = new LocalMailBackend(
                    backend, bus, mailDb, cms, mailModel, facilityModel, crewModel, track, new LocalItemWorld(itemModel, cms), new LocalMailWorld(mailModel, cms));
                var cheat = new LocalCheatBackend(
                    backend, bus, cms, itemModel, facilityModel, crewModel, itemDb, mailDb, mail,
                    track, facilityBackend, new LocalItemWorld(itemModel, cms));

                var resp = await cheat.CheatItemAsync(new ItemNo(stackItemNo), 3);
                if (!resp.IsSuccess)
                {
                    throw new Exception("cheat grant failed");
                }

                // (a) TrackDiffEvent 가 publish 되고 카운트/사전 적립 delta 가 반영
                string key = TrackAccumulator.PlayTrackKey(ETrackingType.GetItem, stackItemNo, 0);
                if (captured == null || captured.TrackDiff == null)
                {
                    throw new Exception("TrackDiffEvent was not published after the grant");
                }
                if (captured.TrackDiff.MainQuest == null ||
                    captured.TrackDiff.MainQuest.No.Value != 1 ||
                    captured.TrackDiff.MainQuest.Count != 3)
                {
                    throw new Exception($"expected quest1 count 3 in diff, got " +
                        $"{captured.TrackDiff.MainQuest?.No.Value}/{captured.TrackDiff.MainQuest?.Count}");
                }
                bool foundKey = false;
                foreach (PlayTrack pt in captured.TrackDiff.PlayTracks)
                {
                    if (pt.Key == key && pt.Value == 3)
                    {
                        foundKey = true;
                    }
                }
                if (!foundKey)
                {
                    throw new Exception($"expected play track {key}=3 in published diff");
                }

                // (b) same-tx 영속화: cheat tx 와 함께 main_quests/play_tracks 행이 기록됨
                await LocalBackendTestSupport.DrainAndResetPoolAsync();
                using (var raw = OpenRaw())
                {
                    long dbCount = raw.ExecuteScalar<long>(
                        "SELECT count FROM main_quests WHERE user_id = ?", userId);
                    if (dbCount != 3)
                    {
                        throw new Exception($"main_quests.count expected 3, got {dbCount}");
                    }
                    string json = raw.ExecuteScalar<string>(
                        "SELECT data FROM play_tracks WHERE user_id = ?", userId);
                    if (json == null || !json.Contains($"\"{key}\":3"))
                    {
                        throw new Exception($"play_tracks json missing {key}=3: {json}");
                    }
                }
            }
            finally
            {
                await LocalBackendTestSupport.DrainAndResetPoolAsync();
            }
        }

        // --- 보상 + goto end-to-end (서버 reward/goto 플로우의 localbackend 미러) ---

        // fake 퀘스트 2개로 전체 시나리오를 한 번에 검증:
        //   q1 = HasItem(cond=stackItemNo, need 2, 보상 stackItemNo x10)
        //   q2 = GetItem(cond=stackItemNo, cap 5, 보상 없음)
        // 흐름: q1 미완료 보상 거부 → 치트 2개 지급(q1 충족; q1 은 HasItem 이라 GetItem
        // 적립과 무관하게 실 보유로 판정) → q1 보상(아이템 +10 지급, q2 로 진행 — 보상
        // self-grant 는 GetItem 적립 면제이므로 q2 count 는 0) → q2 미완료 보상 거부 →
        // 치트 5개 지급(q2 count 5 캡) → q2 보상(마지막 퀘스트 — rewarded=true 로 머무름)
        // → 중복 보상 거부 → goto(1) 성공(rewarded 클리어) → 같은 퀘스트 goto 거부 →
        // 미존재 퀘스트 goto 거부. DB 행은 단계마다 raw SELECT 로 검증.
        private static async UniTask TestRewardAndGoToFlow()
        {
            (LocalBackendImpl backend, long userId) = await NewBackendWithSave();
            try
            {
                int stackItemNo = FirstStackItemNo();

                // New-Game 시드가 이 아이템을 이미 지급했을 수 있다 (FirstStackItemNo 는
                // 기본 지급 아이템일 수 있음) — HasItem 미완료 상태를 보장하기 위해
                // QuestCount 를 "현재 보유 + 2" 로 동적 설정한다.
                long owned0 = await OwnedAmount(backend, userId, stackItemNo);

                var bus = new NetworkEventBus();
                var cms = new CmsProvider();
                var itemDb = new LocalItemDatabase(backend);
                var itemModel = new LocalItemModel();
                List<ItemRow> itemRows = await itemDb.GetActiveSaveItemRowsAsync();
                itemModel.LoadFrom(itemRows, backend.ActiveSaveId.GetValueOrDefault());

                var q1 = new CmsMainQuestRow
                {
                    No = 1,
                    TrackingType = ETrackingType.HasItem,
                    ConditionValue1 = stackItemNo,
                    QuestCount = (int)owned0 + 2,
                    RewardItemNos = new List<int> { stackItemNo },
                    RewardItemAmounts = new List<int> { 10 },
                };
                var q2 = GetItemQuest(2, stackItemNo, 5);

                var track = NewTrackBackend(
                    backend, bus, new List<CmsMainQuestRow> { q1, q2 }, itemModel);
                await track.LoadAndPublishAsync();

                var mailDb = new LocalMailDatabase(backend, itemDb);
                // Fresh facility model/backend — these track tests don't place a storage
                // facility, so the storage gate's capacity is 0; the wiring just satisfies the
                // new ctor deps (cheat storageLevel delegates to the facility backend).
                var facilityModel = new LocalFacilityModel();
                var crewDb2 = new LocalCrewDatabase(backend); // satisfies the new assignCrew ctor deps
                var crewModel2 = new LocalCrewModel();
                var fleetModel2 = new LocalFleetModel();
                var rebuilder2 = new LocalAssignmentRebuilder(backend, crewDb2, crewModel2, facilityModel, fleetModel2, cms);
                var facilityFleetDb2 = new LocalFleetDatabase(backend);
                var facilityBackend = new LocalFacilityBackend(
                    backend, new LocalFacilityDatabase(backend, itemDb, crewDb2, facilityFleetDb2), bus, cms,
                    itemModel, facilityModel, track,
                    crewModel2, crewDb2, rebuilder2, fleetModel2, facilityFleetDb2, new LocalItemWorld(itemModel, cms), new LocalFleetWorld(fleetModel2, cms, rebuilder2), new LocalFacilityWorld(rebuilder2));
                var mailModel = new LocalMailModel();
                var mail = new LocalMailBackend(
                    backend, bus, mailDb, cms, mailModel, facilityModel, crewModel2, track, new LocalItemWorld(itemModel, cms), new LocalMailWorld(mailModel, cms));
                var cheat = new LocalCheatBackend(
                    backend, bus, cms, itemModel, facilityModel, crewModel2, itemDb, mailDb, mail,
                    track, facilityBackend, new LocalItemWorld(itemModel, cms));

                // (1) q1(HasItem need 2) 미충족 — 보상 거부 (quest_incomplete).
                var reject = await track.RewardMainQuestAsync();
                if (reject.IsSuccess ||
                    reject.ErrorData.Info.Code != EErrorCode.QuestIncomplete)
                {
                    throw new Exception("incomplete q1 reward should reject QuestIncomplete");
                }

                // (2) 치트로 조건 아이템 2개 → q1 충족. (q2 의 GetItem 적립도 함께 +2 —
                // 현재 퀘스트는 q1 이므로 q2 count 는 아직 0; 사전 적립은 UPT 행에만
                // 해당하므로 비 UPT 인 q2 는 적립 안 됨.)
                long ownedBefore = await OwnedAmount(backend, userId, stackItemNo);
                var grantResp = await cheat.CheatItemAsync(new ItemNo(stackItemNo), 2);
                if (!grantResp.IsSuccess)
                {
                    throw new Exception("cheat grant failed");
                }

                // (3) q1 보상: +10 지급, q2 로 진행, q2 count 0 (보상 self-grant 미적립 —
                // GO_RULE 면제 검증: 보상 아이템 == q2 의 GetItem 조건 아이템).
                TrackStatus captured = null;
                Action<TrackStatus> trackHandler = s => captured = s;
                bus.Subscribe(trackHandler);
                IReadOnlyList<Item> diffCaptured = null;
                Action<ItemDiffEvent> diffHandler = e => diffCaptured = e.Items;
                bus.Subscribe(diffHandler);

                var reward1 = await track.RewardMainQuestAsync();
                if (!reward1.IsSuccess || reward1.Data.NewMainQuestNo.Value != 2 ||
                    reward1.Data.Rewarded)
                {
                    throw new Exception($"q1 reward expected advance to 2, got " +
                        $"{reward1.Data?.NewMainQuestNo.Value}/{reward1.Data?.Rewarded}");
                }
                if (captured == null || captured.MainQuest.No.Value != 2 ||
                    captured.MainQuest.Count != 0 || captured.MainQuest.Rewarded)
                {
                    throw new Exception("TrackStatus after q1 reward should be {2,0,false} " +
                        "(reward self-grant must NOT accumulate — GO_RULE exemption)");
                }
                if (diffCaptured == null || diffCaptured.Count != 1 ||
                    (long)diffCaptured[0].Amount != 10)
                {
                    throw new Exception("ItemDiffEvent should carry the +10 reward delta");
                }
                long ownedAfter = await OwnedAmount(backend, userId, stackItemNo);
                if (ownedAfter != ownedBefore + 2 + 10)
                {
                    throw new Exception($"items row expected +12, got {ownedBefore} -> {ownedAfter}");
                }
                await AssertMainQuestRow(backend, userId, 2, 0, 0);

                // (4) q2(GetItem cap 5) count 0 — 보상 거부.
                reject = await track.RewardMainQuestAsync();
                if (reject.IsSuccess ||
                    reject.ErrorData.Info.Code != EErrorCode.QuestIncomplete)
                {
                    throw new Exception("incomplete q2 reward should reject QuestIncomplete");
                }

                // (5) 치트 5개 → q2 적립 5 (캡) → 보상: 마지막 퀘스트 — rewarded=true 로
                // 머무르며 state 는 현재 값 유지 (q2 는 Prev==0 파생 in_progress).
                await cheat.CheatItemAsync(new ItemNo(stackItemNo), 5);
                var reward2 = await track.RewardMainQuestAsync();
                if (!reward2.IsSuccess || reward2.Data.NewMainQuestNo.Value != 2 ||
                    !reward2.Data.Rewarded || reward2.Data.State != EQuestState.InProgress)
                {
                    throw new Exception("last-quest reward expected {2, rewarded:true, in_progress}");
                }
                await AssertMainQuestRow(backend, userId, 2, 5, 1,
                    (int)EQuestState.InProgress);

                // (6) 중복 보상 → already_rewarded; 전체 완료 후 accept 도 already_rewarded.
                reject = await track.RewardMainQuestAsync();
                if (reject.IsSuccess ||
                    reject.ErrorData.Info.Code != EErrorCode.AlreadyRewarded)
                {
                    throw new Exception("double reward should reject AlreadyRewarded");
                }
                var acceptReject = await track.AcceptMainQuestAsync(default);
                if (acceptReject.IsSuccess ||
                    acceptReject.ErrorData.Info.Code != EErrorCode.AlreadyRewarded)
                {
                    throw new Exception("accept after all rewarded should reject AlreadyRewarded");
                }

                // (7) goto 1: 성공 + rewarded 클리어 (DB rewarded=0 과 메모리 동기화 —
                // 서버 cheat 핸들러의 명시적 Rewarded=false 동기화 미러). state 는
                // 부여 규칙 재파생 (q1 은 Prev==0 → in_progress).
                var goTo = await cheat.CheatMainQuestGoToAsync(new MainQuestNo(1));
                if (!goTo.IsSuccess || goTo.Data.NewMainQuestNo.Value != 1)
                {
                    throw new Exception("goto 1 should succeed");
                }
                if (captured.MainQuest.No.Value != 1 || captured.MainQuest.Count != 0 ||
                    captured.MainQuest.Rewarded ||
                    captured.MainQuest.State != EQuestState.InProgress)
                {
                    throw new Exception("TrackStatus after goto should be {1,0,false,in_progress}");
                }
                await AssertMainQuestRow(backend, userId, 1, 0, 0,
                    (int)EQuestState.InProgress);

                // (8) 같은 퀘스트 goto / 미존재 퀘스트 goto → invalid_param_ignored.
                var sameGoTo = await cheat.CheatMainQuestGoToAsync(new MainQuestNo(1));
                if (sameGoTo.IsSuccess ||
                    sameGoTo.ErrorData.Info.Code != EErrorCode.InvalidParamIgnored)
                {
                    throw new Exception("same-quest goto should reject InvalidParamIgnored");
                }
                var unknownGoTo = await cheat.CheatMainQuestGoToAsync(new MainQuestNo(99));
                if (unknownGoTo.IsSuccess ||
                    unknownGoTo.ErrorData.Info.Code != EErrorCode.InvalidParamIgnored)
                {
                    throw new Exception("unknown-quest goto should reject InvalidParamIgnored");
                }
            }
            finally
            {
                await LocalBackendTestSupport.DrainAndResetPoolAsync();
            }
        }

        // 로더의 R10 advance: rewarded 상태 + CMS 에 다음 행 존재 → 다음 순번으로 재개 +
        // 영속화 (서버 RefreshMainQuest 미러).
        private static async UniTask TestLoaderR10Advance()
        {
            (LocalBackendImpl backend, long userId) = await NewBackendWithSave();
            try
            {
                // 시드: 퀘스트 2 전체 완료(rewarded) 상태.
                await LocalBackendTestSupport.DrainAndResetPoolAsync();
                using (var raw = OpenRaw())
                {
                    raw.Execute(
                        "INSERT INTO main_quests (user_id, main_quest_no, count, rewarded) " +
                        "VALUES (?, ?, ?, ?)", userId, 2, 5, 1);
                }
                await LocalBackendTestSupport.DrainAndResetPoolAsync();

                var bus = new NetworkEventBus();
                TrackStatus captured = null;
                Action<TrackStatus> handler = s => captured = s;
                bus.Subscribe(handler);

                // CMS 확장: 행 3 이 추가된 상태로 로드 → No+1=3 으로 재개.
                int stackItemNo = FirstStackItemNo();
                var track = NewTrackBackend(backend, bus, new List<CmsMainQuestRow>
                {
                    GetItemQuest(1, stackItemNo, 5),
                    GetItemQuest(2, stackItemNo, 5),
                    GetItemQuest(3, stackItemNo, 7),
                });
                await track.LoadAndPublishAsync();

                // 확장 전진의 state 도 부여 규칙 파생 (q3 은 Prev==0 → in_progress)
                if (captured == null || captured.MainQuest.No.Value != 3 ||
                    captured.MainQuest.Count != 0 || captured.MainQuest.Rewarded ||
                    captured.MainQuest.State != EQuestState.InProgress)
                {
                    throw new Exception($"R10 expected resume at {{3,0,false,in_progress}}, got " +
                        $"{captured?.MainQuest?.No.Value}/{captured?.MainQuest?.Count}/" +
                        $"{captured?.MainQuest?.Rewarded}/{captured?.MainQuest?.State}");
                }
                await AssertMainQuestRow(backend, userId, 3, 0, 0,
                    (int)EQuestState.InProgress);
            }
            finally
            {
                await LocalBackendTestSupport.DrainAndResetPoolAsync();
            }
        }

        // raw SELECT 로 main_quests 행 검증. raw 키드 커넥션을 여는 모든 헬퍼는 먼저
        // 풀을 드레인한다 (LocalBackendTestSupport — 에디터 크래시 가드).
        // state: -1 = 검사 생략, 그 외 = quest_state int 일치 요구.
        // auto-finish 완료(/track/mainquest/complete)의 localbackend 미러 검증:
        //   q1 = HasItem auto-finish(보상 없음, QuestCount = 보유+2 → 초기 미충족)
        //   q2 = HasItem 비-auto-finish
        // reward 거부(QuestAutoFinishOnly) → 미충족 complete 거부(QuestIncomplete) → 치트 2개로
        // 충족 → complete 성공(q2 전진, 아이템 무지급) → q2 complete 거부(QuestNotAutoFinish).
        private static async UniTask TestCompleteAutoFinishFlow()
        {
            (LocalBackendImpl backend, long userId) = await NewBackendWithSave();
            try
            {
                int stackItemNo = FirstStackItemNo();

                var bus = new NetworkEventBus();
                var cms = new CmsProvider();
                var itemDb = new LocalItemDatabase(backend);
                var itemModel = new LocalItemModel();
                List<ItemRow> itemRows = await itemDb.GetActiveSaveItemRowsAsync();
                itemModel.LoadFrom(itemRows, backend.ActiveSaveId.GetValueOrDefault());

                long owned0 = await OwnedAmount(backend, userId, stackItemNo);

                var q1 = new CmsMainQuestRow
                {
                    No = 1,
                    TrackingType = ETrackingType.HasItem,
                    ConditionValue1 = stackItemNo,
                    QuestCount = (int)owned0 + 2,
                    IsAutoFinishOnComplete = true,
                };
                var q2 = new CmsMainQuestRow
                {
                    No = 2,
                    TrackingType = ETrackingType.HasItem,
                    ConditionValue1 = stackItemNo,
                    QuestCount = (int)owned0 + 999, // 비-auto-finish; complete 가 가드에서 거부됨
                };

                var track = NewTrackBackend(
                    backend, bus, new List<CmsMainQuestRow> { q1, q2 }, itemModel);
                await track.LoadAndPublishAsync();

                var mailDb = new LocalMailDatabase(backend, itemDb);
                var facilityModel = new LocalFacilityModel();
                var crewDb2 = new LocalCrewDatabase(backend);
                var crewModel2 = new LocalCrewModel();
                var fleetModel2 = new LocalFleetModel();
                var rebuilder2 = new LocalAssignmentRebuilder(
                    backend, crewDb2, crewModel2, facilityModel, fleetModel2, cms);
                var facilityFleetDb2b = new LocalFleetDatabase(backend);
                var facilityBackend = new LocalFacilityBackend(
                    backend, new LocalFacilityDatabase(backend, itemDb, crewDb2, facilityFleetDb2b), bus, cms,
                    itemModel, facilityModel, track, crewModel2, crewDb2, rebuilder2,
                    fleetModel2, facilityFleetDb2b, new LocalItemWorld(itemModel, cms), new LocalFleetWorld(fleetModel2, cms, rebuilder2), new LocalFacilityWorld(rebuilder2));
                var mailModel = new LocalMailModel();
                var mail = new LocalMailBackend(
                    backend, bus, mailDb, cms, mailModel, facilityModel, crewModel2, track, new LocalItemWorld(itemModel, cms), new LocalMailWorld(mailModel, cms));
                var cheat = new LocalCheatBackend(
                    backend, bus, cms, itemModel, facilityModel, crewModel2, itemDb, mailDb, mail,
                    track, facilityBackend, new LocalItemWorld(itemModel, cms));

                // (1) q1 은 auto-finish — reward 는 거부(QuestAutoFinishOnly).
                var rewardReject = await track.RewardMainQuestAsync();
                if (rewardReject.IsSuccess ||
                    rewardReject.ErrorData.Info.Code != EErrorCode.QuestAutoFinishOnly)
                {
                    throw new Exception("auto-finish reward should reject QuestAutoFinishOnly");
                }

                // (2) q1 미충족 — complete 거부(QuestIncomplete).
                var incompleteReject = await track.CompleteMainQuestAsync(default);
                if (incompleteReject.IsSuccess ||
                    incompleteReject.ErrorData.Info.Code != EErrorCode.QuestIncomplete)
                {
                    throw new Exception("incomplete auto-finish complete should reject QuestIncomplete");
                }

                // (3) 치트 2개 지급 → q1 충족. complete → q2 로 전진, 아이템 무지급.
                var grant = await cheat.CheatItemAsync(new ItemNo(stackItemNo), 2);
                if (!grant.IsSuccess)
                {
                    throw new Exception("cheat grant failed");
                }
                long ownedAfterGrant = await OwnedAmount(backend, userId, stackItemNo);

                var complete = await track.CompleteMainQuestAsync(default);
                if (!complete.IsSuccess || complete.Data.NewMainQuestNo.Value != 2 ||
                    complete.Data.Rewarded)
                {
                    throw new Exception("auto-finish complete expected advance to 2 (not rewarded), got " +
                        $"{complete.Data?.NewMainQuestNo.Value}/{complete.Data?.Rewarded}");
                }
                long ownedAfterComplete = await OwnedAmount(backend, userId, stackItemNo);
                if (ownedAfterComplete != ownedAfterGrant)
                {
                    throw new Exception(
                        $"complete must NOT grant items: {ownedAfterGrant} -> {ownedAfterComplete}");
                }
                await AssertMainQuestRow(backend, userId, 2, 0, 0);

                // (4) q2 는 비-auto-finish — complete 거부(QuestNotAutoFinish).
                var notAutoReject = await track.CompleteMainQuestAsync(default);
                if (notAutoReject.IsSuccess ||
                    notAutoReject.ErrorData.Info.Code != EErrorCode.QuestNotAutoFinish)
                {
                    throw new Exception("non-auto-finish complete should reject QuestNotAutoFinish");
                }
            }
            finally
            {
                await LocalBackendTestSupport.DrainAndResetPoolAsync();
            }
        }

        private static async UniTask AssertMainQuestRow(
            LocalBackendImpl backend, long userId, int no, long count, int rewarded,
            int state = -1)
        {
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                List<MainQuestStateRow> rows = raw.Query<MainQuestStateRow>(
                    "SELECT user_id, main_quest_no, count, state, rewarded " +
                    "FROM main_quests WHERE user_id = ?", userId);
                if (rows.Count != 1 || rows[0].MainQuestNo != no ||
                    rows[0].Count != count || rows[0].Rewarded != rewarded ||
                    (state >= 0 && rows[0].State != state))
                {
                    throw new Exception(
                        $"main_quests row expected ({no},{count},{rewarded},state:{state}), got " +
                        (rows.Count == 1
                            ? $"({rows[0].MainQuestNo},{rows[0].Count},{rows[0].Rewarded}," +
                              $"state:{rows[0].State})"
                            : $"{rows.Count} rows"));
                }
            }
        }

        // raw SELECT 로 stack 아이템 보유량 합산 (드레인 후 raw 접근 — 위와 동일 가드).
        private static async UniTask<long> OwnedAmount(
            LocalBackendImpl backend, long userId, int itemNo)
        {
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                return raw.ExecuteScalar<long>(
                    "SELECT IFNULL(SUM(amount), 0) FROM items WHERE user_id = ? AND item_no = ?",
                    userId, itemNo);
            }
        }

        // PlaceFacility(상태형) 보상 완료 판정 end-to-end (서버 IsMainQuestCompleted 미러):
        // facility_no==ConditionValue1 && state>=Placed 인 시설 수로 판정. 인벤토리 상태
        // (state<Placed)와 다른 facility_no 는 카운트에서 제외. 시드 행을 facilityBackend 로
        // 로드해 track 과 facilityModel 인스턴스를 공유시킨다.
        private static async UniTask TestPlaceFacilityRewardCompletion()
        {
            (LocalBackendImpl backend, long userId) = await NewBackendWithSave();
            try
            {
                // 실 CMS facility_no 2개 (로드/리빌더 경로의 cms.GetFacility 가 null 이 아니도록).
                var facRows = new List<CmsFacilityRow>(CmsManager.GetAllFacilityRows());
                if (facRows.Count < 2)
                {
                    throw new Exception("need >= 2 CMS facility rows for this test");
                }
                int facA = facRows[0].No; // 대상 타입
                int facB = facRows[1].No; // 다른 타입(제외)

                // New-Game 시드 기본 시설을 비우고 알려진 행만 시드: A 배치 2 + A 인벤토리 1
                // (제외) + B 배치 1(제외). facility_id 는 충돌 회피를 위해 높은 값 사용.
                await LocalBackendTestSupport.DrainAndResetPoolAsync();
                using (var raw = OpenRaw())
                {
                    raw.Execute("DELETE FROM facilities WHERE user_id = ?", userId);
                    SeedFacilityRow(raw, userId, 900001, facA, (int)EFacilityState.Placed);
                    SeedFacilityRow(raw, userId, 900002, facA, (int)EFacilityState.Placed);
                    SeedFacilityRow(raw, userId, 900003, facA, (int)EFacilityState.Inventory);
                    SeedFacilityRow(raw, userId, 900004, facB, (int)EFacilityState.Placed);
                }

                var bus = new NetworkEventBus();
                var cms = new CmsProvider();
                var itemDb = new LocalItemDatabase(backend);
                var itemModel = new LocalItemModel();
                itemModel.LoadFrom(await itemDb.GetActiveSaveItemRowsAsync(),
                    backend.ActiveSaveId.GetValueOrDefault());

                // 공유 facilityModel — facilityBackend 가 시드 행을 로드하고 track 이 같은
                // 인스턴스를 읽어 PlaceFacility 완료 판정을 한다.
                var facilityModel = new LocalFacilityModel();

                // (a) 미완료: PlaceFacility(facA, need 3) — A 배치 2개 < 3 → 거부.
                //     인벤토리 A(1) + 다른 타입 B(1) 가 카운트되면 3/4 가 되어 통과하므로,
                //     거부는 둘 다 제외됨을 증명한다.
                var trackReject = NewTrackBackend(backend, bus, new List<CmsMainQuestRow>
                {
                    new CmsMainQuestRow
                    {
                        No = 1, TrackingType = ETrackingType.PlaceFacility,
                        ConditionValue1 = facA, QuestCount = 3,
                    },
                }, itemModel, facilityModel);

                var crewDb = new LocalCrewDatabase(backend);
                var crewModel = new LocalCrewModel();
                var fleetModel = new LocalFleetModel();
                var rebuilder = new LocalAssignmentRebuilder(
                    backend, crewDb, crewModel, facilityModel, fleetModel, cms);
                var facilityFleetDbR = new LocalFleetDatabase(backend);
                var facilityBackend = new LocalFacilityBackend(
                    backend, new LocalFacilityDatabase(backend, itemDb, crewDb, facilityFleetDbR), bus, cms,
                    itemModel, facilityModel, trackReject, crewModel, crewDb, rebuilder,
                    fleetModel, facilityFleetDbR, new LocalItemWorld(itemModel, cms), new LocalFleetWorld(fleetModel, cms, rebuilder), new LocalFacilityWorld(rebuilder));
                await facilityBackend.LoadAndPublishAsync();

                await trackReject.LoadAndPublishAsync();
                var reject = await trackReject.RewardMainQuestAsync();
                if (reject.IsSuccess ||
                    reject.ErrorData.Info.Code != EErrorCode.QuestIncomplete)
                {
                    throw new Exception("PlaceFacility need 3 with 2 placed should reject " +
                        "QuestIncomplete (inventory + other-type must be excluded)");
                }

                // (b) 완료: PlaceFacility(facA, need 2) — A 배치 2개 >= 2 → 성공.
                var trackPass = NewTrackBackend(backend, bus, new List<CmsMainQuestRow>
                {
                    new CmsMainQuestRow
                    {
                        No = 1, TrackingType = ETrackingType.PlaceFacility,
                        ConditionValue1 = facA, QuestCount = 2,
                        RewardItemNos = new List<int>(), RewardItemAmounts = new List<int>(),
                    },
                }, itemModel, facilityModel);
                await trackPass.LoadAndPublishAsync();
                var pass = await trackPass.RewardMainQuestAsync();
                if (!pass.IsSuccess)
                {
                    throw new Exception("PlaceFacility need 2 with 2 placed should succeed, got " +
                        $"{pass.ErrorData?.Info.Code}");
                }
            }
            finally
            {
                await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            }
        }

        // facilities 행 1개를 raw 키 연결로 시드 (RunLocalFacilityTests.SeedFacility 미러).
        // producing_start_unix_sec 는 NULL, opt 는 '{}' (NOT NULL 기본).
        private static void SeedFacilityRow(
            SQLite.SQLiteConnection raw, long userId, long facilityId, int facilityNo, int state)
        {
            raw.Execute(
                "INSERT INTO facilities (user_id, facility_id, facility_no, state, pos_x, " +
                "pos_y, production_no, produced_count, producing_start_unix_sec, opt) " +
                "VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?)",
                userId, facilityId, facilityNo, state, 0, 0, 0, 0, null, "{}");
        }

        // --- harness ---

        private static async UniTask<(LocalBackendImpl backend, long userId)> NewBackendWithSave()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            var backend = new LocalBackendImpl();
            var clock = new GameClock();
            var saveBackend = new LocalSaveBackend(backend, clock, new CmsProvider(), NewSaveDb(backend));

            NewSaveResult result = await saveBackend.CreateNewSaveAsync(TestSteamId, CancellationToken.None);
            if (!result.IsSuccess)
            {
                throw new Exception($"CreateNew IsSuccess=false, Error={result.Error}");
            }
            return (backend, result.SaveId.Value.Value);
        }

        // --- ready/accept 플로우 (서버 accept 테스트의 localbackend 미러) ---

        // fake 퀘스트: q1 = GetItem(Prev=5 → ready 시작, cap 5), q2 = GetItem(Prev=0 →
        // 전진 시 in_progress). 흐름: 로드(ready 파생, 행 없음) → ready 적립(최초 INSERT 가
        // ready 보존) → accept(in_progress 전이 + DB) → 멱등 재호출 → 캡 적립 → q1 보상
        // (q2 전진, ack.State=in_progress) → q2 보상(마지막, rewarded) → accept 거부.
        private static async UniTask TestReadyAcceptFlow()
        {
            (LocalBackendImpl backend, long userId) = await NewBackendWithSave();
            try
            {
                int stackItemNo = FirstStackItemNo();

                var bus = new NetworkEventBus();
                var cms = new CmsProvider();
                var itemDb = new LocalItemDatabase(backend);
                var itemModel = new LocalItemModel();
                List<ItemRow> itemRows = await itemDb.GetActiveSaveItemRowsAsync();
                itemModel.LoadFrom(itemRows, backend.ActiveSaveId.GetValueOrDefault());

                var track = NewTrackBackend(backend, bus, new List<CmsMainQuestRow>
                {
                    GetItemQuest(1, stackItemNo, 5, prevStartDialogueNo: 5),
                    GetItemQuest(2, stackItemNo, 99),
                }, itemModel);

                TrackStatus captured = null;
                Action<TrackStatus> handler = s => captured = s;
                bus.Subscribe(handler);

                // (1) 로드: Prev!=0 → ready 파생, 행 INSERT 없음 (lazy)
                await track.LoadAndPublishAsync();
                if (captured == null || captured.MainQuest.State != EQuestState.Ready)
                {
                    throw new Exception($"load expected ready, got {captured?.MainQuest?.State}");
                }
                await LocalBackendTestSupport.DrainAndResetPoolAsync();
                using (var raw = OpenRaw())
                {
                    int mq = raw.ExecuteScalar<int>(
                        "SELECT COUNT(*) FROM main_quests WHERE user_id = ?", userId);
                    if (mq != 0)
                    {
                        throw new Exception("derive must not insert a row");
                    }
                }

                // (2) ready 적립: state 게이트 없음 + 최초 INSERT 가 ready(0) 보존
                var mailDb = new LocalMailDatabase(backend, itemDb);
                // Fresh facility model/backend — these track tests don't place a storage
                // facility, so the storage gate's capacity is 0; the wiring just satisfies the
                // new ctor deps (cheat storageLevel delegates to the facility backend).
                var facilityModel = new LocalFacilityModel();
                var crewDb3 = new LocalCrewDatabase(backend); // satisfies the new assignCrew ctor deps
                var crewModel3 = new LocalCrewModel();
                var fleetModel3 = new LocalFleetModel();
                var rebuilder3 = new LocalAssignmentRebuilder(backend, crewDb3, crewModel3, facilityModel, fleetModel3, cms);
                var facilityFleetDb3 = new LocalFleetDatabase(backend);
                var facilityBackend = new LocalFacilityBackend(
                    backend, new LocalFacilityDatabase(backend, itemDb, crewDb3, facilityFleetDb3), bus, cms,
                    itemModel, facilityModel, track,
                    crewModel3, crewDb3, rebuilder3, fleetModel3, facilityFleetDb3, new LocalItemWorld(itemModel, cms), new LocalFleetWorld(fleetModel3, cms, rebuilder3), new LocalFacilityWorld(rebuilder3));
                var mailModel = new LocalMailModel();
                var mail = new LocalMailBackend(
                    backend, bus, mailDb, cms, mailModel, facilityModel, crewModel3, track, new LocalItemWorld(itemModel, cms), new LocalMailWorld(mailModel, cms));
                var cheat = new LocalCheatBackend(
                    backend, bus, cms, itemModel, facilityModel, crewModel3, itemDb, mailDb, mail,
                    track, facilityBackend, new LocalItemWorld(itemModel, cms));

                // 적립은 이제 TrackDiffEvent 로 publish 된다 (온라인 패리티) — 전체 TrackStatus
                // 스냅샷이 아니다. 이 스텝만 별도 핸들러로 diff 를 캡처해 검증한다 (load/accept/
                // reward 는 여전히 TrackStatus 를 쓰므로 위의 captured 핸들러 유지).
                FS1.Network.TrackDiffEvent capturedDiff = null;
                Action<FS1.Network.TrackDiffEvent> diffHandler = e => capturedDiff = e;
                bus.Subscribe(diffHandler);
                NetworkResponse<CheatItem> grant;
                try
                {
                    grant = await cheat.CheatItemAsync(new ItemNo(stackItemNo), 2);
                }
                finally
                {
                    bus.Unsubscribe(diffHandler);
                }
                if (!grant.IsSuccess)
                {
                    throw new Exception("cheat grant failed");
                }
                // 적립은 state 를 바꾸지 않는다: diff 의 MainQuest 는 No+새 Count 만 의미가 있고
                // (HandleTrackDiff 가 Count 만 본다), 모델 state 는 ready 그대로 — DB 영속화로 확인.
                if (capturedDiff == null || capturedDiff.TrackDiff?.MainQuest == null ||
                    capturedDiff.TrackDiff.MainQuest.Count != 2)
                {
                    throw new Exception($"ready accumulation expected diff count 2, got " +
                        $"{capturedDiff?.TrackDiff?.MainQuest?.Count}");
                }
                await LocalBackendTestSupport.DrainAndResetPoolAsync();
                using (var raw = OpenRaw())
                {
                    int state = raw.ExecuteScalar<int>(
                        "SELECT state FROM main_quests WHERE user_id = ?", userId);
                    if (state != (int)EQuestState.Ready)
                    {
                        throw new Exception($"first INSERT must preserve ready(0), got {state}");
                    }
                }

                // (3) accept: ready → in_progress (count 보존) + DB 영속화
                var acceptResp = await track.AcceptMainQuestAsync(default);
                if (!acceptResp.IsSuccess ||
                    acceptResp.Data.MainQuest.State != EQuestState.InProgress ||
                    acceptResp.Data.MainQuest.Count != 2)
                {
                    throw new Exception($"accept expected in_progress count 2, got " +
                        $"{acceptResp.Data?.MainQuest?.State}/{acceptResp.Data?.MainQuest?.Count}");
                }
                if (captured.MainQuest.State != EQuestState.InProgress)
                {
                    throw new Exception("accept should republish TrackStatus with in_progress");
                }
                await LocalBackendTestSupport.DrainAndResetPoolAsync();
                using (var raw = OpenRaw())
                {
                    int state = raw.ExecuteScalar<int>(
                        "SELECT state FROM main_quests WHERE user_id = ?", userId);
                    if (state != (int)EQuestState.InProgress)
                    {
                        throw new Exception($"accept must persist in_progress(1), got {state}");
                    }
                }

                // (4) 멱등 재호출 — no-op 성공
                var idem = await track.AcceptMainQuestAsync(default);
                if (!idem.IsSuccess || idem.Data.MainQuest.State != EQuestState.InProgress)
                {
                    throw new Exception("idempotent accept should succeed as no-op");
                }

                // (5) 캡 적립 → q1 보상: q2 전진, ack.State = in_progress (q2 Prev==0)
                await cheat.CheatItemAsync(new ItemNo(stackItemNo), 10);
                var reward1 = await track.RewardMainQuestAsync();
                if (!reward1.IsSuccess || reward1.Data.NewMainQuestNo.Value != 2 ||
                    reward1.Data.State != EQuestState.InProgress)
                {
                    throw new Exception($"q1 reward expected advance to 2 in_progress, got " +
                        $"{reward1.Data?.NewMainQuestNo.Value}/{reward1.Data?.State}");
                }
                if (captured.MainQuest.No.Value != 2 ||
                    captured.MainQuest.State != EQuestState.InProgress)
                {
                    throw new Exception("advanced quest should publish in_progress");
                }

                // (6) q2 보상(마지막 퀘스트, GetItem cap 99 — 미충족) 은 거부되고,
                //     in_progress 상태에서 accept 는 여전히 멱등 성공해야 한다
                var reject = await track.RewardMainQuestAsync();
                if (reject.IsSuccess ||
                    reject.ErrorData.Info.Code != EErrorCode.QuestIncomplete)
                {
                    throw new Exception("incomplete q2 reward should reject");
                }
                var idem2 = await track.AcceptMainQuestAsync(default);
                if (!idem2.IsSuccess)
                {
                    throw new Exception("accept on advanced in_progress quest should no-op succeed");
                }
            }
            finally
            {
                await LocalBackendTestSupport.DrainAndResetPoolAsync();
            }
        }

        // prev==0 퀘스트의 행이 ready(0)로 저장돼 있어도 (컬럼 백필 DEFAULT 0, CMS Prev 값
        // 사후 변경) 로드가 in_progress 로 메모리 보정해 publish 한다 (서버 RefreshMainQuest
        // 정규화 미러). DB 는 건드리지 않는다.
        private static async UniTask TestNoDialogueNormalizeOnLoad()
        {
            (LocalBackendImpl backend, long userId) = await NewBackendWithSave();
            try
            {
                // 시드: q1(Prev==0) 인데 state=ready(0) 인 모순 행
                await LocalBackendTestSupport.DrainAndResetPoolAsync();
                using (var raw = OpenRaw())
                {
                    raw.Execute(
                        "INSERT INTO main_quests (user_id, main_quest_no, count, rewarded, state) " +
                        "VALUES (?, ?, ?, ?, ?)", userId, 1, 1, 0, (int)EQuestState.Ready);
                }
                await LocalBackendTestSupport.DrainAndResetPoolAsync();

                var bus = new NetworkEventBus();
                TrackStatus captured = null;
                Action<TrackStatus> handler = s => captured = s;
                bus.Subscribe(handler);

                var track = NewTrackBackend(backend, bus, new List<CmsMainQuestRow>
                {
                    GetItemQuest(1, 100, 5), // PrevStartDialogueNo == 0
                });
                await track.LoadAndPublishAsync();

                if (captured == null || captured.MainQuest.State != EQuestState.InProgress)
                {
                    throw new Exception(
                        $"normalize expected in_progress, got {captured?.MainQuest?.State}");
                }

                // DB 는 그대로 (메모리 보정만 — 다음 upsert 가 자연 영속화)
                await LocalBackendTestSupport.DrainAndResetPoolAsync();
                using (var raw = OpenRaw())
                {
                    int state = raw.ExecuteScalar<int>(
                        "SELECT state FROM main_quests WHERE user_id = ?", userId);
                    if (state != (int)EQuestState.Ready)
                    {
                        throw new Exception("normalize must not write the DB");
                    }
                }
            }
            finally
            {
                await LocalBackendTestSupport.DrainAndResetPoolAsync();
            }
        }

        // accept 시 클라가 앞서나간 경우(stale quest-no) — 스냅샷 반환 + DB write 없음.
        // 서버 guard(packet.MainQuestNo != 0 && != active) 의 localbackend 미러.
        private static async UniTask TestAcceptStaleQuestNo()
        {
            (LocalBackendImpl backend, long userId) = await NewBackendWithSave();
            try
            {
                // Seed: q1 in ready state (PrevStartDialogueNo=1 keeps it in ready after load)
                await LocalBackendTestSupport.DrainAndResetPoolAsync();
                using (var raw = OpenRaw())
                {
                    raw.Execute(
                        "INSERT INTO main_quests (user_id, main_quest_no, count, rewarded, state) " +
                        "VALUES (?, ?, ?, ?, ?)", userId, 1, 0, 0, (int)EQuestState.Ready);
                }
                await LocalBackendTestSupport.DrainAndResetPoolAsync();

                var bus = new NetworkEventBus();
                // Load item model first — IsModelFresh() requires itemModel.LoadedForSaveId to match.
                var itemDb = new LocalItemDatabase(backend);
                var itemModel = new LocalItemModel();
                List<ItemRow> itemRows = await itemDb.GetActiveSaveItemRowsAsync();
                itemModel.LoadFrom(itemRows, backend.ActiveSaveId.GetValueOrDefault());

                var track = NewTrackBackend(backend, bus, new List<CmsMainQuestRow>
                {
                    GetItemQuest(1, 100, 5, prevStartDialogueNo: 1), // Prev!=0 → stays ready
                }, itemModel);
                await track.LoadAndPublishAsync();

                // Mismatched no (99 ≠ active 1) → no-op success, snapshot returned
                var resp = await track.AcceptMainQuestAsync(new MainQuestNo(99));
                if (!resp.IsSuccess)
                {
                    throw new Exception(
                        $"stale quest-no should no-op succeed, got {resp.ErrorData?.Info?.Code}");
                }
                if (resp.Data.MainQuest.State != EQuestState.Ready)
                {
                    throw new Exception(
                        $"stale no-op should return ready, got {resp.Data.MainQuest.State}");
                }

                // DB must not be written
                await LocalBackendTestSupport.DrainAndResetPoolAsync();
                using (var raw = OpenRaw())
                {
                    int state = raw.ExecuteScalar<int>(
                        "SELECT state FROM main_quests WHERE user_id = ?", userId);
                    if (state != (int)EQuestState.Ready)
                    {
                        throw new Exception($"stale no-op must not write DB, got state {state}");
                    }
                }
            }
            finally
            {
                await LocalBackendTestSupport.DrainAndResetPoolAsync();
            }
        }

        private static LocalTrackBackend NewTrackBackend(
            LocalBackendImpl backend, NetworkEventBus bus,
            IReadOnlyList<CmsMainQuestRow> questRowsOverride,
            LocalItemModel itemModel = null,
            LocalFacilityModel facilityModel = null)
        {
            return NewTrackBackendFull(
                backend, bus, questRowsOverride,
                itemModel, facilityModel,
                fleetModel: null, crewModel: null);
        }

        // Extended factory that also accepts optional fleet/crew models for the
        // current-state completion tests (ArrivePort, HasCargo, HasItem-crew).
        // The existing NewTrackBackend delegates here so no duplication exists.
        private static LocalTrackBackend NewTrackBackendFull(
            LocalBackendImpl backend, NetworkEventBus bus,
            IReadOnlyList<CmsMainQuestRow> questRowsOverride,
            LocalItemModel itemModel = null,
            LocalFacilityModel facilityModel = null,
            LocalFleetModel fleetModel = null,
            LocalCrewModel crewModel = null)
        {
            // Resolve the model once and share it between the Track backend and its LocalItemWorld
            // (the single-instance cheat-defense invariant: the world must spend/grant against the
            // very model the loader fills, never a second copy).
            LocalItemModel resolvedItemModel = itemModel ?? new LocalItemModel();
            LocalFacilityModel resolvedFacilityModel = facilityModel ?? new LocalFacilityModel();
            LocalFleetModel resolvedFleetModel = fleetModel ?? new LocalFleetModel();
            LocalCrewModel resolvedCrewModel = crewModel ?? new LocalCrewModel();
            LocalTrackModel resolvedTrackModel = new LocalTrackModel();
            var trackCms = new CmsProvider();
            var trackDb = new LocalTrackDatabase(backend, new LocalItemDatabase(backend));
            // The world shares the SAME model instances the backend gets (single-instance
            // cheat-defense invariant) so completion/refresh read the very state seeded here.
            var trackWorld = new LocalTrackWorld(
                backend, trackDb, trackCms, resolvedTrackModel, resolvedItemModel,
                resolvedFacilityModel, resolvedFleetModel, resolvedCrewModel, new LocalUserModel());
            var track = new LocalTrackBackend(
                backend, bus,
                trackDb,
                trackCms,
                resolvedTrackModel,
                resolvedItemModel,
                resolvedFacilityModel,
                new LocalItemWorld(resolvedItemModel, trackCms),
                trackWorld);
            track.QuestRowsOverride = questRowsOverride;
            return track;
        }

        private static LocalSaveDatabase NewSaveDb(LocalBackendImpl backend)
        {
            var crewDb = new LocalCrewDatabase(backend); // satisfies the new assignCrew ctor deps
            return new LocalSaveDatabase(
                backend,
                new LocalItemDatabase(backend),
                new LocalFacilityDatabase(backend, new LocalItemDatabase(backend), crewDb),
                new LocalFleetDatabase(backend),
                new LocalMailDatabase(backend, new LocalItemDatabase(backend)));
        }

        private static int FirstCmsQuestNo()
        {
            CmsMainQuestRow first = null;
            foreach (CmsMainQuestRow row in new CmsProvider().GetAllMainQuestRows())
            {
                if (first == null || row.No < first.No)
                {
                    first = row;
                }
            }
            if (first == null)
            {
                throw new Exception("CMS MainQuest table is empty");
            }
            return first.No;
        }

        private static int FirstStackItemNo()
        {
            foreach (CmsItemRow row in new CmsProvider().GetAllItemRows())
            {
                if (!ItemTypeEx.IsUniqueType(row.ItemType))
                {
                    return row.No;
                }
            }
            throw new Exception("no stack-type CMS item found");
        }

        private static SQLite.SQLiteConnection OpenRaw()
        {
            // Backend default (editor) mode is plaintext (see LocalBackend.encrypt), so white-box inspection opens the same unencrypted .editor.db with no key.
            var connString = new SQLite.SQLiteConnectionString(
                TestDbPath(),
                SQLite.SQLiteOpenFlags.Create | SQLite.SQLiteOpenFlags.ReadWrite | SQLite.SQLiteOpenFlags.FullMutex,
                storeDateTimeAsTicks: false,
                key: null);
            return new SQLite.SQLiteConnection(connString);
        }

        private static string TestDbPath()
        {
            return System.IO.Path.Combine(
                Application.persistentDataPath, $"LocalBackend_{TestSteamId}.editor.db");
        }

        // ── CMS-scanning helpers for current-state completion tests ──────────────────────
        // These scan the REAL loaded CMS (CmsManager.Initialize() was called at the top of
        // RunAllTestsAsync). They throw if the required CMS row is absent so a missing
        // CMS entry surfaces as an explicit skip rather than a silent pass.

        // Returns the first CmsPortRow (lowest No). Used by TestArrivePortCompletionFlow
        // so the test docks the fleet at the port's REAL PosX/PosY instead of inventing
        // coordinates that the localbackend dock judgment may not accept.
        private static CmsPortRow FirstPortRow()
        {
            CmsPortRow first = null;
            foreach (CmsPortRow row in new CmsProvider().GetAllPortRows())
            {
                if (first == null || row.No < first.No)
                {
                    first = row;
                }
            }
            if (first == null)
            {
                throw new Exception("CMS Port table is empty — cannot run ArrivePort test");
            }
            return first;
        }

        // Returns the first CmsItemRow whose ItemType is Facility AND whose FacilityNoRows
        // backref is non-empty (so facilityModel.CountByFacilityNo(FacilityNoRows[0].No)
        // returns a meaningful count). Used by TestHasItemFacilityCompletionFlow.
        private static (int itemNo, int facilityNo) FirstFacilityTypeItem()
        {
            foreach (CmsItemRow row in new CmsProvider().GetAllItemRows())
            {
                if (ItemTypeEx.IsFacilityType(row.ItemType)
                    && row.FacilityNoRows != null && row.FacilityNoRows.Count > 0)
                {
                    return (row.No, row.FacilityNoRows[0].No);
                }
            }
            throw new Exception(
                "CMS Item table has no Facility-type row with a non-empty FacilityNoRows backref — " +
                "cannot run HasItem-facility test");
        }

        // Returns the first CmsItemRow whose ItemType is Crew AND whose CrewNoRows backref
        // is non-empty. Used by TestHasItemCrewCompletionFlow.
        private static (int itemNo, int crewNo) FirstCrewTypeItem()
        {
            foreach (CmsItemRow row in new CmsProvider().GetAllItemRows())
            {
                if (ItemTypeEx.IsCrewType(row.ItemType)
                    && row.CrewNoRows != null && row.CrewNoRows.Count > 0)
                {
                    return (row.No, row.CrewNoRows[0].No);
                }
            }
            throw new Exception(
                "CMS Item table has no Crew-type row with a non-empty CrewNoRows backref — " +
                "cannot run HasItem-crew test");
        }

        // Returns the No of the first CmsProductionRow. Used by TestProductionCompletionFlow
        // as the cond1 (recipe) value — the Production branch checks production_no, not
        // item_no, so we need a real production no that facilities can hold.
        private static int FirstProductionNo()
        {
            CmsProductionRow first = null;
            foreach (CmsProductionRow row in CmsManager.GetAllProductionRows())
            {
                if (first == null || row.No < first.No)
                {
                    first = row;
                }
            }
            if (first == null)
            {
                throw new Exception("CMS Production table is empty — cannot run Production test");
            }
            return first.No;
        }

        // Returns the facility_no of the first CmsFacilityRow. Used by
        // TestProductionCompletionFlow to seed facilities (the CMS row only needs to exist
        // so that LocalFacilityDatabase's load path does not drop the row; FacilityNo itself
        // is not validated by the Production branch — only ProductionNo and AssignedCrewNo
        // matter there).
        private static int FirstFacilityNo()
        {
            var rows = new List<CmsFacilityRow>(CmsManager.GetAllFacilityRows());
            if (rows.Count == 0)
            {
                throw new Exception("CMS Facility table is empty — cannot run Production test");
            }
            return rows[0].No;
        }

        // ── current-state completion tests ────────────────────────────────────────────────
        //
        // Pattern (mirrors TestPlaceFacilityRewardCompletion / TestRewardAndGoToFlow):
        //   1. NewBackendWithSave → fresh DB + save.
        //   2. For domain-model-based tests (ArrivePort, HasCargo, HasItem-crew) populate
        //      the model directly in memory — no DB involvement needed because CheckCompletion
        //      reads the model, not the DB.
        //   3. For DB-backed tests (Production, HasItem-facility) seed via raw INSERT then
        //      call LoadAndPublishAsync on the facility backend to fill the model.
        //   4. Build the quest row(s) with the correct TrackingType + cond + QuestCount.
        //   5. Assert: RewardMainQuestAsync → QuestIncomplete when under target,
        //              RewardMainQuestAsync → success when at/above target.
        //
        // All tests are non-auto-finish (IsAutoFinishOnComplete default false) and carry
        // empty reward lists so RewardMainQuestAsync is the correct entry point (not
        // CompleteMainQuestAsync), mirroring TestRewardAndGoToFlow's q1 shape.

        // Production: two facilities with recipe R crewed, one with crew=0 (excluded), one
        // with a different recipe (excluded). QuestCount=2.
        //   under target (only 1 crewed-with-recipe-R) → QuestIncomplete.
        //   at target (2 crewed-with-recipe-R) → reward success.
        //
        // GAP C — AssignedCrewNo derivation (intentional isolation, not an oversight):
        //
        // AssignedCrewNo is DERIVED in memory by LocalAssignmentRebuilder from
        // crews.assigned_id + CmsCrewRow.CrewAssignType. The rebuilder's fill pass calls
        // cms.GetCrew(crew.No) for each crew row — if no CMS CmsCrewRow exists for that
        // crew_no the assignment is silently skipped (a log warning only), so any crew_no
        // we invent here without a matching CMS row produces 0 AssignedCrewNo after load.
        // This makes it impossible to drive the rebuilder reliably in this harness without
        // a real CMS crew_no whose CrewAssignType==Facility — something we cannot guarantee
        // across CMS data snapshots.
        //
        // Resolution (documented-isolation path): this test ISOLATES CheckCompletion's
        // READ of FacilityModelEntry.AssignedCrewNo by stamping it directly after
        // facilityBackend.LoadAndPublishAsync(). The Production branch in CheckCompletion
        // only reads that plain int field; the test verifies that read + count logic
        // correctly gates on recipe AND non-zero crew. The crew-assignment DERIVATION
        // pipeline (crews.assigned_id → LocalAssignmentRebuilder → AssignedCrewNo) is
        // covered by the crew-assignment suite (RunLocalCrewAssignTests / facility
        // assignCrew tests), which seeds real CMS crew rows with CrewAssignType.Facility.
        // This separation is intentional: CheckCompletion is tested in isolation here;
        // the derivation pipeline is tested where it owns the CMS dependency.
        //
        // The facility model is the SAME instance passed to the track backend and the
        // stamping loop, so no instance mismatch occurs.
        private static async UniTask TestProductionCompletionFlow()
        {
            (LocalBackendImpl backend, long userId) = await NewBackendWithSave();
            try
            {
                int productionNo = FirstProductionNo();
                int facilityNo = FirstFacilityNo();

                // Delete the New-Game seed facilities and insert exactly 3 known rows:
                //   990001: recipe=R  (should count when crewed)
                //   990002: recipe=R  (excluded when uncrewed; crewed in the success branch)
                //   990003: recipe=R+1, will be crewed but must NOT count (wrong recipe)
                await LocalBackendTestSupport.DrainAndResetPoolAsync();
                using (var raw = OpenRaw())
                {
                    raw.Execute("DELETE FROM facilities WHERE user_id = ?", userId);
                    raw.Execute(
                        "INSERT INTO facilities " +
                        "(user_id, facility_id, facility_no, state, pos_x, pos_y, " +
                        "production_no, produced_count, producing_start_unix_sec, opt) " +
                        "VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?)",
                        userId, 990001L, facilityNo,
                        (int)EFacilityState.Placed, 0, 0, productionNo, 0, null, "{}");
                    raw.Execute(
                        "INSERT INTO facilities " +
                        "(user_id, facility_id, facility_no, state, pos_x, pos_y, " +
                        "production_no, produced_count, producing_start_unix_sec, opt) " +
                        "VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?)",
                        userId, 990002L, facilityNo,
                        (int)EFacilityState.Placed, 0, 0, productionNo, 0, null, "{}");
                    raw.Execute(
                        "INSERT INTO facilities " +
                        "(user_id, facility_id, facility_no, state, pos_x, pos_y, " +
                        "production_no, produced_count, producing_start_unix_sec, opt) " +
                        "VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?)",
                        userId, 990003L, facilityNo,
                        (int)EFacilityState.Placed, 0, 0, productionNo + 1, 0, null, "{}");
                }
                await LocalBackendTestSupport.DrainAndResetPoolAsync();

                var bus = new NetworkEventBus();
                var cms = new CmsProvider();
                var itemDb = new LocalItemDatabase(backend);

                // itemModel must be loaded for the active save — IsModelFresh() checks this
                // before every RewardMainQuestAsync call.
                var itemModel = new LocalItemModel();
                itemModel.LoadFrom(
                    await itemDb.GetActiveSaveItemRowsAsync(),
                    backend.ActiveSaveId.GetValueOrDefault());

                // Load the facility model from DB (no crew rows point at our high facility_ids,
                // so AssignedCrewNo is 0 on all entries after the rebuilder runs).
                var facilityModel = new LocalFacilityModel();
                var crewDb = new LocalCrewDatabase(backend);
                var crewModel = new LocalCrewModel();
                var fleetModel = new LocalFleetModel();
                var rebuilder = new LocalAssignmentRebuilder(
                    backend, crewDb, crewModel, facilityModel, fleetModel, cms);
                var facilityFleetDb = new LocalFleetDatabase(backend);
                var facilityBackend = new LocalFacilityBackend(
                    backend,
                    new LocalFacilityDatabase(backend, itemDb, crewDb, facilityFleetDb),
                    bus, cms, itemModel, facilityModel,
                    null /* track — not needed for load */,
                    crewModel, crewDb, rebuilder, fleetModel, facilityFleetDb, new LocalItemWorld(itemModel, cms), new LocalFleetWorld(fleetModel, cms, rebuilder), new LocalFacilityWorld(rebuilder));
                await facilityBackend.LoadAndPublishAsync();

                // Stamp AssignedCrewNo directly on the loaded entries so CheckCompletion
                // sees the intended crew state without needing real CMS crew rows.
                // facilityModel.Entries iterates in insertion order; we seeded 990001/990002/990003.
                // Find entries by their FacilityId and set the desired crew state.
                foreach (FacilityModelEntry entry in facilityModel.Entries)
                {
                    if (entry.FacilityId == 990001L)
                    {
                        // recipe=R, crew present → counts in both branches.
                        entry.AssignedCrewNo = 1;
                    }
                    else if (entry.FacilityId == 990003L)
                    {
                        // recipe=R+1, crew present → excluded by recipe mismatch.
                        entry.AssignedCrewNo = 2;
                    }
                    // facility_id 990002: AssignedCrewNo stays 0 (no crew) in branch (a).
                }

                // (a) Under target: only 990001 has recipe=R AND crew≠0. QuestCount=2 → reject.
                var questRow = new CmsMainQuestRow
                {
                    No = 1,
                    TrackingType = ETrackingType.Production,
                    ConditionValue1 = productionNo,
                    QuestCount = 2,
                    RewardItemNos = new List<int>(),
                    RewardItemAmounts = new List<int>(),
                };
                var trackA = NewTrackBackendFull(
                    backend, bus,
                    new List<CmsMainQuestRow> { questRow },
                    itemModel, facilityModel);
                await trackA.LoadAndPublishAsync();
                var rejectA = await trackA.RewardMainQuestAsync();
                if (rejectA.IsSuccess ||
                    rejectA.ErrorData.Info.Code != EErrorCode.QuestIncomplete)
                {
                    throw new Exception(
                        "Production(1 crewed) with QuestCount=2 should reject QuestIncomplete, " +
                        $"got IsSuccess={rejectA.IsSuccess} code={rejectA.ErrorData?.Info.Code}");
                }

                // Stamp crew on 990002 so now 2 facilities qualify (990001 + 990002).
                foreach (FacilityModelEntry entry in facilityModel.Entries)
                {
                    if (entry.FacilityId == 990002L)
                    {
                        entry.AssignedCrewNo = 3;
                    }
                }

                // (b) At target: 990001 + 990002 both have recipe=R AND crew≠0. QuestCount=2 → success.
                // Reuse the SAME facilityModel instance (already has 2 qualifying entries now).
                var trackB = NewTrackBackendFull(
                    backend, bus,
                    new List<CmsMainQuestRow> { questRow },
                    itemModel, facilityModel);
                await trackB.LoadAndPublishAsync();
                var passB = await trackB.RewardMainQuestAsync();
                if (!passB.IsSuccess)
                {
                    throw new Exception(
                        "Production(2 crewed) with QuestCount=2 should succeed, " +
                        $"got code={passB.ErrorData?.Info.Code}");
                }
            }
            finally
            {
                await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            }
        }

        // ArrivePort: three branches that together prove the dock judgment formula:
        //   (a) far: stationary fleet at portPos+(10000,10000) → QuestIncomplete (proximity fails)
        //   (b) near-moving: fleet Pos==portPos BUT TargetPos≠Pos, MoveStartUnixSec≠null → QuestIncomplete
        //       (stationarity check PosX==TargetPosX && PosY==TargetPosY fails even though near)
        //   (c) docked: fleet Pos==Target==portPos, MoveStartUnixSec==null → reward success
        //
        // Branch (b) is the GAP A addition: it isolates the stationarity predicate so the test
        // proves "proximity alone is not sufficient — the fleet must also be stationary."
        //
        // IsModelFresh() requires itemModel.LoadedForSaveId == backend.ActiveSaveId,
        // so itemModel must be loaded (even though ArrivePort doesn't read items) before
        // passing it to NewTrackBackendFull and calling track.LoadAndPublishAsync().
        private static async UniTask TestArrivePortCompletionFlow()
        {
            (LocalBackendImpl backend, long userId) = await NewBackendWithSave();
            try
            {
                CmsPortRow port = FirstPortRow();
                int portNo = port.No;
                int portX = port.PosX;
                int portY = port.PosY;

                var bus = new NetworkEventBus();
                var itemDb = new LocalItemDatabase(backend);

                // itemModel must be loaded for the active save — IsModelFresh() gates
                // RewardMainQuestAsync before CheckCompletion is reached.
                var itemModel = new LocalItemModel();
                itemModel.LoadFrom(
                    await itemDb.GetActiveSaveItemRowsAsync(),
                    backend.ActiveSaveId.GetValueOrDefault());

                // Quest row shared by both branches.
                var questRow = new CmsMainQuestRow
                {
                    No = 1,
                    TrackingType = ETrackingType.ArrivePort,
                    ConditionValue1 = portNo,
                    QuestCount = 1,
                    RewardItemNos = new List<int>(),
                    RewardItemAmounts = new List<int>(),
                };

                // (a) Under target: fleet at portPos + large offset — unambiguously far from port.
                // Using a large fixed offset (10000) guarantees the position is outside every
                // dock radius regardless of portPos value, including (0,0).
                int farX = portX + 10000;
                int farY = portY + 10000;
                var fleetModelA = new LocalFleetModel();
                fleetModelA.LoadFrom(
                    new List<FleetRow>
                    {
                        new FleetRow
                        {
                            UserId = userId, FleetIdx = 0,
                            PosX = farX, PosY = farY,
                            TargetPosX = farX, TargetPosY = farY,
                            MoveStartUnixSec = null, Cargo = null,
                        },
                    },
                    backend.ActiveSaveId);

                var trackA = NewTrackBackendFull(
                    backend, bus,
                    new List<CmsMainQuestRow> { questRow },
                    itemModel,
                    fleetModel: fleetModelA);
                await trackA.LoadAndPublishAsync();
                var rejectA = await trackA.RewardMainQuestAsync();
                if (rejectA.IsSuccess ||
                    rejectA.ErrorData.Info.Code != EErrorCode.QuestIncomplete)
                {
                    throw new Exception(
                        $"ArrivePort: fleet at ({farX},{farY}) far from port ({portX},{portY}) " +
                        "should reject QuestIncomplete, " +
                        $"got IsSuccess={rejectA.IsSuccess} code={rejectA.ErrorData?.Info.Code}");
                }

                // (b) GAP A — near-but-moving: Pos==portPos (within dock radius) but
                // TargetPos is offset AND MoveStartUnixSec is non-null, so the stationarity
                // check (PosX==TargetPosX && PosY==TargetPosY) returns false.
                // FleetDockStatus.IsDockedAtPort requires BOTH proximity AND stationarity,
                // so this must also reject QuestIncomplete.
                var fleetModelMoving = new LocalFleetModel();
                fleetModelMoving.LoadFrom(
                    new List<FleetRow>
                    {
                        new FleetRow
                        {
                            UserId = userId, FleetIdx = 0,
                            PosX = portX, PosY = portY,           // at port position
                            TargetPosX = portX + 100, TargetPosY = portY + 100, // moving away
                            MoveStartUnixSec = 1L,                     // non-null → in motion
                            Cargo = null,
                        },
                    },
                    backend.ActiveSaveId);

                var trackMoving = NewTrackBackendFull(
                    backend, bus,
                    new List<CmsMainQuestRow> { questRow },
                    itemModel,
                    fleetModel: fleetModelMoving);
                await trackMoving.LoadAndPublishAsync();
                var rejectMoving = await trackMoving.RewardMainQuestAsync();
                if (rejectMoving.IsSuccess ||
                    rejectMoving.ErrorData.Info.Code != EErrorCode.QuestIncomplete)
                {
                    throw new Exception(
                        $"ArrivePort: fleet at portPos ({portX},{portY}) but moving " +
                        "(Pos==portPos, Target!=Pos, MoveStartUnixSec≠null) should reject " +
                        "QuestIncomplete (stationarity required), " +
                        $"got IsSuccess={rejectMoving.IsSuccess} " +
                        $"code={rejectMoving.ErrorData?.Info.Code}");
                }

                // (c) At target: fleet pos==target==portPos → stationary at port → docked.
                var fleetModelB = new LocalFleetModel();
                fleetModelB.LoadFrom(
                    new List<FleetRow>
                    {
                        new FleetRow
                        {
                            UserId = userId, FleetIdx = 0,
                            PosX = portX, PosY = portY,
                            TargetPosX = portX, TargetPosY = portY,
                            MoveStartUnixSec = null, Cargo = null,
                        },
                    },
                    backend.ActiveSaveId);

                var trackB = NewTrackBackendFull(
                    backend, bus,
                    new List<CmsMainQuestRow> { questRow },
                    itemModel,
                    fleetModel: fleetModelB);
                await trackB.LoadAndPublishAsync();
                var passB = await trackB.RewardMainQuestAsync();
                if (!passB.IsSuccess)
                {
                    throw new Exception(
                        $"ArrivePort: fleet docked at port ({portX},{portY}) should succeed, " +
                        $"got code={passB.ErrorData?.Info.Code}");
                }
            }
            finally
            {
                await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            }
        }

        // HasCargo: fleet at idx=0 carries cargoItemNo amount=5, QuestCount=1 → success.
        // Fleet at idx=0 with no cargo → QuestIncomplete.
        // A second fleet at idx=1 with cargo proves cond2 selects by fleet index, not sum.
        //
        // IsModelFresh() requires itemModel.LoadedForSaveId == backend.ActiveSaveId,
        // so itemModel must be loaded (even though HasCargo reads the fleet model, not items)
        // before passing it to NewTrackBackendFull and calling track.LoadAndPublishAsync().
        private static async UniTask TestHasCargoCompletionFlow()
        {
            (LocalBackendImpl backend, long userId) = await NewBackendWithSave();
            try
            {
                // Use a real stackable item_no as the cargo key so the JSON parses correctly.
                int cargoItemNo = FirstStackItemNo();

                var bus = new NetworkEventBus();
                var itemDb = new LocalItemDatabase(backend);

                // itemModel must be loaded for the active save — IsModelFresh() gates
                // RewardMainQuestAsync before CheckCompletion is reached.
                var itemModel = new LocalItemModel();
                itemModel.LoadFrom(
                    await itemDb.GetActiveSaveItemRowsAsync(),
                    backend.ActiveSaveId.GetValueOrDefault());

                // Build cargo JSON strings (mirrors server manifest shape; item_no is a quoted string).
                string cargoJson = $"[{{\"item_no\":\"{cargoItemNo}\",\"amount\":5,\"average_cost\":0}}]";
                string cargo1Json = $"[{{\"item_no\":\"{cargoItemNo}\",\"amount\":9,\"average_cost\":0}}]";

                // Quest row shared by both branches.
                var questRow = new CmsMainQuestRow
                {
                    No = 1,
                    TrackingType = ETrackingType.HasCargo,
                    ConditionValue1 = cargoItemNo,
                    ConditionValue2 = 0, // fleet idx=0
                    QuestCount = 1,
                    RewardItemNos = new List<int>(),
                    RewardItemAmounts = new List<int>(),
                };

                // (a) Under target: fleet idx=0 has NO cargo for cargoItemNo.
                //     Fleet idx=1 has amount=9 (proves cond2 selects by fleet idx, not total).
                var fleetModelA = new LocalFleetModel();
                fleetModelA.LoadFrom(
                    new List<FleetRow>
                    {
                        new FleetRow
                        {
                            UserId = userId, FleetIdx = 0,
                            PosX = 0, PosY = 0,
                            TargetPosX = 0, TargetPosY = 0,
                            MoveStartUnixSec = null, Cargo = null,
                        },
                        new FleetRow
                        {
                            UserId = userId, FleetIdx = 1,
                            PosX = 0, PosY = 0,
                            TargetPosX = 0, TargetPosY = 0,
                            MoveStartUnixSec = null, Cargo = cargo1Json,
                        },
                    },
                    backend.ActiveSaveId);

                var trackA = NewTrackBackendFull(
                    backend, bus,
                    new List<CmsMainQuestRow> { questRow },
                    itemModel,
                    fleetModel: fleetModelA);
                await trackA.LoadAndPublishAsync();
                var rejectA = await trackA.RewardMainQuestAsync();
                if (rejectA.IsSuccess ||
                    rejectA.ErrorData.Info.Code != EErrorCode.QuestIncomplete)
                {
                    throw new Exception(
                        "HasCargo: fleet idx=0 with no cargo should reject QuestIncomplete, " +
                        $"got IsSuccess={rejectA.IsSuccess} code={rejectA.ErrorData?.Info.Code}");
                }

                // (b) At target: fleet idx=0 has cargoItemNo amount=5 >= QuestCount=1.
                var fleetModelB = new LocalFleetModel();
                fleetModelB.LoadFrom(
                    new List<FleetRow>
                    {
                        new FleetRow
                        {
                            UserId = userId, FleetIdx = 0,
                            PosX = 0, PosY = 0,
                            TargetPosX = 0, TargetPosY = 0,
                            MoveStartUnixSec = null, Cargo = cargoJson,
                        },
                        new FleetRow
                        {
                            UserId = userId, FleetIdx = 1,
                            PosX = 0, PosY = 0,
                            TargetPosX = 0, TargetPosY = 0,
                            MoveStartUnixSec = null, Cargo = cargo1Json,
                        },
                    },
                    backend.ActiveSaveId);

                var trackB = NewTrackBackendFull(
                    backend, bus,
                    new List<CmsMainQuestRow> { questRow },
                    itemModel,
                    fleetModel: fleetModelB);
                await trackB.LoadAndPublishAsync();
                var passB = await trackB.RewardMainQuestAsync();
                if (!passB.IsSuccess)
                {
                    throw new Exception(
                        "HasCargo: fleet idx=0 with amount=5 >= QuestCount=1 should succeed, " +
                        $"got code={passB.ErrorData?.Info.Code}");
                }
            }
            finally
            {
                await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            }
        }

        // HasItem(facility-type): facilityModel.CountByFacilityNo(FacilityNoRows[0].No) >= QuestCount.
        // Uses the first CMS item row whose ItemType==Facility and FacilityNoRows is non-empty.
        // Populates facilityModel via raw INSERT → facilityBackend.LoadAndPublishAsync.
        // QuestCount=2:
        //   under-target: 1 facility (Placed) → reject QuestIncomplete.
        //   at-target: 1 Placed + 1 Inventory (GAP B) → success.
        // The mixed Placed/Inventory seed proves CountByFacilityNo counts ALL owned
        // facilities regardless of state, distinguishing HasItem-facility from
        // PlaceFacility which is Placed-only.
        private static async UniTask TestHasItemFacilityCompletionFlow()
        {
            (LocalBackendImpl backend, long userId) = await NewBackendWithSave();
            try
            {
                (int itemNo, int facilityNo) = FirstFacilityTypeItem();

                // Seed: 1 facility of facilityNo (for the "under target" branch).
                await LocalBackendTestSupport.DrainAndResetPoolAsync();
                using (var raw = OpenRaw())
                {
                    raw.Execute("DELETE FROM facilities WHERE user_id = ?", userId);
                    SeedFacilityRow(raw, userId, 910001, facilityNo, (int)EFacilityState.Placed);
                }
                await LocalBackendTestSupport.DrainAndResetPoolAsync();

                var bus = new NetworkEventBus();
                var cms = new CmsProvider();
                var itemDb = new LocalItemDatabase(backend);
                var itemModel = new LocalItemModel();
                itemModel.LoadFrom(
                    await itemDb.GetActiveSaveItemRowsAsync(),
                    backend.ActiveSaveId.GetValueOrDefault());

                var facilityModel = new LocalFacilityModel();
                var crewDb = new LocalCrewDatabase(backend);
                var crewModel = new LocalCrewModel();
                var fleetModel = new LocalFleetModel();
                var rebuilder = new LocalAssignmentRebuilder(
                    backend, crewDb, crewModel, facilityModel, fleetModel, cms);
                var facilityFleetDb = new LocalFleetDatabase(backend);
                var facilityBackend = new LocalFacilityBackend(
                    backend,
                    new LocalFacilityDatabase(backend, itemDb, crewDb, facilityFleetDb),
                    bus, cms, itemModel, facilityModel,
                    null,
                    crewModel, crewDb, rebuilder, fleetModel, facilityFleetDb, new LocalItemWorld(itemModel, cms), new LocalFleetWorld(fleetModel, cms, rebuilder), new LocalFacilityWorld(rebuilder));
                await facilityBackend.LoadAndPublishAsync();

                // (a) Under target: 1 facility of facilityNo, QuestCount=2 → reject.
                var trackA = NewTrackBackendFull(
                    backend, bus,
                    new List<CmsMainQuestRow>
                    {
                        new CmsMainQuestRow
                        {
                            No = 1,
                            TrackingType = ETrackingType.HasItem,
                            ConditionValue1 = itemNo,
                            QuestCount = 2,
                            RewardItemNos = new List<int>(),
                            RewardItemAmounts = new List<int>(),
                        },
                    },
                    itemModel, facilityModel);
                await trackA.LoadAndPublishAsync();
                var rejectA = await trackA.RewardMainQuestAsync();
                if (rejectA.IsSuccess ||
                    rejectA.ErrorData.Info.Code != EErrorCode.QuestIncomplete)
                {
                    throw new Exception(
                        $"HasItem(facility): 1 facility of no={facilityNo}, QuestCount=2 " +
                        "should reject QuestIncomplete, " +
                        $"got IsSuccess={rejectA.IsSuccess} code={rejectA.ErrorData?.Info.Code}");
                }

                // GAP B: seed the second facility as EFacilityState.Inventory (not Placed).
                // CountByFacilityNo counts ALL owned facilities regardless of state —
                // distinguishing HasItem-facility from PlaceFacility which is Placed-only.
                // 1 Placed (910001) + 1 Inventory (910002) == 2 → QuestCount 2 → success.
                await LocalBackendTestSupport.DrainAndResetPoolAsync();
                using (var raw = OpenRaw())
                {
                    SeedFacilityRow(raw, userId, 910002, facilityNo, (int)EFacilityState.Inventory);
                }
                await LocalBackendTestSupport.DrainAndResetPoolAsync();

                // Reload to pick up the second facility.
                var facilityModel2 = new LocalFacilityModel();
                var crewDb2 = new LocalCrewDatabase(backend);
                var crewModel2 = new LocalCrewModel();
                var fleetModel2 = new LocalFleetModel();
                var rebuilder2 = new LocalAssignmentRebuilder(
                    backend, crewDb2, crewModel2, facilityModel2, fleetModel2, cms);
                var facilityFleetDb2 = new LocalFleetDatabase(backend);
                var facilityBackend2 = new LocalFacilityBackend(
                    backend,
                    new LocalFacilityDatabase(backend, itemDb, crewDb2, facilityFleetDb2),
                    bus, cms, itemModel, facilityModel2,
                    null,
                    crewModel2, crewDb2, rebuilder2, fleetModel2, facilityFleetDb2, new LocalItemWorld(itemModel, cms), new LocalFleetWorld(fleetModel2, cms, rebuilder2), new LocalFacilityWorld(rebuilder2));
                await facilityBackend2.LoadAndPublishAsync();

                // (b) At target: 2 facilities of facilityNo → success.
                var trackB = NewTrackBackendFull(
                    backend, bus,
                    new List<CmsMainQuestRow>
                    {
                        new CmsMainQuestRow
                        {
                            No = 1,
                            TrackingType = ETrackingType.HasItem,
                            ConditionValue1 = itemNo,
                            QuestCount = 2,
                            RewardItemNos = new List<int>(),
                            RewardItemAmounts = new List<int>(),
                        },
                    },
                    itemModel, facilityModel2);
                await trackB.LoadAndPublishAsync();
                var passB = await trackB.RewardMainQuestAsync();
                if (!passB.IsSuccess)
                {
                    throw new Exception(
                        $"HasItem(facility): 1 Placed + 1 Inventory of no={facilityNo}, " +
                        "QuestCount=2 should succeed (CountByFacilityNo counts all states), " +
                        $"got code={passB.ErrorData?.Info.Code}");
                }
            }
            finally
            {
                await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            }
        }

        // HasItem(crew-type): crewModel.TryGetEntry(CrewNoRows[0].No, out _) → owned=1.
        // Uses the first CMS item row whose ItemType==Crew and CrewNoRows is non-empty.
        // Populates crewModel directly via AddGranted (no DB involvement — CheckCompletion
        // reads the model only).
        // QuestCount=1: without crew → reject; with crew added → success.
        private static async UniTask TestHasItemCrewCompletionFlow()
        {
            (LocalBackendImpl backend, long userId) = await NewBackendWithSave();
            try
            {
                (int itemNo, int crewNo) = FirstCrewTypeItem();

                var bus = new NetworkEventBus();
                var itemDb = new LocalItemDatabase(backend);

                // itemModel must be loaded for the active save — IsModelFresh() gates
                // RewardMainQuestAsync before CheckCompletion is reached, even though
                // the HasItem crew branch reads crewModel rather than itemModel.
                var itemModel = new LocalItemModel();
                itemModel.LoadFrom(
                    await itemDb.GetActiveSaveItemRowsAsync(),
                    backend.ActiveSaveId.GetValueOrDefault());

                // Quest row shared by both branches.
                var questRow = new CmsMainQuestRow
                {
                    No = 1,
                    TrackingType = ETrackingType.HasItem,
                    ConditionValue1 = itemNo,
                    QuestCount = 1,
                    RewardItemNos = new List<int>(),
                    RewardItemAmounts = new List<int>(),
                };

                // (a) Under target: crewModel is empty → TryGetEntry returns false → reject.
                var crewModelA = new LocalCrewModel();
                var trackA = NewTrackBackendFull(
                    backend, bus,
                    new List<CmsMainQuestRow> { questRow },
                    itemModel,
                    crewModel: crewModelA);
                await trackA.LoadAndPublishAsync();
                var rejectA = await trackA.RewardMainQuestAsync();
                if (rejectA.IsSuccess ||
                    rejectA.ErrorData.Info.Code != EErrorCode.QuestIncomplete)
                {
                    throw new Exception(
                        $"HasItem(crew): crewModel empty, QuestCount=1 should reject QuestIncomplete, " +
                        $"got IsSuccess={rejectA.IsSuccess} code={rejectA.ErrorData?.Info.Code}");
                }

                // (b) At target: crewNo added via AddGranted → TryGetEntry succeeds → success.
                var crewModelB = new LocalCrewModel();
                crewModelB.AddGranted(crewNo);

                var trackB = NewTrackBackendFull(
                    backend, bus,
                    new List<CmsMainQuestRow> { questRow },
                    itemModel,
                    crewModel: crewModelB);
                await trackB.LoadAndPublishAsync();
                var passB = await trackB.RewardMainQuestAsync();
                if (!passB.IsSuccess)
                {
                    throw new Exception(
                        $"HasItem(crew): crew no={crewNo} granted, QuestCount=1 should succeed, " +
                        $"got code={passB.ErrorData?.Info.Code}");
                }
            }
            finally
            {
                await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            }
        }
    }
}
#endif
