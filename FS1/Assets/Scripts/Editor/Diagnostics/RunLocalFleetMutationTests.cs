#if FS1_INCLUDE_LOCALBACKEND
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Backend;
using FS1.Backend.Dto;
using FS1.Backend.Local;
using FS1.Backend.Local.World;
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
    // Fleet localbackend MUTATION tests — exercise LocalFleetBackend's IFleetBackend authority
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

        // The default fleet's DERIVED per-fleet speed = avg(member-ship Knot) × FleetSpeedPerKnot.
        // The New-Game seed puts one ship (ship_no 1, CmsShipRow.Knot = 10) in the default fleet, so
        // its speed = 10 × FleetSpeedPerKnot (0.01875) = 0.1875 tiles/sec — the SAME value the
        // backend's ToWireDto/eta math derives, so the independent eta recompute below matches.
        // Update this mirror if the CMS ship data (default ship's Knot) changes.
        private const float Speed = 10f * FleetSpeedPerKnot.Value;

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
            await Run("WireParity: Target 응답 = go toProtoFleet (eta/waypointCount)",
                TestTargetReplyWireParity, v => passed += v, e => failed += e);
            await Run("WireParity: Arrive 응답 = 정지 zero-triple (MoveStartUnixSec 포함)",
                TestArriveReplyWireParity, v => passed += v, e => failed += e);
            await Run("WireParity: 이동 중 status 로드 = go toProtoFleets (eta/waypointCount)",
                TestStatusLoadMovingWireParity, v => passed += v, e => failed += e);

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
            if (!row.MoveStartUnixSec.HasValue || row.MoveStartUnixSec.Value != now)
            {
                throw new Exception(
                    $"persisted move_start={row.MoveStartUnixSec}, want {now} (Unix seconds)");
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

            // A ~25-tile leg at the derived per-fleet speed takes ~25/Speed seconds;
            // arriving at the same instant (elapsed 0) is always too early.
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

            // Advance well past the leg duration. At the derived speed (0.1875 tiles/sec) a ~25-tile
            // leg takes ~133s, so jump 2000s to clear the too-early gate with a comfortable margin.
            clock.NowSec = now + 2000;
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
            long userId = result.SaveId.Value.Value;

            // Stage: pos = an ocean tile just outside the big land block, target = the deep
            // land center (unreachable by FindPath's radius-20 goal snap), move_start = 0.
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                raw.Execute(
                    "UPDATE fleets SET pos_x = ?, pos_y = ?, target_pos_x = ?, " +
                    "target_pos_y = ?, move_start_unix_sec = 0 WHERE user_id = ? AND fleet_idx = ?",
                    FleetTestTilemapSupport.SelfRepairPosX, FleetTestTilemapSupport.SelfRepairPosY,
                    FleetTestTilemapSupport.DeepLandX, FleetTestTilemapSupport.DeepLandY,
                    userId, defaultFleetIdx);
            }

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            var clock = new FakeGameClock(100000L);
            var cms = new CmsProvider(); // satisfies the new assignCrew ctor deps
            var fleetModel = new LocalFleetModel();
            var crewDb = new LocalCrewDatabase(backend);
            var crewModel = new LocalCrewModel();
            var rebuilder = new LocalAssignmentRebuilder(backend, crewDb, crewModel, new LocalFacilityModel(), fleetModel, cms);
            var fleetBackend = new LocalFleetBackend(
                backend, new LocalFleetDatabase(backend), new NetworkEventBus(),
                FleetTestTilemapSupport.FeatureProvider(), clock,
                fleetModel, new LocalTrackModel(), crewModel, crewDb, rebuilder, cms,
                new LocalFleetWorld(fleetModel, cms, rebuilder), new LocalShipyardModel(), new LocalItemModel());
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

        // WIRE PARITY (go toProtoFleet, fleet.go:496): the published moving fleet must
        // carry the SAME EtaArrivalUnixSec / WaypointCount the go server would emit. Recomputed
        // independently here via FleetMovementCalculator over an identical fixture tilemap
        // — its PathLength / FullPathWaypointCount are the documented server-formula
        // quantities (eta = move_start + ceil(PathLength/speed), wc = len(path)).
        private static async UniTask TestTargetReplyWireParity()
        {
            const long now = 2000L;
            var (backend, _) = await FreshLoadedBackendAsync(now);

            int goalX = defaultFleetPosX + 25;
            int goalY = defaultFleetPosY;
            NetworkResponse<FleetTarget> resp = await backend.Fleet.TargetAsync(goalX, goalY);
            if (!resp.IsSuccess)
            {
                throw new Exception($"Target rejected: {resp.ErrorData?.Info?.Code}");
            }

            Fleet f = resp.Data.Fleet;
            if ((long)f.MoveStartUnixSec != now)
            {
                throw new Exception($"published MoveStartUnixSec={(long)f.MoveStartUnixSec}, want {now}");
            }

            // Independent recompute over a FRESH provider building the same deterministic
            // fixture — the test must not share the backend's cached path.
            WorldTilemapData tilemap =
                await FleetTestTilemapSupport.FeatureProvider().GetAsync();
            FleetMovementResult expected =
                FleetMovementCalculator.Calculate(f, Speed, tilemap, now);
            if (expected.PathLength <= 0f || expected.FullPathWaypointCount <= 0)
            {
                throw new Exception("fixture leg unexpectedly unresolvable — test setup broken");
            }
            long expectedEta = now + (long)Math.Ceiling(expected.PathLength / Speed);
            if ((long)f.EtaArrivalUnixSec != expectedEta)
            {
                throw new Exception(
                    $"published EtaArrivalUnixSec={(long)f.EtaArrivalUnixSec}, want {expectedEta} " +
                    $"(move_start {now} + ceil({expected.PathLength}/{Speed}))");
            }
            if (f.WaypointCount != expected.FullPathWaypointCount)
            {
                throw new Exception(
                    $"published WaypointCount={f.WaypointCount}, want {expected.FullPathWaypointCount}");
            }
        }

        // WIRE PARITY: a just-arrived fleet is stationary, so the published FleetArrive DTO
        // must take go toProtoFleet's all-zero short-circuit — MoveStartUnixSec / EtaArrivalUnixSec /
        // WaypointCount all 0 ON THE WIRE — while the persisted row still records
        // move_start = arrival-now (storage is unchanged; only the emission zeroes it,
        // exactly like go, whose stationary branch ignores the stored MoveStartTime).
        private static async UniTask TestArriveReplyWireParity()
        {
            const long start = 3000L;
            var (backend, clock) = await FreshLoadedBackendAsync(start);

            int goalX = defaultFleetPosX + 10;
            int goalY = defaultFleetPosY;
            NetworkResponse<FleetTarget> target = await backend.Fleet.TargetAsync(goalX, goalY);
            if (!target.IsSuccess)
            {
                throw new Exception($"Target rejected: {target.ErrorData?.Info?.Code}");
            }

            // Advance well past the 10-tile leg's eta so the too-early gate passes.
            clock.NowSec = start + 1000L;
            NetworkResponse<FleetArrive> resp = await backend.Fleet.ArriveAsync();
            if (!resp.IsSuccess)
            {
                throw new Exception($"Arrive rejected: {resp.ErrorData?.Info?.Code}");
            }

            Fleet f = resp.Data.Fleet;
            if ((int)f.PosX != goalX || (int)f.PosY != goalY
                || (int)f.TargetPosX != goalX || (int)f.TargetPosY != goalY)
            {
                throw new Exception("arrived fleet pos/target must both be the goal tile");
            }
            if ((long)f.MoveStartUnixSec != 0L || (long)f.EtaArrivalUnixSec != 0L || f.WaypointCount != 0)
            {
                throw new Exception(
                    $"arrive reply must be the stationary zero-triple; got MoveStartUnixSec=" +
                    $"{(long)f.MoveStartUnixSec}, Eta={(long)f.EtaArrivalUnixSec}, Wc={f.WaypointCount}");
            }

            // Storage keeps the arrival timestamp (go SetFleetArrive parity) — only the
            // wire emission zeroes it.
            FleetSeedRow row = await ReadFleetRowAsync(backend.Backend);
            if (!row.MoveStartUnixSec.HasValue || row.MoveStartUnixSec.Value != clock.NowSec)
            {
                throw new Exception(
                    $"persisted move_start={row.MoveStartUnixSec}, want {clock.NowSec} (arrival now)");
            }
        }

        // WIRE PARITY: the status LOAD path (LoadAndPublishAsync) must emit the same
        // moving-fleet eta/waypointCount as the mutation replies — covering the
        // HasMovingEntry tilemap-resolve branch and ToWireStatusDtos. Stages a moving leg
        // via TargetAsync, then re-loads with a SECOND backend instance (fresh model, fresh
        // path cache) over its own bus and asserts the captured FleetStatus.
        private static async UniTask TestStatusLoadMovingWireParity()
        {
            const long now = 4000L;
            var (backend, _) = await FreshLoadedBackendAsync(now);

            int goalX = defaultFleetPosX + 25;
            int goalY = defaultFleetPosY;
            NetworkResponse<FleetTarget> target = await backend.Fleet.TargetAsync(goalX, goalY);
            if (!target.IsSuccess)
            {
                throw new Exception($"Target rejected: {target.ErrorData?.Info?.Code}");
            }
            Fleet expectedWire = target.Data.Fleet;

            var eventBus = new NetworkEventBus();
            FleetStatus captured = null;
            Action<FleetStatus> handler = s => captured = s;
            eventBus.Subscribe(handler);
            try
            {
                var cms2 = new CmsProvider(); // satisfies the new assignCrew ctor deps
                var fleetModel2 = new LocalFleetModel();
                var crewDb2 = new LocalCrewDatabase(backend.Backend);
                var crewModel2 = new LocalCrewModel();
                var rebuilder2 = new LocalAssignmentRebuilder(backend.Backend, crewDb2, crewModel2, new LocalFacilityModel(), fleetModel2, cms2);
                var loader = new LocalFleetBackend(
                    backend.Backend, new LocalFleetDatabase(backend.Backend), eventBus,
                    FleetTestTilemapSupport.FeatureProvider(), new FakeGameClock(now),
                    fleetModel2, new LocalTrackModel(), crewModel2, crewDb2, rebuilder2, cms2,
                    new LocalFleetWorld(fleetModel2, cms2, rebuilder2), new LocalShipyardModel(), new LocalItemModel());
                await loader.LoadAndPublishAsync();
            }
            finally
            {
                eventBus.Unsubscribe(handler);
            }

            if (captured == null)
            {
                throw new Exception("LoadAndPublishAsync did not publish a FleetStatus");
            }
            Fleet f = captured.Fleets.FirstOrDefault(x => (int)x.No == defaultFleetIdx);
            if (f == null)
            {
                throw new Exception("FleetStatus is missing the staged moving fleet");
            }
            if ((long)f.MoveStartUnixSec != (long)expectedWire.MoveStartUnixSec
                || (long)f.EtaArrivalUnixSec != (long)expectedWire.EtaArrivalUnixSec
                || f.WaypointCount != expectedWire.WaypointCount)
            {
                throw new Exception(
                    "status-load wire DTO diverges from the target reply for the same leg: " +
                    $"load (ms={(long)f.MoveStartUnixSec}, eta={(long)f.EtaArrivalUnixSec}, wc={f.WaypointCount}) vs " +
                    $"reply (ms={(long)expectedWire.MoveStartUnixSec}, eta={(long)expectedWire.EtaArrivalUnixSec}, " +
                    $"wc={expectedWire.WaypointCount})");
            }
            if ((long)f.EtaArrivalUnixSec <= now || f.WaypointCount <= 0)
            {
                throw new Exception(
                    $"moving fleet must carry a future eta and a positive waypoint count; " +
                    $"got eta={(long)f.EtaArrivalUnixSec}, wc={f.WaypointCount}");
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
            var cms3 = new CmsProvider(); // satisfies the new assignCrew ctor deps
            var fleetModel3 = new LocalFleetModel();
            var crewDb3 = new LocalCrewDatabase(backend);
            var crewModel3 = new LocalCrewModel();
            var rebuilder3 = new LocalAssignmentRebuilder(backend, crewDb3, crewModel3, new LocalFacilityModel(), fleetModel3, cms3);
            var fleetBackend = new LocalFleetBackend(
                backend, new LocalFleetDatabase(backend), new NetworkEventBus(),
                FleetTestTilemapSupport.FeatureProvider(), clock,
                fleetModel3, new LocalTrackModel(), crewModel3, crewDb3, rebuilder3, cms3,
                new LocalFleetWorld(fleetModel3, cms3, rebuilder3), new LocalShipyardModel(), new LocalItemModel());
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
            long userId = backend.ActiveSaveId.Value.Value;
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                List<FleetSeedRow> rows = raw.Query<FleetSeedRow>(
                    "SELECT pos_x, pos_y, target_pos_x, target_pos_y, move_start_unix_sec " +
                    "FROM fleets WHERE user_id = ? AND fleet_idx = ?",
                    userId, defaultFleetIdx);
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

            [SQLite.Column("move_start_unix_sec")]
            public long? MoveStartUnixSec { get; set; }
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
    }
}
#endif
