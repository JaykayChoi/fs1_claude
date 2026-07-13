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
using FS1.Core.Ocean;
using FS1.Network;
using FS1.Network.Core;
using FS1.Network.L2C;
using FS1.Models;
using FS1.Backend.Dto;
using UnityEditor;
using UnityEngine;
// `LocalBackend` is both a namespace and a type; alias the type to use it unambiguously.
using LocalBackendImpl = FS1.Backend.Local.LocalBackend;

namespace FS1.Editor.Diagnostics
{
    // Crew assignment localbackend test runner — verifies that LocalFacilityBackend.AssignCrewAsync
    // and LocalFleetBackend.AssignCrewAsync correctly assign, move, displace, and reject crews
    // against the shared in-memory model (LocalCrewModel / LocalFacilityModel / LocalFleetModel,
    // which owns the ship entries — ships ride the fleet domain).
    //
    // Design invariant: the SAME crewModel / facilityModel / fleetModel instances are wired into
    // the rebuilder AND both backends, mirroring the DI singleton graph in production. Using
    // separate instances causes every assignment to reject InvalidState (stale-model guard)
    // because the model loaded by one backend is not the same object the other validates.
    //
    // CMS data used:
    //   Crew No=1 — Ship type (CrewAssignType=0) — ships only
    //   Crew No=2 — Facility type (CrewAssignType=1) — may work any facility
    //   CmsDefaultShipTable has exactly ONE row: No=1, ShipNo=1, FleetIdx=1
    //
    // Because only one ship is seeded by CreateNew, the pull-from-other-ship test raw-inserts
    // a second ship row to have two independent ships to work with.
    //
    // Cabin index mapping (1-based, cabin 1 = captain): crewNos[i] → ship_cabin_idx = i+1.
    //
    // facilities table: assigned_crew_no was DROPPED in Migration #6. Raw INSERTs into
    // facilities MUST NOT name that column.
    //
    // FacilityAssignCrew.Facilities is List<Facility>; entry fields: .Id (FacilityId),
    //   .AssignedCrewNo (CrewNo). Compare IDs via (ulong) cast.
    // FleetAssignCrew.Ships is List<Ship>; entry fields: .Id (ShipId),
    //   .AssignedCrewNos (List<CrewNo>). Compare IDs via (ulong) cast.
    //
    // 실행: 유니티 메뉴 "FS1/Test/Run LocalCrewAssign Tests" 또는
    //   unity-cli menu "FS1/Test/Run LocalCrewAssign Tests"
    public static class RunLocalCrewAssignTests
    {
        // Distinct from every other runner's TestSteamId to prevent file collisions.
        private const ulong TestSteamId = 7890123456789012UL;
        private const string ResultKey = "FS1.Test.RunLocalCrewAssignTests.Result";

        // CMS crew nos confirmed from CmsCrewTable.asset.
        private const int ShipTypeCrewNo = 1;    // CrewAssignType=Ship — cannot be on a facility
        private const int FacilityTypeCrewNo = 2; // CrewAssignType=Facility — wildcard for facilities

        [MenuItem("FS1/Test/Run LocalCrewAssign Tests")]
        public static void RunAllTests()
        {
            RunAllTestsAsync().Forget();
        }

        private static async UniTaskVoid RunAllTestsAsync()
        {
            Debug.Log("=== LocalCrewAssign 테스트 시작 ===");
            int passed = 0;
            int failed = 0;

            // CmsManager.Initialize is idempotent; needed so CreateNewSaveAsync can
            // seed default crews from the CMS item table.
            CmsManager.Initialize();

            PlayerPrefs.DeleteKey(ResultKey);
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            await Run("Facility: crew_no=2(Facility형)를 시설에 배정 성공",
                TestFacilityAssignHappyPath, v => passed += v, e => failed += e);
            await Run("Facility: crew_no=2를 A→B로 재배정 시 A는 해제되고 B에 배정",
                TestFacilityAutoMove, v => passed += v, e => failed += e);
            await Run("Facility: 생산 중 시설의 crew를 다른 시설로 옮기면 원 시설은 생산 대기(production_no 유지)",
                TestFacilityAutoMoveKeepsRecipe, v => passed += v, e => failed += e);
            await Run("Facility: crewNo=0으로 배정 해제",
                TestFacilityUnassign, v => passed += v, e => failed += e);
            await Run("Facility: crew_no=1(Ship형)을 시설에 배정하면 InvalidParam",
                TestFacilityRejectWrongCrewType, v => passed += v, e => failed += e);
            await Run("Fleet: crew_no=1(Ship형)을 선박에 배정 성공 (cabin_idx=1 확인)",
                TestFleetAssignHappyPath, v => passed += v, e => failed += e);
            await Run("Fleet: 다른 선박에 있던 crew를 이 선박으로 이동하면 원 선박 roster 해제",
                TestFleetPullFromOtherShip, v => passed += v, e => failed += e);
            await Run("Fleet: 빈 roster 목록으로 배정 시 전체 해제",
                TestFleetEmptyListClears, v => passed += v, e => failed += e);
            await Run("Fleet: crew_no=2(Facility형)를 선박에 배정하면 InvalidParam",
                TestFleetRejectWrongCrewType, v => passed += v, e => failed += e);
            await Run("Fleet: 중복 crew_no를 선박에 배정하면 InvalidParam",
                TestFleetRejectDuplicateCrew, v => passed += v, e => failed += e);
            await Run("Persistence: 배정 후 재로드 시 roster 유지",
                TestPersistenceAfterReload, v => passed += v, e => failed += e);

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            string summary =
                $"=== LocalCrewAssign 테스트 완료: {passed} passed, {failed} failed ===";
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

        // Test 1 — Facility happy path: assign a Facility-type crew (No=2) to a raw-seeded
        // facility. Verifies:
        //   (a) onSuccess is invoked (onError is not).
        //   (b) FacilityAssignCrew.Facilities contains the facility with AssignedCrewNo == 2.
        private static async UniTask TestFacilityAssignHappyPath()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            (LocalBackendImpl backend, long userId) = await CreateNewSaveAsync();
            long facilityId = await SeedFacilityAsync(userId);
            await SeedCrewAsync(userId, FacilityTypeCrewNo);

            Graph graph = await BuildGraphAsync(backend);
            await graph.FacilityBackend.LoadAndPublishAsync();
            await graph.FleetBackend.LoadAndPublishAsync();

            FacilityAssignCrew packet = null;
            string errorCode = null;
            await graph.FacilityBackend.AssignCrewAsync(
                new FacilityId((ulong)facilityId),
                new CrewNo(FacilityTypeCrewNo),
                r => packet = r,
                e => errorCode = e?.GetType().Name ?? "error");

            if (errorCode != null)
            {
                throw new Exception($"AssignCrewAsync failed: errorCode={errorCode}");
            }
            if (packet == null)
            {
                throw new Exception("AssignCrewAsync did not invoke onSuccess");
            }

            // FacilityAssignCrew.Facilities is List<Facility>; compare by (ulong) cast on Id.
            Facility facEntry = packet.Facilities
                ?.FirstOrDefault(f => (ulong)f.Id == (ulong)facilityId);
            if (facEntry == null)
            {
                throw new Exception(
                    $"FacilityAssignCrew.Facilities has no entry for facilityId={facilityId}");
            }
            if ((int)facEntry.AssignedCrewNo != FacilityTypeCrewNo)
            {
                throw new Exception(
                    $"FacilityAssignCrew.Facilities[{facilityId}].AssignedCrewNo=" +
                    $"{(int)facEntry.AssignedCrewNo}, want {FacilityTypeCrewNo}");
            }
        }

        // Test 2 — Facility auto-move: assign crew No=2 to facility A, then reassign to B.
        // After the second call:
        //   - Facilities contains facility A with AssignedCrewNo == 0 (auto-displaced).
        //   - Facilities contains facility B with AssignedCrewNo == FacilityTypeCrewNo.
        private static async UniTask TestFacilityAutoMove()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            (LocalBackendImpl backend, long userId) = await CreateNewSaveAsync();
            long facilityIdA = await SeedFacilityAsync(userId);
            long facilityIdB = await SeedFacilityAsync(userId);
            await SeedCrewAsync(userId, FacilityTypeCrewNo);

            Graph graph = await BuildGraphAsync(backend);
            await graph.FacilityBackend.LoadAndPublishAsync();
            await graph.FleetBackend.LoadAndPublishAsync();

            // First assign: crew → facility A.
            string firstError = null;
            await graph.FacilityBackend.AssignCrewAsync(
                new FacilityId((ulong)facilityIdA),
                new CrewNo(FacilityTypeCrewNo),
                _ => { },
                e => firstError = e?.GetType().Name ?? "error");
            if (firstError != null)
            {
                throw new Exception($"First AssignCrewAsync failed: errorCode={firstError}");
            }

            // Second assign: same crew → facility B (must auto-displace from A).
            FacilityAssignCrew movePacket = null;
            string moveError = null;
            await graph.FacilityBackend.AssignCrewAsync(
                new FacilityId((ulong)facilityIdB),
                new CrewNo(FacilityTypeCrewNo),
                r => movePacket = r,
                e => moveError = e?.GetType().Name ?? "error");
            if (moveError != null)
            {
                throw new Exception($"Second AssignCrewAsync failed: errorCode={moveError}");
            }
            if (movePacket == null)
            {
                throw new Exception("Second AssignCrewAsync did not invoke onSuccess");
            }

            // Facility A must now show AssignedCrewNo == 0 (cleared by the auto-displace).
            Facility entryA = movePacket.Facilities
                ?.FirstOrDefault(f => (ulong)f.Id == (ulong)facilityIdA);
            if (entryA == null)
            {
                throw new Exception(
                    $"FacilityAssignCrew.Facilities has no entry for facilityIdA={facilityIdA} " +
                    "(auto-displace must emit the source facility in the change-set)");
            }
            if ((int)entryA.AssignedCrewNo != 0)
            {
                throw new Exception(
                    $"Facility A AssignedCrewNo={(int)entryA.AssignedCrewNo}, " +
                    "want 0 (displaced crew should clear the old facility)");
            }

            // Facility B must show the crew assigned.
            Facility entryB = movePacket.Facilities
                ?.FirstOrDefault(f => (ulong)f.Id == (ulong)facilityIdB);
            if (entryB == null)
            {
                throw new Exception(
                    $"FacilityAssignCrew.Facilities has no entry for facilityIdB={facilityIdB}");
            }
            if ((int)entryB.AssignedCrewNo != FacilityTypeCrewNo)
            {
                throw new Exception(
                    $"Facility B AssignedCrewNo={(int)entryB.AssignedCrewNo}, " +
                    $"want {FacilityTypeCrewNo}");
            }
        }

        // Test 2b — Auto-move leaves the pulled-from facility in 생산 대기. Facility A has a
        // recipe (production_no != 0) with crew No=2 on it; reassigning that crew to facility B
        // removes A's crew but KEEPS A's production_no (the recipe stays selected). "Producing"
        // is the production_no AND assigned_crew_no 2-AND, so A no longer produces; the client
        // (crop overlay + 생산 중 popup) keys on the same 2-AND and stops animating the instant
        // the crew leaves.
        private static async UniTask TestFacilityAutoMoveKeepsRecipe()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            (LocalBackendImpl backend, long userId) = await CreateNewSaveAsync();
            const int productionNo = 1;
            const long producingStartUnixSec = 1_000_000_000L;
            long facilityIdA = await SeedProducingFacilityAsync(userId, productionNo, producingStartUnixSec);
            long facilityIdB = await SeedFacilityAsync(userId);
            // The crew starts ON facility A (so the move pulls it off A).
            await SeedCrewAssignedToFacilityAsync(userId, FacilityTypeCrewNo, facilityIdA);

            Graph graph = await BuildGraphAsync(backend);
            await graph.FacilityBackend.LoadAndPublishAsync();
            await graph.FleetBackend.LoadAndPublishAsync();

            // Move the crew A → B.
            FacilityAssignCrew movePacket = null;
            string moveError = null;
            await graph.FacilityBackend.AssignCrewAsync(
                new FacilityId((ulong)facilityIdB),
                new CrewNo(FacilityTypeCrewNo),
                r => movePacket = r,
                e => moveError = e?.GetType().Name ?? "error");
            if (moveError != null)
            {
                throw new Exception($"Auto-move AssignCrewAsync failed: errorCode={moveError}");
            }
            if (movePacket == null)
            {
                throw new Exception("Auto-move AssignCrewAsync did not invoke onSuccess");
            }

            Facility entryA = movePacket.Facilities
                ?.FirstOrDefault(f => (ulong)f.Id == (ulong)facilityIdA);
            if (entryA == null)
            {
                throw new Exception(
                    $"Auto-move packet has no entry for pulled-from facilityIdA={facilityIdA}");
            }
            if ((int)entryA.AssignedCrewNo != 0)
            {
                throw new Exception(
                    $"Facility A AssignedCrewNo={(int)entryA.AssignedCrewNo}, want 0 (crew moved away)");
            }
            if ((int)entryA.ProductionNo != productionNo)
            {
                throw new Exception(
                    $"Facility A ProductionNo={(int)entryA.ProductionNo}, want {productionNo} " +
                    "(pulling the crew must KEEP the recipe selected — 생산 대기, not stop it)");
            }

            Facility entryB = movePacket.Facilities
                ?.FirstOrDefault(f => (ulong)f.Id == (ulong)facilityIdB);
            if (entryB == null || (int)entryB.AssignedCrewNo != FacilityTypeCrewNo)
            {
                throw new Exception(
                    $"Facility B must hold the moved crew {FacilityTypeCrewNo}, " +
                    $"got {(entryB == null ? "missing" : ((int)entryB.AssignedCrewNo).ToString())}");
            }
        }

        // Test 3 — Facility unassign: assign crew No=2 to a facility, then call
        // AssignCrewAsync with crewNo=0. The packet's Facilities list must contain the
        // facility with AssignedCrewNo == 0.
        private static async UniTask TestFacilityUnassign()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            (LocalBackendImpl backend, long userId) = await CreateNewSaveAsync();
            long facilityId = await SeedFacilityAsync(userId);
            await SeedCrewAsync(userId, FacilityTypeCrewNo);

            Graph graph = await BuildGraphAsync(backend);
            await graph.FacilityBackend.LoadAndPublishAsync();
            await graph.FleetBackend.LoadAndPublishAsync();

            // Assign first.
            string assignError = null;
            await graph.FacilityBackend.AssignCrewAsync(
                new FacilityId((ulong)facilityId),
                new CrewNo(FacilityTypeCrewNo),
                _ => { },
                e => assignError = e?.GetType().Name ?? "error");
            if (assignError != null)
            {
                throw new Exception($"Initial assign failed: errorCode={assignError}");
            }

            // Unassign with crewNo=0.
            FacilityAssignCrew unassignPacket = null;
            string unassignError = null;
            await graph.FacilityBackend.AssignCrewAsync(
                new FacilityId((ulong)facilityId),
                new CrewNo(0),
                r => unassignPacket = r,
                e => unassignError = e?.GetType().Name ?? "error");
            if (unassignError != null)
            {
                throw new Exception($"Unassign failed: errorCode={unassignError}");
            }
            if (unassignPacket == null)
            {
                throw new Exception("Unassign did not invoke onSuccess");
            }

            Facility entry = unassignPacket.Facilities
                ?.FirstOrDefault(f => (ulong)f.Id == (ulong)facilityId);
            if (entry == null)
            {
                throw new Exception(
                    $"Unassign packet has no entry for facilityId={facilityId}");
            }
            if ((int)entry.AssignedCrewNo != 0)
            {
                throw new Exception(
                    $"After unassign AssignedCrewNo={(int)entry.AssignedCrewNo}, want 0");
            }
        }

        // Test 4 — Facility reject: crew No=1 (Ship type) on a facility must invoke onError.
        // The backend mirrors the go server's crew-type gate: facility assignments require
        // CrewAssignType == Facility.
        private static async UniTask TestFacilityRejectWrongCrewType()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            (LocalBackendImpl backend, long userId) = await CreateNewSaveAsync();
            long facilityId = await SeedFacilityAsync(userId);
            await SeedCrewAsync(userId, ShipTypeCrewNo);

            Graph graph = await BuildGraphAsync(backend);
            await graph.FacilityBackend.LoadAndPublishAsync();
            await graph.FleetBackend.LoadAndPublishAsync();

            bool onSuccessCalled = false;
            bool onErrorCalled = false;
            await graph.FacilityBackend.AssignCrewAsync(
                new FacilityId((ulong)facilityId),
                new CrewNo(ShipTypeCrewNo),
                _ => onSuccessCalled = true,
                _ => onErrorCalled = true);

            if (onSuccessCalled)
            {
                throw new Exception(
                    "AssignCrewAsync succeeded for Ship-type crew on facility (should reject)");
            }
            if (!onErrorCalled)
            {
                throw new Exception(
                    "AssignCrewAsync neither succeeded nor errored (no callback invoked)");
            }
        }

        // Test 5 — Fleet happy path: assign [crew_no=1 (Ship type)] to the default ship
        // seeded by CreateNew. Verifies:
        //   (a) onSuccess is invoked.
        //   (b) The raw crews row has assigned_id == shipId and ship_cabin_idx == 1
        //       (1-based; crewNos[0] → cabin 1 = captain).
        private static async UniTask TestFleetAssignHappyPath()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            (LocalBackendImpl backend, long userId) = await CreateNewSaveAsync();
            await SeedCrewAsync(userId, ShipTypeCrewNo);
            long shipId = await GetFirstShipIdAsync(userId);

            Graph graph = await BuildGraphAsync(backend);
            await graph.FacilityBackend.LoadAndPublishAsync();
            await graph.FleetBackend.LoadAndPublishAsync();

            FleetAssignCrew packet = null;
            string errorCode = null;
            await graph.FleetBackend.AssignCrewAsync(
                new ShipId((ulong)shipId),
                new List<CrewNo> { new CrewNo(ShipTypeCrewNo) },
                r => packet = r,
                e => errorCode = e?.GetType().Name ?? "error");

            if (errorCode != null)
            {
                throw new Exception($"Fleet AssignCrewAsync failed: errorCode={errorCode}");
            }
            if (packet == null)
            {
                throw new Exception("Fleet AssignCrewAsync did not invoke onSuccess");
            }

            // Verify the raw crews row: assigned_id must equal shipId and ship_cabin_idx must be 1.
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                List<CrewAssignRow> rows = raw.Query<CrewAssignRow>(
                    "SELECT assigned_id, ship_cabin_idx FROM crews " +
                    "WHERE user_id = ? AND crew_no = ?",
                    userId, ShipTypeCrewNo);
                if (rows.Count != 1)
                {
                    throw new Exception(
                        $"crews row count={rows.Count} for crew_no={ShipTypeCrewNo}, want 1");
                }
                if (rows[0].AssignedId != shipId)
                {
                    throw new Exception(
                        $"crews.assigned_id={rows[0].AssignedId}, want shipId={shipId}");
                }
                if (rows[0].ShipCabinIdx != 1)
                {
                    throw new Exception(
                        $"crews.ship_cabin_idx={rows[0].ShipCabinIdx}, want 1 (captain slot)");
                }
            }
        }

        // Test 6 — Fleet pull-from-other-ship: assign crew No=1 to ship1, then reassign to
        // a raw-seeded ship2. After the reassignment:
        //   - FleetAssignCrew.Ships contains ship1 with an empty AssignedCrewNos.
        //   - FleetAssignCrew.Ships contains ship2 with [crew_no=1].
        // A second ship is raw-inserted because CreateNew seeds only one default ship.
        private static async UniTask TestFleetPullFromOtherShip()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            (LocalBackendImpl backend, long userId) = await CreateNewSaveAsync();
            await SeedCrewAsync(userId, ShipTypeCrewNo);
            long ship1Id = await GetFirstShipIdAsync(userId);
            // Raw-insert a second ship (ship_no=1, fleet_idx=2) for the pull scenario.
            long ship2Id = await SeedShipAsync(userId, shipNo: 1, fleetIdx: 2);

            Graph graph = await BuildGraphAsync(backend);
            await graph.FacilityBackend.LoadAndPublishAsync();
            await graph.FleetBackend.LoadAndPublishAsync();

            // Assign crew to ship1.
            string firstError = null;
            await graph.FleetBackend.AssignCrewAsync(
                new ShipId((ulong)ship1Id),
                new List<CrewNo> { new CrewNo(ShipTypeCrewNo) },
                _ => { },
                e => firstError = e?.GetType().Name ?? "error");
            if (firstError != null)
            {
                throw new Exception($"Initial fleet assign failed: errorCode={firstError}");
            }

            // Reassign same crew to ship2 — ship1 must be cleared.
            FleetAssignCrew movePacket = null;
            string moveError = null;
            await graph.FleetBackend.AssignCrewAsync(
                new ShipId((ulong)ship2Id),
                new List<CrewNo> { new CrewNo(ShipTypeCrewNo) },
                r => movePacket = r,
                e => moveError = e?.GetType().Name ?? "error");
            if (moveError != null)
            {
                throw new Exception($"Fleet reassign failed: errorCode={moveError}");
            }
            if (movePacket == null)
            {
                throw new Exception("Fleet reassign did not invoke onSuccess");
            }

            // ship1 must appear in the packet with an empty roster.
            Ship ship1Entry = movePacket.Ships
                ?.FirstOrDefault(s => (ulong)s.Id == (ulong)ship1Id);
            if (ship1Entry == null)
            {
                throw new Exception(
                    $"FleetAssignCrew.Ships has no entry for ship1Id={ship1Id} " +
                    "(pull must emit the source ship in the change-set)");
            }
            if (ship1Entry.AssignedCrewNos != null && ship1Entry.AssignedCrewNos.Count != 0)
            {
                throw new Exception(
                    $"ship1 AssignedCrewNos.Count={ship1Entry.AssignedCrewNos?.Count}, " +
                    "want 0 (crew was pulled to ship2)");
            }

            // ship2 must appear with the crew in its roster.
            Ship ship2Entry = movePacket.Ships
                ?.FirstOrDefault(s => (ulong)s.Id == (ulong)ship2Id);
            if (ship2Entry == null)
            {
                throw new Exception(
                    $"FleetAssignCrew.Ships has no entry for ship2Id={ship2Id}");
            }
            if (ship2Entry.AssignedCrewNos == null || ship2Entry.AssignedCrewNos.Count != 1)
            {
                throw new Exception(
                    $"ship2 AssignedCrewNos.Count={ship2Entry.AssignedCrewNos?.Count}, want 1");
            }
            if ((int)ship2Entry.AssignedCrewNos[0] != ShipTypeCrewNo)
            {
                throw new Exception(
                    $"ship2 AssignedCrewNos[0]={(int)ship2Entry.AssignedCrewNos[0]}, " +
                    $"want {ShipTypeCrewNo}");
            }
        }

        // Test 7 — Fleet empty-list-clears: assign crew No=1 to a ship, then call
        // AssignCrewAsync with an empty list. The packet's Ships list must contain the ship
        // with an empty AssignedCrewNos (roster fully cleared).
        private static async UniTask TestFleetEmptyListClears()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            (LocalBackendImpl backend, long userId) = await CreateNewSaveAsync();
            await SeedCrewAsync(userId, ShipTypeCrewNo);
            long shipId = await GetFirstShipIdAsync(userId);

            Graph graph = await BuildGraphAsync(backend);
            await graph.FacilityBackend.LoadAndPublishAsync();
            await graph.FleetBackend.LoadAndPublishAsync();

            // First assign.
            string assignError = null;
            await graph.FleetBackend.AssignCrewAsync(
                new ShipId((ulong)shipId),
                new List<CrewNo> { new CrewNo(ShipTypeCrewNo) },
                _ => { },
                e => assignError = e?.GetType().Name ?? "error");
            if (assignError != null)
            {
                throw new Exception($"Initial fleet assign failed: errorCode={assignError}");
            }

            // Clear roster with an empty list.
            FleetAssignCrew clearPacket = null;
            string clearError = null;
            await graph.FleetBackend.AssignCrewAsync(
                new ShipId((ulong)shipId),
                new List<CrewNo>(),
                r => clearPacket = r,
                e => clearError = e?.GetType().Name ?? "error");
            if (clearError != null)
            {
                throw new Exception($"Fleet clear failed: errorCode={clearError}");
            }
            if (clearPacket == null)
            {
                throw new Exception("Fleet clear did not invoke onSuccess");
            }

            Ship shipEntry = clearPacket.Ships
                ?.FirstOrDefault(s => (ulong)s.Id == (ulong)shipId);
            if (shipEntry == null)
            {
                throw new Exception(
                    $"FleetAssignCrew.Ships has no entry for shipId={shipId}");
            }
            if (shipEntry.AssignedCrewNos != null && shipEntry.AssignedCrewNos.Count != 0)
            {
                throw new Exception(
                    $"After clear AssignedCrewNos.Count={shipEntry.AssignedCrewNos?.Count}, " +
                    "want 0");
            }
        }

        // Test 8 — Fleet reject wrong crew type: crew No=2 (Facility type) on a ship must
        // invoke onError (type mismatch — ships only accept Ship-type crews).
        private static async UniTask TestFleetRejectWrongCrewType()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            (LocalBackendImpl backend, long userId) = await CreateNewSaveAsync();
            await SeedCrewAsync(userId, FacilityTypeCrewNo);
            long shipId = await GetFirstShipIdAsync(userId);

            Graph graph = await BuildGraphAsync(backend);
            await graph.FacilityBackend.LoadAndPublishAsync();
            await graph.FleetBackend.LoadAndPublishAsync();

            bool onSuccessCalled = false;
            bool onErrorCalled = false;
            await graph.FleetBackend.AssignCrewAsync(
                new ShipId((ulong)shipId),
                new List<CrewNo> { new CrewNo(FacilityTypeCrewNo) },
                _ => onSuccessCalled = true,
                _ => onErrorCalled = true);

            if (onSuccessCalled)
            {
                throw new Exception(
                    "AssignCrewAsync succeeded for Facility-type crew on ship (should reject)");
            }
            if (!onErrorCalled)
            {
                throw new Exception(
                    "AssignCrewAsync neither succeeded nor errored (no callback invoked)");
            }
        }

        // Test 9 — Fleet reject duplicate crew: the same crew_no appearing twice in the list
        // must invoke onError before any DB write (mirrors the go server's duplicate-check).
        private static async UniTask TestFleetRejectDuplicateCrew()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            (LocalBackendImpl backend, long userId) = await CreateNewSaveAsync();
            await SeedCrewAsync(userId, ShipTypeCrewNo);
            long shipId = await GetFirstShipIdAsync(userId);

            Graph graph = await BuildGraphAsync(backend);
            await graph.FacilityBackend.LoadAndPublishAsync();
            await graph.FleetBackend.LoadAndPublishAsync();

            bool onSuccessCalled = false;
            bool onErrorCalled = false;
            // Pass the same crew_no twice — must be rejected as a duplicate.
            await graph.FleetBackend.AssignCrewAsync(
                new ShipId((ulong)shipId),
                new List<CrewNo>
                {
                    new CrewNo(ShipTypeCrewNo),
                    new CrewNo(ShipTypeCrewNo),
                },
                _ => onSuccessCalled = true,
                _ => onErrorCalled = true);

            if (onSuccessCalled)
            {
                throw new Exception(
                    "AssignCrewAsync succeeded with duplicate crew_no (should reject)");
            }
            if (!onErrorCalled)
            {
                throw new Exception(
                    "AssignCrewAsync neither succeeded nor errored for duplicate crew_no");
            }
        }

        // Test 10 — Persistence after reload: assign crew No=1 to the default ship, then
        // build a fresh backend graph, call LoadAndPublishAsync, and verify the captured
        // FleetStatus still shows the crew in the ship's AssignedCrewNos. This confirms the
        // assignment was committed to the encrypted DB and survives a full reload.
        private static async UniTask TestPersistenceAfterReload()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            (LocalBackendImpl backend, long userId) = await CreateNewSaveAsync();
            await SeedCrewAsync(userId, ShipTypeCrewNo);
            long shipId = await GetFirstShipIdAsync(userId);

            // Assign using the first graph.
            Graph graph1 = await BuildGraphAsync(backend);
            await graph1.FacilityBackend.LoadAndPublishAsync();
            await graph1.FleetBackend.LoadAndPublishAsync();

            string assignError = null;
            await graph1.FleetBackend.AssignCrewAsync(
                new ShipId((ulong)shipId),
                new List<CrewNo> { new CrewNo(ShipTypeCrewNo) },
                _ => { },
                e => assignError = e?.GetType().Name ?? "error");
            if (assignError != null)
            {
                throw new Exception($"Initial assign failed: errorCode={assignError}");
            }

            // Drain the pool before opening a fresh graph over the same backend.
            await LocalBackendTestSupport.DrainAndResetPoolAsync();

            // Build a second fresh graph — simulates LocalPostLoginGameStateLoader at login
            // (new model instances, full LoadAndPublishAsync). The backend's active-save
            // context is still set from the same CreateNewSaveAsync call above.
            var bus2 = new NetworkEventBus();
            FleetStatus captured = null;
            Action<FleetStatus> handler = s => captured = s;
            bus2.Subscribe(handler);
            try
            {
                var cms = new CmsProvider();
                var crewDb2 = new LocalCrewDatabase(backend);
                var crewModel2 = new LocalCrewModel();
                var facilityModel2 = new LocalFacilityModel();
                var fleetModel2 = new LocalFleetModel();
                var rebuilder2 = new LocalAssignmentRebuilder(
                    backend, crewDb2, crewModel2, facilityModel2, fleetModel2, cms);
                var fleetBackend2 = new LocalFleetBackend(
                    backend, new LocalFleetDatabase(backend), bus2,
                    FleetTestTilemapSupport.AllOceanProvider(), new GameClock(),
                    fleetModel2, new LocalTrackModel(),
                    crewModel2, crewDb2, rebuilder2, cms, new LocalFleetWorld(fleetModel2, cms, rebuilder2), new LocalShipyardModel(), new LocalItemModel());
                await fleetBackend2.LoadAndPublishAsync();
            }
            finally
            {
                bus2.Unsubscribe(handler);
            }

            if (captured == null)
            {
                throw new Exception("Reload: no FleetStatus published");
            }

            Ship reloadedShip = captured.Ships
                ?.FirstOrDefault(s => (ulong)s.Id == (ulong)shipId);
            if (reloadedShip == null)
            {
                throw new Exception(
                    $"Reload: FleetStatus.Ships has no entry for shipId={shipId}");
            }
            if (reloadedShip.AssignedCrewNos == null || reloadedShip.AssignedCrewNos.Count == 0)
            {
                throw new Exception(
                    "Reload: ship AssignedCrewNos is empty after reload " +
                    "(crew assignment must persist to the encrypted DB)");
            }
            if ((int)reloadedShip.AssignedCrewNos[0] != ShipTypeCrewNo)
            {
                throw new Exception(
                    $"Reload: AssignedCrewNos[0]={(int)reloadedShip.AssignedCrewNos[0]}, " +
                    $"want {ShipTypeCrewNo}");
            }
        }

        // --- Helpers ---

        // Holds the shared backend graph for one test. Both facilityBackend and fleetBackend
        // share the SAME crewModel / facilityModel / fleetModel instances, exactly as the DI
        // container wires them in production. Using separate instances causes every assignment
        // to reject InvalidState (the stale-model guard).
        private sealed class Graph
        {
            public LocalFacilityBackend FacilityBackend { get; }
            public LocalFleetBackend FleetBackend { get; }

            public Graph(LocalFacilityBackend facilityBackend, LocalFleetBackend fleetBackend)
            {
                FacilityBackend = facilityBackend;
                FleetBackend = fleetBackend;
            }
        }

        // Builds the shared backend graph with the correct SHARED model instances.
        // Mirrors the wiring in RunLocalStorageTests.LoadModels, extended for fleet.
        private static async UniTask<Graph> BuildGraphAsync(LocalBackendImpl backend)
        {
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            var bus = new NetworkEventBus();
            var cms = new CmsProvider();
            var itemDb = new LocalItemDatabase(backend);
            var itemModel = new LocalItemModel();
            List<ItemRow> itemRows = await itemDb.GetActiveSaveItemRowsAsync();
            itemModel.LoadFrom(itemRows, backend.ActiveSaveId.GetValueOrDefault());

            // SHARED model instances — the SAME objects must be in both backends and the rebuilder.
            var crewDb = new LocalCrewDatabase(backend);
            var crewModel = new LocalCrewModel();
            var facilityModel = new LocalFacilityModel();
            var fleetModel = new LocalFleetModel();
            var rebuilder = new LocalAssignmentRebuilder(
                backend, crewDb, crewModel, facilityModel, fleetModel, cms);

            var trackModel = new LocalTrackModel();
            var trackDb = new LocalTrackDatabase(backend, itemDb);
            var track = new LocalTrackBackend(backend, bus,
                trackDb, cms,
                trackModel, itemModel, facilityModel, new LocalItemWorld(itemModel, cms),
                new LocalTrackWorld(backend, trackDb, cms, trackModel, itemModel, facilityModel, fleetModel, crewModel, new LocalUserModel()));
            var facilityFleetDb = new LocalFleetDatabase(backend);
            var facilityBackend = new LocalFacilityBackend(
                backend, new LocalFacilityDatabase(backend, itemDb, crewDb, facilityFleetDb), bus, cms,
                itemModel, facilityModel, track,
                crewModel, crewDb, rebuilder, fleetModel, facilityFleetDb, new LocalItemWorld(itemModel, cms), new LocalFleetWorld(fleetModel, cms, rebuilder), new LocalFacilityWorld(rebuilder));
            var fleetBackend = new LocalFleetBackend(
                backend, new LocalFleetDatabase(backend), bus,
                FleetTestTilemapSupport.AllOceanProvider(), new GameClock(),
                fleetModel, new LocalTrackModel(),
                crewModel, crewDb, rebuilder, cms, new LocalFleetWorld(fleetModel, cms, rebuilder), new LocalShipyardModel(), new LocalItemModel());

            return new Graph(facilityBackend, fleetBackend);
        }

        // Creates a brand-new save and returns the backend + userId.
        private static async UniTask<(LocalBackendImpl backend, long userId)> CreateNewSaveAsync()
        {
            var backend = new LocalBackendImpl();
            var saveBackend = new LocalSaveBackend(
                backend, new GameClock(), new CmsProvider(), NewSaveDb(backend));
            NewSaveResult result = await saveBackend.CreateNewSaveAsync(
                TestSteamId, CancellationToken.None);
            if (!result.IsSuccess)
            {
                throw new Exception($"CreateNewSaveAsync failed (Error={result.Error})");
            }
            return (backend, result.SaveId.Value.Value);
        }

        // Raw-inserts a facility row into the facilities table. The post-Migration-#6 schema
        // has no assigned_crew_no or level column — the exact columns are:
        //   user_id, facility_id, facility_no, state, pos_x, pos_y, direction,
        //   production_no, produced_count, producing_start_unix_sec, opt
        // State=1 means Placed; all other fields default to 0 / '{}'. Returns the minted
        // facility_id.
        private static async UniTask<long> SeedFacilityAsync(long userId)
        {
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                long nextId = raw.ExecuteScalar<long>(
                    "SELECT COALESCE(MAX(facility_id), 0) + 1 FROM facilities WHERE user_id = ?",
                    userId);
                raw.Execute(
                    "INSERT INTO facilities " +
                    "(user_id, facility_id, facility_no, state, pos_x, pos_y) " +
                    "VALUES (?, ?, 1, 1, 0, 0)",
                    userId, nextId);
                return nextId;
            }
        }

        // Raw-inserts a PRODUCING placed facility (state=Placed, production_no + a non-zero
        // producing_start_unix_sec set) so the auto-move test can assert production STOPS on the
        // facility a crew is pulled off of. Returns the minted facility_id.
        private static async UniTask<long> SeedProducingFacilityAsync(
            long userId, int productionNo, long producingStartUnixSec)
        {
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                long nextId = raw.ExecuteScalar<long>(
                    "SELECT COALESCE(MAX(facility_id), 0) + 1 FROM facilities WHERE user_id = ?",
                    userId);
                raw.Execute(
                    "INSERT INTO facilities " +
                    "(user_id, facility_id, facility_no, state, pos_x, pos_y, " +
                    "production_no, producing_start_unix_sec) " +
                    "VALUES (?, ?, 1, 1, 0, 0, ?, ?)",
                    userId, nextId, productionNo, producingStartUnixSec);
                return nextId;
            }
        }

        // Upserts a crew row for the given crew_no with assigned_id=0 and ship_cabin_idx=0
        // (unassigned). INSERT OR REPLACE is safe to re-call within the same test.
        private static async UniTask SeedCrewAsync(long userId, int crewNo)
        {
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                raw.Execute(
                    "INSERT OR REPLACE INTO crews " +
                    "(user_id, crew_no, assigned_id, ship_cabin_idx) " +
                    "VALUES (?, ?, 0, 0)",
                    userId, crewNo);
            }
        }

        // Upserts a crew row already assigned to a facility (assigned_id=facilityId,
        // ship_cabin_idx=0). Used to put a crew "on" a producing facility before the move.
        private static async UniTask SeedCrewAssignedToFacilityAsync(
            long userId, int crewNo, long facilityId)
        {
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                raw.Execute(
                    "INSERT OR REPLACE INTO crews " +
                    "(user_id, crew_no, assigned_id, ship_cabin_idx) " +
                    "VALUES (?, ?, ?, 0)",
                    userId, crewNo, facilityId);
            }
        }

        // Raw-inserts an extra ship row for pull-from-other-ship tests.
        // Returns the minted ship_id (MAX+1 among the user's ships).
        private static async UniTask<long> SeedShipAsync(long userId, int shipNo, int fleetIdx)
        {
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                long nextId = raw.ExecuteScalar<long>(
                    "SELECT COALESCE(MAX(ship_id), 0) + 1 FROM ships WHERE user_id = ?",
                    userId);
                raw.Execute(
                    "INSERT INTO ships (user_id, ship_id, ship_no, fleet_idx) " +
                    "VALUES (?, ?, ?, ?)",
                    userId, nextId, shipNo, fleetIdx);
                return nextId;
            }
        }

        // Returns the ship_id of the first ship row for this user (seeded by CreateNew
        // from the single CmsDefaultShipTable row). Throws if no ship row exists.
        private static async UniTask<long> GetFirstShipIdAsync(long userId)
        {
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                long shipId = raw.ExecuteScalar<long>(
                    "SELECT ship_id FROM ships WHERE user_id = ? ORDER BY ship_id LIMIT 1",
                    userId);
                if (shipId == 0)
                {
                    throw new Exception(
                        $"No ships row found for userId={userId}; " +
                        "CreateNewSaveAsync must have seeded at least one default ship");
                }
                return shipId;
            }
        }

        // Row POCO for raw crew-assignment reads in the happy-path cabin-index check.
        // sqlite-net maps columns onto settable properties by [Column] attribute.
        private sealed class CrewAssignRow
        {
            [SQLite.Column("assigned_id")]
            public long AssignedId { get; set; }

            [SQLite.Column("ship_cabin_idx")]
            public int ShipCabinIdx { get; set; }
        }

        // Opens a raw (synchronous) connection to the test DB.
        // Caller MUST call DrainAndResetPoolAsync() first.
        private static SQLite.SQLiteConnection OpenRaw()
        {
            // Backend default (editor) mode is plaintext (see LocalBackend.encrypt), so white-box inspection opens the same unencrypted .editor.db with no key.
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

        // Builds the full LocalSaveDatabase graph needed by LocalSaveBackend.CreateNewSaveAsync.
        // Mirrors the pattern in RunLocalShipLoadTests.NewSaveDb.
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
