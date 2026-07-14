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
using FS1.Backend;
using FS1.Network.Core;
using FS1.Network.L2C;
using FS1.Models;
using UnityEditor;
using UnityEngine;
// `LocalBackend` is both a namespace (FS1.Backend.Local) and a type
// (FS1.Backend.Local.LocalBackend); inside this file the unqualified name binds to
// the namespace, so alias the type to use it unambiguously.
using LocalBackendImpl = FS1.Backend.Local.LocalBackend;
using FS1.Backend.Dto;

namespace FS1.Editor.Diagnostics
{
    // Fleet localbackend load — verifies the fleets table create and the load path that
    // LocalFleetBackend publishes as a FleetStatus event. Mirrors RunLocalCrewLoadTests.
    //
    // Subject under test: LocalBackend.EnsureSchemaAsync (fleets table) and
    // LocalFleetBackend.LoadAndPublishAsync (rows -> model -> FleetStatus publish).
    // These tests construct a REAL LocalBackend keyed to a DEDICATED test SteamID
    // (distinct from every other runner's id) so they never touch a real player's DB
    // or collide with the item/crew runners' files.
    //
    // White-box note (assembly boundary): LocalBackend.Db is `internal` to
    // Assembly-CSharp with no [InternalsVisibleTo] for this editor assembly, so raw
    // row writes/reads go through our OWN keyed raw SQLite.SQLiteConnection (OpenRaw,
    // mirroring RunLocalCrewLoadTests). The load path is verified at its real seam —
    // the published FleetStatus event — by running the actual backend.
    //
    // No CMS init: the fleet load path never touches CMS (Speed comes from the client
    // constant FleetStore.OceanFleetSpeedDefault, ETA/WaypointCount are 0 because localbackend
    // fleets are stationary), so Test 2 seeds its own row via OpenRaw to exercise the load.
    //
    // The Secure* round-trip IS the point of Test 2: the seeded plain pos/target values
    // are wrapped (SecureInt) on load into the model and unwrapped back to plain ints in
    // the published DTO, so asserting the published PosX/PosY/TargetPosX/TargetPosY equal
    // the seeded values confirms the wrap/unwrap is lossless. The seeded row has
    // move_start_unix_sec = NULL (a stationary at-rest fleet), so asserting the published
    // MoveStartUnixSec == 0 proves the model's `?? 0L` null handling.
    //
    // Connection ordering (mirrors the crew runner): Test 2 does a raw WRITE and then an
    // async LOAD in the same test. DrainAndResetPoolAsync() MUST run before OpenRaw() (a
    // bare reset mid-write crashes the editor); the SAME backend object is reused for the
    // load — ActiveSaveId survives in memory and backend.Db re-opens lazily after the reset.
    //
    // 실행: 유니티 메뉴 "FS1/Test/Run LocalFleetLoad Tests" 또는
    //   unity-cli exec "FS1.Editor.Diagnostics.RunLocalFleetLoadTests.RunAllTests();"
    public static class RunLocalFleetLoadTests
    {
        // Distinct from RunLocalItemLoadTests' and RunLocalCrewLoadTests' TestSteamId so
        // the three runners never share a DB file (each id maps to its own
        // LocalBackend_{id}.db).
        private const ulong TestSteamId = 3456789012345678UL;
        private const string ResultKey = "FS1.Test.RunLocalFleetLoadTests.Result";

        [MenuItem("FS1/Test/Run LocalFleetLoad Tests")]
        public static void RunAllTests()
        {
            RunAllTestsAsync().Forget();
        }

        private static async UniTaskVoid RunAllTestsAsync()
        {
            Debug.Log("=== LocalFleetLoad 테스트 시작 ===");
            int passed = 0;
            int failed = 0;

            // The New-Game seed test needs CMS initialized (CreateNewSaveAsync only seeds when
            // CmsManager.IsInitialized; the default-fleet rows come from CMS). Initialize once
            // up front (editor sync path). The load tests do not touch CMS; Initialize is
            // idempotent.
            CmsManager.Initialize();

            PlayerPrefs.DeleteKey(ResultKey);
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            await Run("Schema: CreateNew 후 fleets 테이블 존재",
                TestFleetsTableCreated, v => passed += v, e => failed += e);

            await Run("Load: backend 가 정지 fleet 행을 FleetStatus 로 매핑",
                TestLoadMapsToFleetStatus, v => passed += v, e => failed += e);

            await Run("Seed: New Game 이 기본 fleet 을 시드 + FleetStatus 로 발행",
                TestNewGameSeedsDefaultFleets, v => passed += v, e => failed += e);

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            string summary = $"=== LocalFleetLoad 테스트 완료: {passed} passed, {failed} failed ===";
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

        // Test 1 — the fleets table exists after a CreateNewSaveAsync (which runs
        // EnsureSchemaAsync on open). Raw inspection via our own keyed connection.
        private static async UniTask TestFleetsTableCreated()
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

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                int tableCount = raw.ExecuteScalar<int>(
                    "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='fleets'");
                if (tableCount != 1)
                {
                    throw new Exception($"fleets table not found (count={tableCount})");
                }
            }
        }

        // Test 2 — the load path maps a fleet row to a FleetStatus and publishes it on the
        // bus. Seeds ONE EXTRA stationary fleet row via OpenRaw (fleet_idx=99, pos == target
        // == (10, 20), move_start_unix_sec = NULL) on top of whatever the New Game already seeded,
        // runs the real LocalFleetBackend, and asserts that EXTRA fleet (located by its No)
        // has the seeded positions (proving the SecureInt round-trip), MoveStartUnixSec == 0
        // (proving the `?? 0L` NULL handling), EtaArrivalUnixSec == 0, WaypointCount == 0, and
        // Speed == the client fleet-speed constant. The total count is asserted as
        // (default-seeded fleets + 1).
        //
        // fleet_idx=99 is deliberately OUTSIDE the CMS default-fleet set (No=1), so the extra
        // row does not collide with the default the New Game seeds (a UNIQUE (user_id,
        // fleet_idx) violation otherwise). The live schema has no save_version column
        // (Migration #2), so the raw INSERT does not name it. move_start_unix_sec is the only
        // nullable column — passed `(object)null` to bind SQL NULL (cast so the final params
        // argument is a null element, not a null array), the exact at-rest path under test.
        private static async UniTask TestLoadMapsToFleetStatus()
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
            // CreateNew sets the active context, so the backend's load will SELECT this save.
            long userId = result.SaveId.Value.Value;

            // How many fleets the New Game already seeded (from CMS) — the load returns these
            // PLUS the extra one below.
            int defaultFleetCount = CmsManager.GetAllDefaultFleetRows().Count();

            // The EXTRA stationary fleet we seed and then expect back in the published
            // FleetStatus. fleet_idx=99 is outside the CMS default set so it cannot collide.
            const int fleetIdx = 99;
            const int posX = 10;
            const int posY = 20;

            // Raw-seed the extra fleet row. DrainAndResetPoolAsync() FIRST: the just-completed
            // CreateNew ran fire-and-forget writes (schema + .bak refresh) on the shared
            // async pool, and a bare OpenRaw/reset mid-write crashes the editor.
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                // pos == target and move_start_unix_sec = NULL → a stationary at-rest fleet.
                // `null` binds SQL NULL for the nullable move_start_unix_sec column.
                raw.Execute(
                    "INSERT INTO fleets (user_id, fleet_idx, pos_x, pos_y, target_pos_x, " +
                    "target_pos_y, move_start_unix_sec) VALUES (?, ?, ?, ?, ?, ?, ?)",
                    userId, fleetIdx, posX, posY, posX, posY, (object)null);
            }

            // Run the real backend (reusing the SAME backend — ActiveSaveId survives the
            // reset and backend.Db re-opens lazily) and capture the published FleetStatus.
            var eventBus = new NetworkEventBus();
            FleetStatus captured = null;
            Action<FleetStatus> handler = s => captured = s;
            eventBus.Subscribe(handler);
            try
            {
                // The load path resolves the tilemap ONLY when a fleet is mid-leg (the
                // wire-parity eta/waypoint derivation); every fleet staged here is
                // stationary, so the provider is never awaited — pass test fakes so
                // construction compiles and the load runs.
                var cms = new CmsProvider(); // satisfies the new assignCrew ctor deps
                var fleetModel = new LocalFleetModel();
                var crewDb = new LocalCrewDatabase(backend);
                var crewModel = new LocalCrewModel();
                var rebuilder = new LocalAssignmentRebuilder(backend, crewDb, crewModel, new LocalFacilityModel(), fleetModel, cms);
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
                throw new Exception("backend did not publish a FleetStatus");
            }
            if (captured.Fleets == null)
            {
                throw new Exception("FleetStatus.Fleets is null (must be a non-null list)");
            }
            if (captured.Fleets.Count != defaultFleetCount + 1)
            {
                throw new Exception(
                    $"FleetStatus.Fleets count={captured.Fleets.Count}, want {defaultFleetCount + 1} " +
                    "(default-seeded fleets + 1 extra)");
            }

            // Locate the EXTRA fleet (No == fleetIdx) among the published set; the remaining
            // fleets are the seeded defaults (asserted by the dedicated seed test).
            Fleet f = captured.Fleets.FirstOrDefault(x => (int)x.No == fleetIdx);
            if (f == null)
            {
                throw new Exception($"published FleetStatus is missing the extra fleet No={fleetIdx}");
            }

            // Positions: asserting through the plain DTO confirms the SecureInt wrap (on
            // load) + unwrap (in ToWireStatusDtos) round-trips the seeded values losslessly.
            if ((int)f.PosX != posX || (int)f.PosY != posY)
            {
                throw new Exception(
                    $"Fleet pos=({(int)f.PosX},{(int)f.PosY}), want ({posX},{posY})");
            }
            if ((int)f.TargetPosX != posX || (int)f.TargetPosY != posY)
            {
                throw new Exception(
                    $"Fleet target=({(int)f.TargetPosX},{(int)f.TargetPosY}), want ({posX},{posY})");
            }

            // MoveStartUnixSec: NULL row value -> model null -> `?? 0L` -> published 0.
            if ((long)f.MoveStartUnixSec != 0L)
            {
                throw new Exception($"Fleet.MoveStartUnixSec={(long)f.MoveStartUnixSec}, want 0 (NULL row)");
            }

            // Stationary-snapshot invariants: go toProtoFleet's stationary short-circuit
            // emits ETA and WaypointCount as 0, and the wire-parity load mirrors it.
            if ((long)f.EtaArrivalUnixSec != 0L)
            {
                throw new Exception($"Fleet.EtaArrivalUnixSec={(long)f.EtaArrivalUnixSec}, want 0");
            }
            if (f.WaypointCount != 0)
            {
                throw new Exception($"Fleet.WaypointCount={f.WaypointCount}, want 0");
            }

            // Speed: this EXTRA fleet (fleet_idx 99) carries NO member ships, and the derived
            // per-fleet speed is avg(member-ship Knot) × FleetSpeedPerKnot, which is 0 for an empty
            // fleet (the div-by-zero guard / "an empty fleet cannot move" invariant). 0f is exact,
            // so == is safe.
            if (f.Speed != 0f)
            {
                throw new Exception(
                    $"Fleet.Speed={f.Speed}, want 0 (empty fleet — no member ships)");
            }
        }

        // Test 3 — a New Game seeds the default fleets (LocalSaveBackend.SeedDefaultFleets,
        // mirroring lobbyd giveDefaultFleets). The expected fleet set is computed FROM CMS
        // (fleet_idx = CmsDefaultFleetRow.No, pos == target == CMS pos) so the assertion tracks
        // the real data. The current CMS data has exactly one default fleet (No=1 at
        // (415,417)), so this asserts >= 1 fleet. Asserts (a) the fleets table holds the
        // expected fleet_idx set after CreateNewSaveAsync with pos == target == CMS pos and
        // move_start_unix_sec NULL, and (b) LoadAndPublishAsync publishes the same fleets via
        // FleetStatus with MoveStartUnixSec == 0 (the NULL -> `?? 0L` path) — proving the seed
        // reaches the Store.
        private static async UniTask TestNewGameSeedsDefaultFleets()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            // Expected fleets straight from CMS — the mirror of SeedDefaultFleets.
            var expected = CmsManager.GetAllDefaultFleetRows()
                .ToDictionary(r => r.No, r => (PosX: r.PosX, PosY: r.PosY));
            if (expected.Count == 0)
            {
                throw new Exception(
                    "CMS default-fleet table is empty — the New-Game fleet seed assertion " +
                    "would pass vacuously; expected at least one default fleet");
            }

            var backend = new LocalBackendImpl();
            var clock = new GameClock();
            var saveBackend = new LocalSaveBackend(backend, clock, new CmsProvider(), NewSaveDb(backend));

            NewSaveResult result = await saveBackend.CreateNewSaveAsync(TestSteamId, CancellationToken.None);
            if (!result.IsSuccess)
            {
                throw new Exception($"CreateNew IsSuccess=false, Error={result.Error}");
            }
            long userId = result.SaveId.Value.Value;

            // (a) Raw-assert each expected fleet row: pos == target == CMS pos, move_start_unix_sec
            // NULL. Drain first (CreateNew's fire-and-forget writes must quiesce).
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                int seededCount = raw.ExecuteScalar<int>(
                    "SELECT COUNT(*) FROM fleets WHERE user_id = ?", userId);
                if (seededCount != expected.Count)
                {
                    throw new Exception(
                        $"seeded fleet count={seededCount}, want {expected.Count} (CMS default fleets)");
                }

                foreach (KeyValuePair<int, (int PosX, int PosY)> kv in expected)
                {
                    List<FleetSeedRow> rows = raw.Query<FleetSeedRow>(
                        "SELECT pos_x, pos_y, target_pos_x, target_pos_y, move_start_unix_sec " +
                        "FROM fleets WHERE user_id = ? AND fleet_idx = ?",
                        userId, kv.Key);
                    if (rows.Count != 1)
                    {
                        throw new Exception(
                            $"fleet_idx {kv.Key}: row count={rows.Count}, want 1");
                    }
                    FleetSeedRow r = rows[0];
                    if (r.PosX != kv.Value.PosX || r.PosY != kv.Value.PosY ||
                        r.TargetPosX != kv.Value.PosX || r.TargetPosY != kv.Value.PosY)
                    {
                        throw new Exception(
                            $"fleet_idx {kv.Key}: pos=({r.PosX},{r.PosY}) " +
                            $"target=({r.TargetPosX},{r.TargetPosY}), want pos==target==" +
                            $"({kv.Value.PosX},{kv.Value.PosY})");
                    }
                    if (r.MoveStartUnixSec.HasValue)
                    {
                        throw new Exception(
                            $"fleet_idx {kv.Key}: move_start_unix_sec={r.MoveStartUnixSec}, want NULL (at rest)");
                    }
                }
            }

            // (b) The seeded fleets must reach the Store via a published FleetStatus. Drain
            // again (the raw handle just closed) before the async backend re-opens lazily.
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            var eventBus = new NetworkEventBus();
            FleetStatus captured = null;
            Action<FleetStatus> handler = s => captured = s;
            eventBus.Subscribe(handler);
            try
            {
                var cms2 = new CmsProvider(); // satisfies the new assignCrew ctor deps
                var fleetModel2 = new LocalFleetModel();
                var crewDb2 = new LocalCrewDatabase(backend);
                var crewModel2 = new LocalCrewModel();
                var rebuilder2 = new LocalAssignmentRebuilder(backend, crewDb2, crewModel2, new LocalFacilityModel(), fleetModel2, cms2);
                var fleetBackend = new LocalFleetBackend(
                    backend, new LocalFleetDatabase(backend), eventBus,
                    FleetTestTilemapSupport.AllOceanProvider(), new GameClock(),
                    fleetModel2, new LocalTrackModel(), crewModel2, crewDb2, rebuilder2, cms2,
                    new LocalFleetWorld(fleetModel2, cms2, rebuilder2), new LocalShipyardModel(), new LocalItemModel());
                await fleetBackend.LoadAndPublishAsync();
            }
            finally
            {
                eventBus.Unsubscribe(handler);
            }

            if (captured == null || captured.Fleets == null)
            {
                throw new Exception("backend did not publish a (non-null) FleetStatus after New Game");
            }
            if (captured.Fleets.Count != expected.Count)
            {
                throw new Exception(
                    $"published fleet count={captured.Fleets.Count}, want {expected.Count}");
            }
            foreach (Fleet f in captured.Fleets)
            {
                if (!expected.TryGetValue((int)f.No, out (int PosX, int PosY) want))
                {
                    throw new Exception($"published unexpected fleet No={(int)f.No}");
                }
                if ((int)f.PosX != want.PosX || (int)f.PosY != want.PosY ||
                    (int)f.TargetPosX != want.PosX || (int)f.TargetPosY != want.PosY)
                {
                    throw new Exception(
                        $"published fleet No={(int)f.No} pos/target mismatch vs CMS ({want.PosX},{want.PosY})");
                }
                // Seeded move_start_unix_sec NULL -> model null -> `?? 0L` -> published 0.
                if ((long)f.MoveStartUnixSec != 0L)
                {
                    throw new Exception(
                        $"published fleet No={(int)f.No} MoveStartUnixSec={(long)f.MoveStartUnixSec}, want 0 (at rest)");
                }
            }
        }

        // --- Helpers ---

        // Row POCO for the raw fleet-seed read in Test 3. sqlite-net maps the columns onto
        // these settable properties (the production FleetRow lives in Assembly-CSharp and is
        // not reachable from this editor assembly). move_start_unix_sec is long? so a NULL row value
        // round-trips as null (the at-rest assertion).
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

        // Opens our OWN raw (synchronous) connection to the test DB for white-box row seeding/inspection;
        // the caller must DrainAndResetPoolAsync() first so the file is unlocked.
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

        // Constructs a real LocalSaveDatabase (the Save domain's DB half) over the test
        // LocalBackend, wired with the 5 domain DBs its New-Game seed composite needs — the
        // same nested graph VContainer builds in production. Routed through one helper so the
        // nested construction is not copy-pasted at every LocalSaveBackend test site.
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
