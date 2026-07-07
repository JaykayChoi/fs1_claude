#if FS1_INCLUDE_LOCALBACKEND
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Backend.Local;
using FS1.Backend.Local.World;
using FS1.Core.Ocean;
using FS1.Network;
using FS1.Network.Core;
using FS1.Network.L2C;
using FS1.Models;
using FS1.Backend;
using UnityEditor;
using UnityEngine;
// `LocalBackend` is both a namespace and a type; alias the type to use it unambiguously.
using LocalBackendImpl = FS1.Backend.Local.LocalBackend;
using FS1.Backend.Dto;

namespace FS1.Editor.Diagnostics
{
    // Ship localbackend load — verifies that:
    //   1. CreateNewSaveAsync seeds ship rows from CMS DefaultShip (mirrors lobbyd
    //      giveDefaultShips), and the ships table exists after a new save.
    //   2. LocalFleetBackend.LoadAndPublishAsync publishes FleetStatus.Ships containing
    //      one Ship entry per seeded ship row, each with the roster its DefaultShip row's
    //      assigned_crew_no specifies (0 = crew-less; non-zero = that crew at cabin 1,
    //      placed by AssignDefaultShipCrews — matching the go server's giveDefaultShips).
    //
    // The test steam id is distinct from every other runner (each maps to its own
    // LocalBackend_{id}.db file) to avoid cross-runner interference.
    //
    // White-box note: LocalBackend.Db is `internal` with no [InternalsVisibleTo], so
    // raw row inspection goes through our own keyed raw connection (the same pattern
    // as RunLocalFleetLoadTests).
    //
    // 실행: 유니티 메뉴 "FS1/Test/Run LocalShipLoad Tests" 또는
    //   unity-cli menu "FS1/Test/Run LocalShipLoad Tests"
    public static class RunLocalShipLoadTests
    {
        // Distinct from every other runner's TestSteamId to prevent file collisions.
        private const ulong TestSteamId = 6789012345678901UL;
        private const string ResultKey = "FS1.Test.RunLocalShipLoadTests.Result";

        [MenuItem("FS1/Test/Run LocalShipLoad Tests")]
        public static void RunAllTests()
        {
            RunAllTestsAsync().Forget();
        }

        private static async UniTaskVoid RunAllTestsAsync()
        {
            Debug.Log("=== LocalShipLoad 테스트 시작 ===");
            int passed = 0;
            int failed = 0;

            // CMS must be initialized for CreateNewSaveAsync to seed default ships.
            // Initialize is idempotent.
            CmsManager.Initialize();

            PlayerPrefs.DeleteKey(ResultKey);
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            await Run("Seed: CreateNew 가 CMS DefaultShip 행을 ships 테이블에 시드",
                TestNewGameSeedsDefaultShips, v => passed += v, e => failed += e);
            await Run("Load: LoadAndPublishAsync 가 FleetStatus.Ships 를 assigned_crew_no 대로 roster 발행",
                TestLoadPublishesShipsWithRosters, v => passed += v, e => failed += e);

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            string summary = $"=== LocalShipLoad 테스트 완료: {passed} passed, {failed} failed ===";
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

        // Test 1 — CreateNewSaveAsync seeds exactly the CMS DefaultShip rows into the
        // ships table (mirrors lobbyd giveDefaultShips). Verifies:
        //   (a) The ships table exists after a new save.
        //   (b) The row count equals the CMS DefaultShip row count (must be >= 1).
        //   (c) Each CMS row has a matching ships row with the expected ship_no and
        //       fleet_idx; ship_id is minted MAX+1 (starting at 1 for a fresh save).
        private static async UniTask TestNewGameSeedsDefaultShips()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            // Expected ships straight from CMS (the mirror of SeedDefaults).
            List<CmsDefaultShipRow> cmsRows = CmsManager.GetAllDefaultShipRows().ToList();
            if (cmsRows.Count == 0)
            {
                throw new Exception(
                    "CMS DefaultShipTable has no rows — the ship-seed assertion would " +
                    "pass vacuously; at least one default ship is required");
            }

            var backend = new LocalBackendImpl();
            var saveBackend = new LocalSaveBackend(
                backend, new GameClock(), new CmsProvider(), NewSaveDb(backend));

            NewSaveResult result = await saveBackend.CreateNewSaveAsync(
                TestSteamId, CancellationToken.None);
            if (!result.IsSuccess)
            {
                throw new Exception(
                    $"CreateNewSaveAsync failed (Error={result.Error})");
            }
            long userId = result.SaveId.Value.Value;

            // Drain the async pool before opening a raw connection (CreateNew's
            // fire-and-forget writes must quiesce first).
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                // (a) The ships table must exist (created by Migration #5).
                int tableCount = raw.ExecuteScalar<int>(
                    "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='ships'");
                if (tableCount != 1)
                {
                    throw new Exception($"ships table not found (count={tableCount})");
                }

                // (b) Row count matches CMS.
                int seededCount = raw.ExecuteScalar<int>(
                    "SELECT COUNT(*) FROM ships WHERE user_id = ?", userId);
                if (seededCount != cmsRows.Count)
                {
                    throw new Exception(
                        $"ships row count={seededCount}, want {cmsRows.Count} (CMS default ships)");
                }

                // (c) Each CMS row has a matching DB row with the correct ship_no + fleet_idx.
                // ship_id is minted starting at 1 for a fresh save (MAX+1 on an empty table).
                long expectedShipId = 1L;
                foreach (CmsDefaultShipRow d in cmsRows)
                {
                    List<ShipSeedRow> rows = raw.Query<ShipSeedRow>(
                        "SELECT ship_id, ship_no, fleet_idx FROM ships " +
                        "WHERE user_id = ? AND ship_id = ?",
                        userId, expectedShipId);
                    if (rows.Count != 1)
                    {
                        throw new Exception(
                            $"ship_id={expectedShipId}: row count={rows.Count}, want 1");
                    }
                    ShipSeedRow r = rows[0];
                    if (r.ShipNo != d.ShipNo)
                    {
                        throw new Exception(
                            $"ship_id={expectedShipId}: ship_no={r.ShipNo}, want {d.ShipNo}");
                    }
                    if (r.FleetIdx != d.FleetIdx)
                    {
                        throw new Exception(
                            $"ship_id={expectedShipId}: fleet_idx={r.FleetIdx}, want {d.FleetIdx}");
                    }
                    expectedShipId++;
                }
            }
        }

        // Test 2 — after CreateNew (which seeds ships from CMS + places each DefaultShip's
        // assigned_crew_no), LoadAndPublishAsync publishes a FleetStatus whose Ships list
        // contains one Ship per seeded ship row, each with the roster its DefaultShip row's
        // assigned_crew_no specifies. Verifies that ships ride the fleet status surface
        // correctly AND that the default crew placement is derived into the roster.
        private static async UniTask TestLoadPublishesShipsWithRosters()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            List<CmsDefaultShipRow> cmsRows = CmsManager.GetAllDefaultShipRows().ToList();
            if (cmsRows.Count == 0)
            {
                throw new Exception(
                    "CMS DefaultShipTable has no rows — assertion would pass vacuously");
            }

            var backend = new LocalBackendImpl();
            var saveBackend = new LocalSaveBackend(
                backend, new GameClock(), new CmsProvider(), NewSaveDb(backend));

            NewSaveResult result = await saveBackend.CreateNewSaveAsync(
                TestSteamId, CancellationToken.None);
            if (!result.IsSuccess)
            {
                throw new Exception(
                    $"CreateNewSaveAsync failed (Error={result.Error})");
            }

            // Drain before the fleet backend re-opens the connection lazily.
            await LocalBackendTestSupport.DrainAndResetPoolAsync();

            // Run the real fleet backend (reusing the same backend instance so the
            // active save context survives) and capture the published FleetStatus.
            var eventBus = new NetworkEventBus();
            FleetStatus captured = null;
            Action<FleetStatus> handler = s => captured = s;
            eventBus.Subscribe(handler);
            try
            {
                var cms = new CmsProvider();
                var fleetModel = new LocalFleetModel();
                var crewDb = new LocalCrewDatabase(backend);
                var crewModel = new LocalCrewModel();
                var rebuilder = new LocalAssignmentRebuilder(
                    backend, crewDb, crewModel, new LocalFacilityModel(), fleetModel, cms);
                var fleetBackend = new LocalFleetBackend(
                    backend, new LocalFleetDatabase(backend), eventBus,
                    FleetTestTilemapSupport.AllOceanProvider(), new GameClock(),
                    fleetModel, new LocalTrackModel(), crewModel, crewDb, rebuilder, cms,
                    new LocalFleetWorld(fleetModel, cms, rebuilder), new LocalShipyardModel(), new LocalItemModel());
                await fleetBackend.LoadAndPublishAsync();
            }
            finally
            {
                eventBus.Unsubscribe(handler);
            }

            if (captured == null)
            {
                throw new Exception("fleet backend did not publish a FleetStatus");
            }
            if (captured.Ships == null)
            {
                throw new Exception("FleetStatus.Ships is null (must be a non-null list)");
            }
            if (captured.Ships.Count != cmsRows.Count)
            {
                throw new Exception(
                    $"FleetStatus.Ships.Count={captured.Ships.Count}, " +
                    $"want {cmsRows.Count} (one per CMS default ship)");
            }

            // Each published ship's derived roster must match its DefaultShip row's
            // assigned_crew_no (0 = crew-less; non-zero = exactly that crew at cabin 1, placed by
            // AssignDefaultShipCrews). The ship is keyed to its CMS row by
            // (ship_no, fleet_idx, fleet_formation_idx) — mirrors go TestGiveDefaultShips.
            foreach (Ship ship in captured.Ships)
            {
                if (ship.AssignedCrewNos == null)
                {
                    throw new Exception(
                        $"Ship Id={(ulong)ship.Id} No={(int)ship.No}: " +
                        "AssignedCrewNos is null (must be a list)");
                }
                CmsDefaultShipRow d = null;
                foreach (CmsDefaultShipRow r in cmsRows)
                {
                    if (r.ShipNo == (int)ship.No && r.FleetIdx == ship.FleetIdx &&
                        r.FleetFormationIdx == ship.FleetFormationIdx)
                    {
                        d = r;
                        break;
                    }
                }
                if (d == null)
                {
                    throw new Exception(
                        $"Ship No={(int)ship.No} fleet_idx={ship.FleetIdx} " +
                        $"formation={ship.FleetFormationIdx} matches no DefaultShip row");
                }
                if (d.AssignedCrewNo == 0)
                {
                    if (ship.AssignedCrewNos.Count != 0)
                    {
                        throw new Exception(
                            $"Ship No={(int)ship.No}: no assigned_crew_no but roster count=" +
                            $"{ship.AssignedCrewNos.Count}");
                    }
                }
                else if (ship.AssignedCrewNos.Count != 1 ||
                    (int)ship.AssignedCrewNos[0] != d.AssignedCrewNo)
                {
                    throw new Exception(
                        $"Ship No={(int)ship.No}: roster must be [{d.AssignedCrewNo}] " +
                        $"(assigned_crew_no), got count={ship.AssignedCrewNos.Count}");
                }
            }
        }

        // --- Helpers ---

        // Row POCO for the raw ship-seed read in Test 1. sqlite-net maps columns onto
        // these settable properties (ShipRow lives in Assembly-CSharp, not reachable
        // from this editor assembly).
        private sealed class ShipSeedRow
        {
            [SQLite.Column("ship_id")]
            public long ShipId { get; set; }

            [SQLite.Column("ship_no")]
            public int ShipNo { get; set; }

            [SQLite.Column("fleet_idx")]
            public int FleetIdx { get; set; }
        }

        // Opens our own raw (synchronous) connection to the test DB — mirrors
        // the pattern in RunLocalFleetLoadTests. The caller must DrainAndResetPoolAsync()
        // first so the async pool has no live handles to the file.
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

        // Constructs a full LocalSaveDatabase over the test backend — the same nested
        // graph VContainer builds in production (mirrors RunLocalFleetLoadTests.NewSaveDb).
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
