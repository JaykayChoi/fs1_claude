#if FS1_INCLUDE_LOCALBACKEND
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Backend;
using FS1.Backend.Dto;
using FS1.Backend.Local;
using FS1.Cms;
using FS1.Core.Ocean;
using FS1.Network;
using FS1.Network.Core;
using FS1.Network.Errors;
using FS1.Network.L2C;
using FS1.Models;
using UnityEditor;
using UnityEngine;
using LocalBackendImpl = FS1.Backend.Local.LocalBackend;

namespace FS1.Editor.Diagnostics
{
    // Fleet offline MUTATION tests — exercise LocalFleetBackend's IFleetBackend authority
    // (Target / Path / Arrive) against a deterministic in-memory tilemap fixture
    // (FleetTestTilemapSupport.FeatureProvider) and a settable FakeGameClock. Mirrors
    // RunLocalFleetLoadTests' harness + the go fleet_target/path/arrive tests.
    //
    // Each test builds a REAL LocalBackend keyed to a DEDICATED test SteamID (distinct from
    // the load runner's id so the DB files never collide), CreateNewSaveAsync (which seeds
    // the CMS default fleet), optionally raw-UPDATEs the fleet row to stage a specific state
    // (a land target for self-repair, a moving leg for path, etc.), then constructs the real
    // LocalFleetBackend with the FAKE provider + clock and drives its public surface.
    //
    // Connection ordering (mirrors the load runner): a raw WRITE then an async backend
    // call in the same test requires DrainAndResetPoolAsync() before OpenRaw() (a bare reset
    // mid-write crashes the editor); the SAME backend object is reused — ActiveSaveId
    // survives in memory and backend.Db re-opens lazily after the reset.
    //
    // 실행: 유니티 메뉴 "FS1/Test/Run LocalFleetMutation Tests".
    public static class RunLocalFleetMutationTests
    {
        // Distinct from every other runner's TestSteamId so the DB files never collide.
        private const ulong TestSteamId = 4567890123456789UL;
        private const string ResultKey = "FS1.Test.RunLocalFleetMutationTests.Result";

        // The seeded default fleet's natural key (fleet_idx). Resolved from CMS once per run.
        private static int defaultFleetIdx;
        private static int defaultFleetPosX;
        private static int defaultFleetPosY;

        private const float Speed = OceanConstants.OceanFleetSpeed;

        [MenuItem("FS1/Test/Run LocalFleetMutation Tests")]
        public static void RunAllTests()
        {
            RunAllTestsAsync().Forget();
        }

        private static async UniTaskVoid RunAllTestsAsync()
        {
            Debug.Log("=== LocalFleetMutation 테스트 시작 ===");
            int passed = 0;
            int failed = 0;

            // CreateNewSaveAsync only seeds when CMS is initialized; the default fleet rows
            // come from CMS. Initialize once up front (idempotent).
            CmsManager.Initialize();
            CmsDefaultFleetRow defRow = CmsManager.GetAllDefaultFleetRows().First();
            defaultFleetIdx = defRow.No;
            defaultFleetPosX = defRow.PosX;
            defaultFleetPosY = defRow.PosY;

            PlayerPrefs.DeleteKey(ResultKey);
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            await Run("Target: 도달 가능한 바다 -> 성공 + pos/target/move_start 영속화 + leg-start==round(CurrentPos)",
                TestTargetSeaReachable, v => passed += v, e => failed += e);
            await Run("Target: 가장 먼 도달 가능 목표 -> 수락 (far-target false-negative 가드)",
                TestTargetFarReachableAccepted, v => passed += v, e => failed += e);
            await Run("Target: 육지 -> InvalidParam",
                TestTargetLandRejected, v => passed += v, e => failed += e);
            await Run("Target: 도달 불가 내륙 포켓 -> InvalidParam",
                TestTargetUnreachablePocketRejected, v => passed += v, e => failed += e);
            await Run("Path: 이동 중 fleet -> waypoints",
                TestPathMovingFleet, v => passed += v, e => failed += e);
            await Run("Path: 정지 fleet -> 빈 waypoints",
                TestPathStationaryFleet, v => passed += v, e => failed += e);
            await Run("Arrive: 너무 이름 -> ArriveTooEarly",
                TestArriveTooEarly, v => passed += v, e => failed += e);
            await Run("Arrive: 정시 -> 성공 + pos==target",
                TestArriveOnTime, v => passed += v, e => failed += e);
            await Run("Arrive: 도달 불가 target -> self-repair snap",
                TestArriveSelfRepair, v => passed += v, e => failed += e);

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            string summary = $"=== LocalFleetMutation 테스트 완료: {passed} passed, {failed} failed ===";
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

        // Target to a reachable sea tile: assert success, the published Fleet carries the new
        // target, the persisted row has pos = round(CurrentPos) / target = goal / move_start =
        // now, and the leg-start equals round(CurrentInterpolatedPos). The seeded fleet is
        // stationary at (defaultFleetPosX/Y), which the fixture leaves as open ocean, so its
        // CurrentPos == its (snapped) start == the seed pos, and the leg-start equals that.
        private static async UniTask TestTargetSeaReachable()
        {
            const long now = 1000L;
            var (backend, clock) = await FreshLoadedBackendAsync(now);

            int goalX = defaultFleetPosX + 25;
            int goalY = defaultFleetPosY;

            NetworkResponse<FleetTarget> resp =
                await backend.Fleet.TargetAsync(goalX, goalY);
            if (!resp.IsSuccess)
            {
                throw new Exception($"Target rejected: {resp.ErrorData?.Info?.Code}");
            }

            // Published DTO carries the new target and the leg start (== seed pos, stationary).
            Fleet f = resp.Data.Fleet;
            if ((int)f.TargetPosX != goalX || (int)f.TargetPosY != goalY)
            {
                throw new Exception(
                    $"published target=({(int)f.TargetPosX},{(int)f.TargetPosY}), want ({goalX},{goalY})");
            }
            if ((int)f.PosX != defaultFleetPosX || (int)f.PosY != defaultFleetPosY)
            {
                throw new Exception(
                    $"published leg-start=({(int)f.PosX},{(int)f.PosY}), " +
                    $"want round(CurrentPos)=({defaultFleetPosX},{defaultFleetPosY})");
            }

            // Persisted row matches.
            FleetSeedRow row = await ReadFleetRowAsync(backend.Backend);
            if (row.PosX != defaultFleetPosX || row.PosY != defaultFleetPosY)
            {
                throw new Exception(
                    $"persisted pos=({row.PosX},{row.PosY}), want ({defaultFleetPosX},{defaultFleetPosY})");
            }
            if (row.TargetPosX != goalX || row.TargetPosY != goalY)
            {
                throw new Exception(
                    $"persisted target=({row.TargetPosX},{row.TargetPosY}), want ({goalX},{goalY})");
            }
            if (!row.MoveStartUs.HasValue || row.MoveStartUs.Value != now)
            {
                throw new Exception(
                    $"persisted move_start={row.MoveStartUs}, want {now} (Unix seconds)");
            }
        }

        // The longest-reachable target (a far open-ocean tile) must be ACCEPTED — guards
        // against a budget/gate regression re-introducing a false-negative on a far-but-
        // reachable target. The other Target cases only cover the reject direction.
        private static async UniTask TestTargetFarReachableAccepted()
        {
            var (backend, _) = await FreshLoadedBackendAsync(1000L);

            NetworkResponse<FleetTarget> resp = await backend.Fleet.TargetAsync(
                FleetTestTilemapSupport.FarSeaX, FleetTestTilemapSupport.FarSeaY);
            if (!resp.IsSuccess)
            {
                throw new Exception(
                    $"far reachable target wrongly rejected: {resp.ErrorData?.Info?.Code}");
            }
            Fleet f = resp.Data.Fleet;
            if ((int)f.TargetPosX != FleetTestTilemapSupport.FarSeaX ||
                (int)f.TargetPosY != FleetTestTilemapSupport.FarSeaY)
            {
                throw new Exception("far target not recorded on the published fleet");
            }
        }

        // Target on a land tile -> InvalidParam (the single IsLand gate).
        private static async UniTask TestTargetLandRejected()
        {
            var (backend, _) = await FreshLoadedBackendAsync(1000L);

            NetworkResponse<FleetTarget> resp = await backend.Fleet.TargetAsync(
                FleetTestTilemapSupport.LandPointX, FleetTestTilemapSupport.LandPointY);
            AssertReject(resp.IsSuccess, resp.ErrorData?.Info?.Code, EErrorCode.InvalidParam, "land target");
        }

        // Target on a disconnected inland pocket (collapsed to land by MarkInlandWaterAsLand)
        // -> InvalidParam (the gate sees IsLand on the cleaned tilemap).
        private static async UniTask TestTargetUnreachablePocketRejected()
        {
            var (backend, _) = await FreshLoadedBackendAsync(1000L);

            NetworkResponse<FleetTarget> resp = await backend.Fleet.TargetAsync(
                FleetTestTilemapSupport.PocketX, FleetTestTilemapSupport.PocketY);
            AssertReject(resp.IsSuccess, resp.ErrorData?.Info?.Code, EErrorCode.InvalidParam,
                "unreachable pocket");
        }

        // Path on a moving fleet (pos != target) returns a non-empty waypoint list.
        private static async UniTask TestPathMovingFleet()
        {
            var (backend, _) = await FreshLoadedBackendAsync(1000L);

            // Make it move: retarget to a reachable sea tile (pos stays seed, target moves).
            int goalX = defaultFleetPosX + 30;
            int goalY = defaultFleetPosY;
            NetworkResponse<FleetTarget> tr = await backend.Fleet.TargetAsync(goalX, goalY);
            if (!tr.IsSuccess)
            {
                throw new Exception($"setup Target rejected: {tr.ErrorData?.Info?.Code}");
            }

            NetworkResponse<FleetPath> resp =
                await backend.Fleet.PathAsync((DefaultFleetNo)defaultFleetIdx);
            if (!resp.IsSuccess)
            {
                throw new Exception($"Path rejected: {resp.ErrorData?.Info?.Code}");
            }
            if (resp.Data.Path == null || resp.Data.Path.PathX == null ||
                resp.Data.Path.PathX.Count == 0)
            {
                throw new Exception("Path on a moving fleet returned empty waypoints");
            }
            if (resp.Data.Path.PathX.Count != resp.Data.Path.PathY.Count)
            {
                throw new Exception("Path X/Y waypoint counts differ");
            }
        }

        // Path on a stationary fleet (pos == target, the seeded at-rest state) returns an
        // empty waypoint list with success.
        private static async UniTask TestPathStationaryFleet()
        {
            var (backend, _) = await FreshLoadedBackendAsync(1000L);

            NetworkResponse<FleetPath> resp =
                await backend.Fleet.PathAsync((DefaultFleetNo)defaultFleetIdx);
            if (!resp.IsSuccess)
            {
                throw new Exception($"Path rejected: {resp.ErrorData?.Info?.Code}");
            }
            if (resp.Data.Path == null || resp.Data.Path.PathX == null ||
                resp.Data.Path.PathX.Count != 0)
            {
                throw new Exception("Path on a stationary fleet should return empty waypoints");
            }
        }

        // Arrive immediately after Target (elapsed ~= 0, less than the path length) ->
        // ArriveTooEarly (Handle.None).
        private static async UniTask TestArriveTooEarly()
        {
            const long now = 1000L;
            var (backend, clock) = await FreshLoadedBackendAsync(now);

            // ~25-tile leg at speed 5 needs ~5s; arrive at the same instant -> too early.
            int goalX = defaultFleetPosX + 25;
            int goalY = defaultFleetPosY;
            NetworkResponse<FleetTarget> tr = await backend.Fleet.TargetAsync(goalX, goalY);
            if (!tr.IsSuccess)
            {
                throw new Exception($"setup Target rejected: {tr.ErrorData?.Info?.Code}");
            }

            // clock unchanged (elapsed = 0).
            NetworkResponse<FleetArrive> resp = await backend.Fleet.ArriveAsync();
            AssertReject(resp.IsSuccess, resp.ErrorData?.Info?.Code, EErrorCode.ArriveTooEarly,
                "arrive too early");
        }

        // Arrive after enough elapsed time -> success, pos == target.
        private static async UniTask TestArriveOnTime()
        {
            const long now = 1000L;
            var (backend, clock) = await FreshLoadedBackendAsync(now);

            int goalX = defaultFleetPosX + 25;
            int goalY = defaultFleetPosY;
            NetworkResponse<FleetTarget> tr = await backend.Fleet.TargetAsync(goalX, goalY);
            if (!tr.IsSuccess)
            {
                throw new Exception($"setup Target rejected: {tr.ErrorData?.Info?.Code}");
            }

            // Advance well past the leg duration (~25 tiles / 5 = ~5s; jump 100s).
            clock.NowSec = now + 100;
            NetworkResponse<FleetArrive> resp = await backend.Fleet.ArriveAsync();
            if (!resp.IsSuccess)
            {
                throw new Exception($"Arrive rejected: {resp.ErrorData?.Info?.Code}");
            }
            Fleet f = resp.Data.Fleet;
            if ((int)f.PosX != goalX || (int)f.PosY != goalY)
            {
                throw new Exception(
                    $"arrived pos=({(int)f.PosX},{(int)f.PosY}), want target ({goalX},{goalY})");
            }
            // Persisted: pos == target.
            FleetSeedRow row = await ReadFleetRowAsync(backend.Backend);
            if (row.PosX != goalX || row.PosY != goalY ||
                row.TargetPosX != goalX || row.TargetPosY != goalY)
            {
                throw new Exception(
                    $"persisted arrive pos/target=({row.PosX},{row.PosY})/({row.TargetPosX},{row.TargetPosY}), " +
                    $"want all ({goalX},{goalY})");
            }
        }

        // Arrive with an unreachable target (deep inside a large land block) -> the FindPath
        // self-repair branch snaps to the nearest navigable tile within radius 50 and arrives
        // there. Staged by raw-UPDATEing the fleet row (TargetAsync would reject the land
        // target, so we cannot go through it). move_start is backdated so the too-early gate
        // would pass — but the self-repair branch runs BEFORE that gate anyway.
        private static async UniTask TestArriveSelfRepair()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            var backend = new LocalBackendImpl();
            var saveBackend = new LocalSaveBackend(
                backend, new GameClock(), new CmsProvider(), NewSaveDb(backend));
            NewSaveResult result =
                await saveBackend.CreateNewSaveAsync(TestSteamId, CancellationToken.None);
            if (!result.IsSuccess)
            {
                throw new Exception($"CreateNew IsSuccess=false, Error={result.Error}");
            }
            string saveIdStr = result.SaveId.Value.ToString();

            // Stage: pos = an ocean tile just outside the big land block, target = the deep
            // land center (unreachable by FindPath's radius-20 goal snap), move_start = 0.
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                raw.Execute(
                    "UPDATE fleets SET pos_x = ?, pos_y = ?, target_pos_x = ?, " +
                    "target_pos_y = ?, move_start_us = 0 WHERE save_id = ? AND fleet_idx = ?",
                    FleetTestTilemapSupport.SelfRepairPosX, FleetTestTilemapSupport.SelfRepairPosY,
                    FleetTestTilemapSupport.DeepLandX, FleetTestTilemapSupport.DeepLandY,
                    saveIdStr, defaultFleetIdx);
            }

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            var clock = new FakeGameClock(100000L);
            var fleetBackend = new LocalFleetBackend(
                backend, new LocalFleetDatabase(backend), new NetworkEventBus(),
                FleetTestTilemapSupport.FeatureProvider(), clock);
            await fleetBackend.LoadAndPublishAsync();

            NetworkResponse<FleetArrive> resp = await fleetBackend.ArriveAsync();
            if (!resp.IsSuccess)
            {
                throw new Exception(
                    $"self-repair Arrive rejected: {resp.ErrorData?.Info?.Code} " +
                    "(expected a successful snap within radius 50)");
            }

            // The arrived position must be a navigable sea tile (the snap), NOT the deep land
            // center, and persisted pos == target.
            Fleet f = resp.Data.Fleet;
            WorldTilemapData tilemap = await FleetTestTilemapSupport.FeatureProvider().GetAsync();
            if (tilemap.IsLand((int)f.PosX, (int)f.PosY))
            {
                throw new Exception(
                    $"self-repair arrived on land ({(int)f.PosX},{(int)f.PosY}) — snap failed");
            }
            if ((int)f.PosX == FleetTestTilemapSupport.DeepLandX &&
                (int)f.PosY == FleetTestTilemapSupport.DeepLandY)
            {
                throw new Exception("self-repair arrived at the unreachable land center (no snap)");
            }
            FleetSeedRow row = await ReadFleetRowAsync(backend);
            if (row.PosX != (int)f.PosX || row.PosY != (int)f.PosY ||
                row.TargetPosX != row.PosX || row.TargetPosY != row.PosY)
            {
                throw new Exception("persisted self-repair pos/target mismatch (should be the snap tile)");
            }
        }

        // --- Helpers ---

        // Wraps a LocalBackend + its LocalFleetBackend so a test can reach the mutation
        // surface (backend.Fleet) and the raw DB (for row read-back) through one object.
        private sealed class FleetTestContext
        {
            public LocalBackendImpl Backend { get; }
            public LocalFleetBackend Fleet { get; }

            public FleetTestContext(LocalBackendImpl backend, LocalFleetBackend fleet)
            {
                Backend = backend;
                Fleet = fleet;
            }
        }

        // Creates a fresh save (seeding the CMS default fleet), then constructs + loads a
        // real LocalFleetBackend over the feature fixture and a FakeGameClock seeded to
        // `nowSec`. Returns the context (backend.Fleet for the mutation, the clock to advance).
        private static async UniTask<(FleetTestContext ctx, FakeGameClock clock)> FreshLoadedBackendAsync(long nowSec)
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            var backend = new LocalBackendImpl();
            var saveBackend = new LocalSaveBackend(
                backend, new GameClock(), new CmsProvider(), NewSaveDb(backend));
            NewSaveResult result =
                await saveBackend.CreateNewSaveAsync(TestSteamId, CancellationToken.None);
            if (!result.IsSuccess)
            {
                throw new Exception($"CreateNew IsSuccess=false, Error={result.Error}");
            }

            var clock = new FakeGameClock(nowSec);
            var fleetBackend = new LocalFleetBackend(
                backend, new LocalFleetDatabase(backend), new NetworkEventBus(),
                FleetTestTilemapSupport.FeatureProvider(), clock);
            await fleetBackend.LoadAndPublishAsync();

            return (new FleetTestContext(backend, fleetBackend), clock);
        }

        private static void AssertReject(
            bool isSuccess, EErrorCode? actual, EErrorCode expected, string label)
        {
            if (isSuccess)
            {
                throw new Exception($"{label}: expected reject {expected}, got success");
            }
            if (actual != expected)
            {
                throw new Exception($"{label}: reject code {actual}, want {expected}");
            }
        }

        // Reads the single seeded fleet row back via our own keyed raw connection (the
        // production FleetRow is internal to Assembly-CSharp; FleetSeedRow is the editor
        // POCO). Drains first so the file is unlocked.
        private static async UniTask<FleetSeedRow> ReadFleetRowAsync(LocalBackendImpl backend)
        {
            string saveIdStr = backend.ActiveSaveId.Value.ToString();
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                List<FleetSeedRow> rows = raw.Query<FleetSeedRow>(
                    "SELECT pos_x, pos_y, target_pos_x, target_pos_y, move_start_us " +
                    "FROM fleets WHERE save_id = ? AND fleet_idx = ?",
                    saveIdStr, defaultFleetIdx);
                if (rows.Count != 1)
                {
                    throw new Exception($"fleet row read-back count={rows.Count}, want 1");
                }
                return rows[0];
            }
        }

        private sealed class FleetSeedRow
        {
            [SQLite.Column("pos_x")]
            public int PosX { get; set; }

            [SQLite.Column("pos_y")]
            public int PosY { get; set; }

            [SQLite.Column("target_pos_x")]
            public int TargetPosX { get; set; }

            [SQLite.Column("target_pos_y")]
            public int TargetPosY { get; set; }

            [SQLite.Column("move_start_us")]
            public long? MoveStartUs { get; set; }
        }

        private static SQLite.SQLiteConnection OpenRaw()
        {
            byte[] key = SaveKeyDerivation.DeriveKey(TestSteamId);
            var connString = new SQLite.SQLiteConnectionString(
                TestDbPath(),
                SQLite.SQLiteOpenFlags.Create | SQLite.SQLiteOpenFlags.ReadWrite | SQLite.SQLiteOpenFlags.FullMutex,
                storeDateTimeAsTicks: false,
                key: key);
            return new SQLite.SQLiteConnection(connString);
        }

        private static string TestDbPath()
        {
            return System.IO.Path.Combine(
                Application.persistentDataPath, $"LocalBackend_{TestSteamId}.db");
        }

        private static LocalSaveDatabase NewSaveDb(LocalBackendImpl backend)
        {
            return new LocalSaveDatabase(
                backend,
                new LocalItemDatabase(backend),
                new LocalFacilityDatabase(backend, new LocalItemDatabase(backend)),
                new LocalFleetDatabase(backend),
                new LocalMailDatabase(backend, new LocalItemDatabase(backend)),
                new LocalCrewDatabase(backend));
        }
    }
}
#endif
