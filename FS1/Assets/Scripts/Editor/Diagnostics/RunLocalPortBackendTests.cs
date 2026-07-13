#if FS1_INCLUDE_LOCALBACKEND
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Backend;
using FS1.Backend.Local;
using FS1.Backend.Local.World;
using FS1.Network;
using FS1.Network.Core;
using FS1.Network.Errors;
using FS1.Network.L2C;
using FS1.Models;
using FS1.Backend.Dto;
using UnityEditor;
using UnityEngine;
// `LocalBackend` is both a namespace and a type; alias the type to use it unambiguously.
using LocalBackendImpl = FS1.Backend.Local.LocalBackend;

namespace FS1.Editor.Diagnostics
{
    // LocalPortBackend localbackend-authority test runner — focuses on the TUTORIAL exception and the
    // tutorial ↔ normal transition, the localbackend mirror of the go server's TestCrewHireTutorial.
    // Unlike RunLocalPortTests (which unit-tests the pure LocalPortModel), this builds a REAL
    // backend over a freshly-seeded encrypted-in-editor-plaintext DB so the count==2 gate, the
    // forced inn, the rdb persistence, and the hire branch all run end to end.
    //
    // Why a fresh save IS the tutorial state: CreateNewSaveAsync seeds the 2 default crews
    // (crew_no 1,2), so owned crew count == 2 → crew/port_status forces CrewNoTutorial with
    // inn_updated 0. Hiring the tutorial crew makes the count 3 → the next fetch returns the
    // NORMAL region inn (real timestamp, no forced crew).
    //
    // 실행: 유니티 메뉴 "FS1/Test/Run LocalPortBackend Tests" 또는
    //   unity-cli menu "FS1/Test/Run LocalPortBackend Tests"
    public static class RunLocalPortBackendTests
    {
        // Distinct from every other runner's TestSteamId to prevent test-DB file collisions.
        private const ulong TestSteamId = 8901234567890123UL;
        private const string ResultKey = "FS1.Test.RunLocalPortBackendTests.Result";

        [MenuItem("FS1/Test/Run LocalPortBackend Tests")]
        public static void RunAllTests()
        {
            RunAllTestsAsync().Forget();
        }

        private static async UniTaskVoid RunAllTestsAsync()
        {
            Debug.Log("=== LocalPortBackend 테스트 시작 ===");
            int passed = 0;
            int failed = 0;

            // CmsManager.Initialize is idempotent; needed so CreateNewSaveAsync seeds default crews.
            CmsManager.Initialize();

            PlayerPrefs.DeleteKey(ResultKey);
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            await Run("튜토리얼(crew 2명): crew/port_status 가 inn 을 [CrewNoTutorial]·inn_updated 0 으로 강제 + 멱등",
                TestTutorialForcesInn, v => passed += v, e => failed += e);
            await Run("튜토리얼: 튜토리얼 동료가 아닌 crew 고용 시도 → CrewNotInInn 거부",
                TestTutorialRejectsNonTutorialCrew, v => passed += v, e => failed += e);
            await Run("튜토리얼 동료 고용 성공 → crew 3명 → 재조회 시 일반 inn(강제 해제, inn_updated != 0)",
                TestTutorialHireThenNormal, v => passed += v, e => failed += e);
            await Run("튜토리얼 동료 고용이 crew backing item GetItem 적립 → TrackDiffEvent publish",
                TestTutorialHireAccumulatesGetItem, v => passed += v, e => failed += e);

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            string summary = $"=== LocalPortBackend 테스트 완료: {passed} passed, {failed} failed ===";
            Debug.Log(summary);
            PlayerPrefs.SetString(ResultKey, $"{passed} passed, {failed} failed");
            PlayerPrefs.Save();
        }

        private static async UniTask Run(string name, Func<UniTask> body,
            Action<int> onPass, Action<int> onFail)
        {
            try
            {
                await body();
                onPass(1);
                Debug.Log("✓ " + name);
            }
            catch (Exception e)
            {
                onFail(1);
                Debug.LogError("✗ " + name + " → " + e.Message + "\n" + e.StackTrace);
            }
        }

        // --- Test bodies ---

        // Tutorial state (2 crews): port_status forces the inn to exactly [CrewNoTutorial] with
        // inn_updated 0, regardless of the port's region crews, and a re-fetch is idempotent.
        private static async UniTask TestTutorialForcesInn()
        {
            (LocalPortBackend portBackend, CmsProvider cms, _) = await SetupAsync(affordTutorialHire: false);
            int portNo = FindPortWithRegion(cms);
            Assert(portNo != 0, "no CMS port with a region — cannot exercise the tutorial inn");

            NetworkResponse<CrewPortStatus> res = await portBackend.ReqCrewPortStatusAsync(new PortNo(portNo));
            Assert(res.IsSuccess && res.Data != null, "crew/port_status must succeed in tutorial");
            AssertTutorialInn(res.Data, "first fetch");

            // Idempotent: a second fetch keeps the same forced inn (no flag/timestamp drift).
            NetworkResponse<CrewPortStatus> res2 = await portBackend.ReqCrewPortStatusAsync(new PortNo(portNo));
            Assert(res2.IsSuccess && res2.Data != null, "re-fetch must succeed");
            AssertTutorialInn(res2.Data, "re-fetch");
        }

        // Tutorial state: only CrewNoTutorial is hireable. Hiring ANY other valid crew is rejected
        // with CrewNotInInn (the tutorial-vs-normal distinction on the hire path).
        private static async UniTask TestTutorialRejectsNonTutorialCrew()
        {
            (LocalPortBackend portBackend, CmsProvider cms, _) = await SetupAsync(affordTutorialHire: false);
            int portNo = FindPortWithRegion(cms);
            Assert(portNo != 0, "no CMS port with a region");

            int otherCrewNo = FindValidNonTutorialCrew(cms);
            Assert(otherCrewNo != 0, "no valid non-tutorial CMS crew to test the reject");

            // crew/port_status first (the real flow) so the tutorial inn row exists — otherwise the
            // hire rejects with InnExpired (no inn) before reaching the tutorial crewNo check.
            await portBackend.ReqCrewPortStatusAsync(new PortNo(portNo));

            NetworkResponse<CrewHire> res =
                await portBackend.ReqCrewHireAsync(new PortNo(portNo), new CrewNo(otherCrewNo));
            Assert(!res.IsSuccess,
                $"hiring non-tutorial crew {otherCrewNo} in tutorial mode must be rejected (IsSuccess={res.IsSuccess})");
            Assert(res.ErrorData?.Info?.Code == EErrorCode.CrewNotInInn,
                $"reject code must be CrewNotInInn, got {res.ErrorData?.Info?.Code}");
        }

        // Tutorial → hire CrewNoTutorial → 3 crews → re-fetch returns the NORMAL region inn (the
        // tutorial crew is no longer forced and inn_updated is a real timestamp). This is the exact
        // "여관 동료 고용 후 다시 열면 제대로 검사" flow.
        private static async UniTask TestTutorialHireThenNormal()
        {
            (LocalPortBackend portBackend, CmsProvider cms, _) = await SetupAsync(affordTutorialHire: true);
            int portNo = FindPortWithRegion(cms);
            Assert(portNo != 0, "no CMS port with a region");

            // Precondition: starts in the forced tutorial inn.
            NetworkResponse<CrewPortStatus> pre = await portBackend.ReqCrewPortStatusAsync(new PortNo(portNo));
            Assert(pre.IsSuccess, "pre-hire crew/port_status must succeed");
            AssertTutorialInn(pre.Data, "pre-hire");

            // Hire the tutorial crew.
            NetworkResponse<CrewHire> hire =
                await portBackend.ReqCrewHireAsync(new PortNo(portNo), new CrewNo(CrewNoTutorial.Value));
            Assert(hire.IsSuccess, $"tutorial hire must succeed, got reject {hire.ErrorData?.Info?.Code}");
            Assert(hire.Data?.Crew != null && hire.Data.Crew.No.Value == CrewNoTutorial.Value,
                "hire response must carry the granted tutorial crew");
            // The hire response carries the post-hire inn for this port (the client overwrites its
            // cache from it): tutorial inn held only CrewNoTutorial, so it is now empty, inn_updated 0.
            Assert(hire.Data.PortNo.Value == portNo,
                $"hire response port_no must be {portNo}, got {hire.Data.PortNo.Value}");
            Assert(hire.Data.InnCrews != null && hire.Data.InnCrews.Count == 0,
                $"tutorial hire response inn_crews must be empty, got {hire.Data.InnCrews?.Count}");
            Assert(hire.Data.InnUpdatedSec.Value == 0,
                $"tutorial hire response inn_updated must be 0, got {hire.Data.InnUpdatedSec.Value}");

            // Now NORMAL mode (3 crews): the tutorial crew is no longer forced and the inn carries a
            // real (non-zero) timestamp — even if the regenerated region inn is empty.
            NetworkResponse<CrewPortStatus> post = await portBackend.ReqCrewPortStatusAsync(new PortNo(portNo));
            Assert(post.IsSuccess && post.Data != null, "post-hire crew/port_status must succeed");
            foreach (CrewUnhired cu in post.Data.CrewUnhired ?? new List<CrewUnhired>())
            {
                Assert(cu.CrewNo.Value != CrewNoTutorial.Value,
                    "tutorial crew must NOT be forced after exiting tutorial (count 3)");
            }
            Assert(post.Data.InnUpdatedSec.Value != 0,
                $"normal inn must carry a real inn_updated, got {post.Data.InnUpdatedSec.Value}");
        }

        // A tutorial hire accumulates GetItem for the crew's backing crew-type item (the server
        // GetItem standing-rule localbackend mirror): with a fake GetItem quest keyed on CrewNoTutorial's
        // backing ItemNo, the hire must advance it — surfacing as a published TrackDiffEvent (the
        // same online-parity bridge the Facility-buy GetItem test asserts).
        private static async UniTask TestTutorialHireAccumulatesGetItem()
        {
            CmsCrewRow tut = new CmsProvider().GetCrew(new CrewNo(CrewNoTutorial.Value));
            if (tut == null || tut.ItemNoRow == null)
            {
                throw new Exception("CrewNoTutorial has no backing item — cannot test GetItem accumulation");
            }
            var questOverride = new List<CmsMainQuestRow>
            {
                new CmsMainQuestRow
                {
                    No = 1,
                    TrackingType = ETrackingType.GetItem,
                    ConditionValue1 = tut.ItemNoRow.No,
                    QuestCount = 99,
                },
            };

            (LocalPortBackend portBackend, CmsProvider cms, NetworkEventBus bus) =
                await SetupAsync(affordTutorialHire: true, questOverride: questOverride);
            int portNo = FindPortWithRegion(cms);
            Assert(portNo != 0, "no CMS port with a region");

            // crew/port_status first so the tutorial inn row exists (the real flow).
            await portBackend.ReqCrewPortStatusAsync(new PortNo(portNo));

            // ApplyAndPublish surfaces the accumulation as a TrackDiffEvent (online/localbackend parity).
            FS1.Network.TrackDiffEvent captured = null;
            Action<FS1.Network.TrackDiffEvent> handler = e => captured = e;
            bus.Subscribe(handler);
            try
            {
                NetworkResponse<CrewHire> hire =
                    await portBackend.ReqCrewHireAsync(new PortNo(portNo), new CrewNo(CrewNoTutorial.Value));
                Assert(hire.IsSuccess, $"tutorial hire must succeed, got {hire.ErrorData?.Info?.Code}");
            }
            finally
            {
                bus.Unsubscribe(handler);
            }
            Assert(captured != null,
                "hire must publish a TrackDiffEvent — GetItem was accumulated for the crew's backing item");
        }

        // --- Helpers ---

        private static void AssertTutorialInn(CrewPortStatus data, string where)
        {
            Assert(data.CrewUnhired != null && data.CrewUnhired.Count == 1,
                $"[{where}] tutorial inn must hold exactly 1 crew, got {data.CrewUnhired?.Count}");
            Assert(data.CrewUnhired[0].CrewNo.Value == CrewNoTutorial.Value,
                $"[{where}] tutorial inn crew must be CrewNoTutorial={CrewNoTutorial.Value}, got {data.CrewUnhired[0].CrewNo.Value}");
            Assert(data.InnUpdatedSec.Value == 0,
                $"[{where}] tutorial inn_updated must be 0, got {data.InnUpdatedSec.Value}");
        }

        private static void Assert(bool condition, string message)
        {
            if (!condition)
            {
                throw new Exception(message);
            }
        }

        private static int FindPortWithRegion(CmsProvider cms)
        {
            foreach (CmsPortRow p in cms.GetAllPortRows())
            {
                if (p.RegionNoRow != null)
                {
                    return p.No;
                }
            }
            return 0;
        }

        // A valid CMS crew_no that is NOT the tutorial crew (the default crews 1/2 qualify — in the
        // tutorial hire branch the CrewNotInInn reject fires before the owned check, so an owned
        // default crew is a fine probe).
        private static int FindValidNonTutorialCrew(CmsProvider cms)
        {
            int[] candidates = { 1, 2 };
            foreach (int no in candidates)
            {
                if (no != CrewNoTutorial.Value && cms.GetCrew(new CrewNo(no)) != null)
                {
                    return no;
                }
            }
            return 0;
        }

        // Fresh keyed save (seeds 2 default crews → tutorial), then a port backend wired to the
        // SHARED crew/item models loaded from that save. affordTutorialHire seeds the tutorial
        // crew's hire-cost item so the success-hire test can afford it.
        private static async UniTask<(LocalPortBackend portBackend, CmsProvider cms, NetworkEventBus bus)> SetupAsync(
            bool affordTutorialHire, List<CmsMainQuestRow> questOverride = null)
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            (LocalBackendImpl backend, long userId) = await CreateNewSaveAsync();

            var cms = new CmsProvider();
            if (affordTutorialHire)
            {
                CmsCrewRow tut = cms.GetCrew(new CrewNo(CrewNoTutorial.Value));
                if (tut != null && tut.HireItemNo != 0 && tut.HireItemAmount > 0)
                {
                    await LocalBackendTestSupport.DrainAndResetPoolAsync();
                    using (var raw = OpenRaw())
                    {
                        SeedItem(raw, userId, tut.HireItemNo, tut.HireItemAmount);
                    }
                }
            }

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            var bus = new NetworkEventBus();
            var itemDb = new LocalItemDatabase(backend);
            var crewDb = new LocalCrewDatabase(backend);

            // SHARED model instances loaded from the seeded DB. itemModel must be stamped with the
            // active save (the hire freshness guard checks it); crewModel feeds the count==2 gate.
            var itemModel = new LocalItemModel();
            itemModel.LoadFrom(await itemDb.GetActiveSaveItemRowsAsync(), backend.ActiveSaveId.GetValueOrDefault());
            var crewModel = new LocalCrewModel();
            crewModel.LoadFrom(await crewDb.GetActiveSaveCrewRowsAsync(), backend.ActiveSaveId);

            var portModel = new LocalPortModel();

            // Track backend wired for the hire's GetItem accumulation; loaded so
            // PrepareGetItemAccumulation runs against a real (rowless, fresh-save) track model. A
            // fresh save has no GetItem quest matching the tutorial crew, so accumulation is a no-op.
            var trackModel = new LocalTrackModel();
            var trackDb = new LocalTrackDatabase(backend, itemDb);
            var trackFacilityModel = new LocalFacilityModel();
            var trackFleetModel = new LocalFleetModel();
            var trackBackend = new LocalTrackBackend(
                backend, bus, trackDb, cms,
                trackModel, itemModel, trackFacilityModel,
                new LocalItemWorld(itemModel, cms),
                new LocalTrackWorld(backend, trackDb, cms, trackModel, itemModel, trackFacilityModel,
                    trackFleetModel, crewModel, new LocalUserModel()));
            if (questOverride != null)
            {
                trackBackend.QuestRowsOverride = questOverride;
            }
            await trackBackend.LoadAndPublishAsync();

            var portBackend = new LocalPortBackend(
                backend, new LocalPortDatabase(backend, itemDb), bus, cms, portModel, crewModel, itemModel,
                new LocalItemWorld(itemModel, cms), trackBackend);
            await portBackend.LoadAndPublishAsync();
            return (portBackend, cms, bus);
        }

        private static async UniTask<(LocalBackendImpl backend, long userId)> CreateNewSaveAsync()
        {
            var backend = new LocalBackendImpl();
            var saveBackend = new LocalSaveBackend(
                backend, new GameClock(), new CmsProvider(), NewSaveDb(backend));
            NewSaveResult result = await saveBackend.CreateNewSaveAsync(TestSteamId, CancellationToken.None);
            if (!result.IsSuccess)
            {
                throw new Exception($"CreateNewSaveAsync failed (Error={result.Error})");
            }
            return (backend, result.SaveId.Value.Value);
        }

        // Raw-inserts an item stack so HasStack can afford the hire cost. Caller MUST have drained
        // the pool first (OpenRaw hazard). average_cost defaults to 0 (no recorded cost).
        private static void SeedItem(SQLite.SQLiteConnection raw, long userId, int itemNo, long amount)
        {
            long nextId = raw.ExecuteScalar<long>(
                "SELECT COALESCE(MAX(item_id), 0) + 1 FROM items WHERE user_id = ?", userId);
            raw.Execute(
                "INSERT INTO items (user_id, item_id, item_no, amount, lv, opt) VALUES (?, ?, ?, ?, 0, '{}')",
                userId, nextId, itemNo, amount);
        }

        // Opens a raw (synchronous) plaintext connection to the test DB. Caller MUST call
        // DrainAndResetPoolAsync() first (a bare reset mid-write crashes the editor in native code).
        private static SQLite.SQLiteConnection OpenRaw()
        {
            var connString = new SQLite.SQLiteConnectionString(
                TestDbPath(),
                SQLite.SQLiteOpenFlags.Create | SQLite.SQLiteOpenFlags.ReadWrite |
                SQLite.SQLiteOpenFlags.FullMutex,
                storeDateTimeAsTicks: false,
                key: null);
            return new SQLite.SQLiteConnection(connString);
        }

        private static string TestDbPath()
        {
            return System.IO.Path.Combine(
                Application.persistentDataPath, $"LocalBackend_{TestSteamId}.editor.db");
        }

        // Full LocalSaveDatabase graph needed by LocalSaveBackend.CreateNewSaveAsync (mirrors
        // RunLocalCrewAssignTests.NewSaveDb).
        private static LocalSaveDatabase NewSaveDb(LocalBackendImpl backend)
        {
            var crewDb = new LocalCrewDatabase(backend);
            return new LocalSaveDatabase(
                backend,
                new LocalItemDatabase(backend),
                new LocalFacilityDatabase(backend, new LocalItemDatabase(backend), crewDb),
                new LocalFleetDatabase(backend),
                new LocalMailDatabase(backend, new LocalItemDatabase(backend)));
        }
    }
}
#endif
