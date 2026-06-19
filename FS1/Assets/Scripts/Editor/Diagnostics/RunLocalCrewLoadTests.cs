#if FS1_INCLUDE_LOCALBACKEND
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Backend.Local;
using FS1.Network;
using FS1.Backend;
using FS1.Network.Core;
using FS1.Network.L2C;
using UnityEditor;
using UnityEngine;
// `LocalBackend` is both a namespace (FS1.Backend.Local) and a type
// (FS1.Backend.Local.LocalBackend); inside this file the unqualified name binds to
// the namespace, so alias the type to use it unambiguously.
using LocalBackendImpl = FS1.Backend.Local.LocalBackend;
using FS1.Backend.Dto;

namespace FS1.Editor.Diagnostics
{
    // Crew offline load — verifies the crews table create and the load path that
    // LocalCrewBackend publishes as a CrewStatus event. Mirrors RunLocalItemLoadTests.
    //
    // Subject under test: LocalBackend.EnsureSchemaAsync (crews table) and
    // LocalCrewBackend.LoadAndPublishAsync (rows -> model -> CrewStatus publish).
    // These tests construct a REAL LocalBackend keyed to a DEDICATED test SteamID
    // (distinct from every other runner's id) so they never touch a real player's DB
    // or collide with the item runner's files.
    //
    // White-box note (assembly boundary): LocalBackend.Db is `internal` to
    // Assembly-CSharp with no [InternalsVisibleTo] for this editor assembly, so raw
    // row writes/reads go through our OWN keyed raw SQLite.SQLiteConnection (OpenRaw,
    // mirroring RunLocalItemLoadTests). The load path is verified at its real seam —
    // the published CrewStatus event — by running the actual backend.
    //
    // The crew LOAD path never touches CMS (the model builds the Crew DTO from row values
    // only), so Test 2 seeds its own rows via OpenRaw to exercise the load in isolation.
    // The New-Game SEED path DOES grant crews, though: lobbyd routes crew-type default
    // items into the crews table, and LocalSaveBackend.SeedDefaultCrews mirrors it — so the
    // seed test (TestNewGameSeedsDefaultCrews) calls CmsManager.Initialize() and asserts the
    // crews the current CMS default-item table maps to (crew-type items -> CrewNoRows[0].No).
    //
    // Connection ordering (the one thing no item test does): Test 2 does a raw WRITE
    // and then an async LOAD in the same test. DrainAndResetPoolAsync() MUST run before
    // OpenRaw() (a bare reset mid-write crashes the editor); the SAME backend object is
    // reused for the load — ActiveSaveId survives in memory and backend.Db re-opens
    // lazily after the reset.
    //
    // 실행: 유니티 메뉴 "FS1/Test/Run LocalCrewLoad Tests" 또는
    //   unity-cli exec "FS1.Editor.Diagnostics.RunLocalCrewLoadTests.RunAllTests();"
    public static class RunLocalCrewLoadTests
    {
        // Distinct from RunLocalItemLoadTests' TestSteamId so the two runners never
        // share a DB file (each id maps to its own LocalBackend_{id}.db).
        private const ulong TestSteamId = 2345678901234567UL;
        private const string ResultKey = "FS1.Test.RunLocalCrewLoadTests.Result";

        [MenuItem("FS1/Test/Run LocalCrewLoad Tests")]
        public static void RunAllTests()
        {
            RunAllTestsAsync().Forget();
        }

        private static async UniTaskVoid RunAllTestsAsync()
        {
            Debug.Log("=== LocalCrewLoad 테스트 시작 ===");
            int passed = 0;
            int failed = 0;

            // The New-Game seed test needs CMS (crew_no resolves from CmsItemRow.CrewNoRows);
            // initialize once up front (editor sync path). The other two tests do not touch
            // CMS but Initialize is idempotent.
            CmsManager.Initialize();

            PlayerPrefs.DeleteKey(ResultKey);
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            await Run("Schema: CreateNew 후 crews 테이블 존재",
                TestCrewsTableCreated, v => passed += v, e => failed += e);

            await Run("Load: backend 가 crew 행을 CrewStatus 로 매핑 + No 일치",
                TestLoadMapsToCrewStatus, v => passed += v, e => failed += e);

            await Run("Seed: New Game 이 crew-type 기본 아이템을 crews 로 시드 + 발행",
                TestNewGameSeedsDefaultCrews, v => passed += v, e => failed += e);

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            string summary = $"=== LocalCrewLoad 테스트 완료: {passed} passed, {failed} failed ===";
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

        // Test 1 — the crews table exists after a CreateNewSaveAsync (which runs
        // EnsureSchemaAsync on open). Raw inspection via our own keyed connection.
        private static async UniTask TestCrewsTableCreated()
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
                    "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='crews'");
                if (tableCount != 1)
                {
                    throw new Exception($"crews table not found (count={tableCount})");
                }
            }
        }

        // Test 2 — the load path maps crew rows to a CrewStatus and publishes it on the
        // bus. Seeds 2 EXTRA crew rows via OpenRaw for the active save (on top of whatever
        // crews the New Game already seeded), then runs the real LocalCrewBackend and asserts
        // the published Crews set is exactly {default-seeded crews} ∪ {the 2 extras}.
        //
        // The 2 extra crew_nos are deliberately HIGH (1001/1002) so they can never collide
        // with a real CMS crew_no (1/2) — the load loading both the seeded defaults AND the
        // extras is the point. The expected default set is computed from CMS (the same
        // crew-type-default-item mapping SeedDefaultCrews uses) so this stays correct as the
        // default data changes. The SELECT has no ORDER BY, so assert the No SET, never
        // Crews[0].No. The live schema has no save_version column (Migration #2), so the
        // raw INSERT names only (user_id, crew_no).
        private static async UniTask TestLoadMapsToCrewStatus()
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

            // The crews the New Game already seeded (crew-type default items -> crews),
            // computed from CMS exactly as SeedDefaultCrews does — these load alongside the
            // extras below.
            var expectedNos = ExpectedDefaultCrewNos();

            // The two EXTRA crew_nos we seed and then expect back in addition to the defaults.
            // High enough to never collide with a real CMS crew_no.
            const int crewNoA = 1001;
            const int crewNoB = 1002;
            expectedNos.Add(crewNoA);
            expectedNos.Add(crewNoB);

            // Raw-seed the extra crew rows. DrainAndResetPoolAsync() FIRST: the just-completed
            // CreateNew ran fire-and-forget writes (schema + .bak refresh) on the shared
            // async pool, and a bare OpenRaw/reset mid-write crashes the editor.
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                raw.Execute(
                    "INSERT INTO crews (user_id, crew_no) VALUES (?, ?)",
                    userId, crewNoA);
                raw.Execute(
                    "INSERT INTO crews (user_id, crew_no) VALUES (?, ?)",
                    userId, crewNoB);
            }

            // Run the real backend (reusing the SAME backend — ActiveSaveId survives the
            // reset and backend.Db re-opens lazily) and capture the published CrewStatus.
            var eventBus = new NetworkEventBus();
            CrewStatus captured = null;
            Action<CrewStatus> handler = s => captured = s;
            eventBus.Subscribe(handler);
            try
            {
                var crewBackend = new LocalCrewBackend(backend, eventBus, new LocalCrewDatabase(backend), new LocalCrewModel());
                await crewBackend.LoadAndPublishAsync();
            }
            finally
            {
                eventBus.Unsubscribe(handler);
            }

            if (captured == null)
            {
                throw new Exception("backend did not publish a CrewStatus");
            }
            if (captured.Crews == null)
            {
                throw new Exception("CrewStatus.Crews is null (must be a non-null list)");
            }

            // Assert the No SET equals defaults ∪ {extras} (no ORDER BY → order unspecified).
            var publishedNos = captured.Crews.Select(c => (int)c.No).ToHashSet();
            if (!publishedNos.SetEquals(expectedNos))
            {
                throw new Exception(
                    $"published crew No set {{{string.Join(",", publishedNos)}}} != expected " +
                    $"{{{string.Join(",", expectedNos)}}} (default-seeded crews + 2 extras)");
            }
        }

        // Computes the crew_no set a New Game seeds, directly from CMS — the mirror of
        // LocalSaveBackend.SeedDefaultCrews (each crew-type default item -> CrewNoRows[0].No).
        // Shared by Test 2 (which loads these alongside its extras) and Test 3 (which asserts
        // exactly these). Requires CMS initialized (RunAllTestsAsync does so up front).
        private static HashSet<int> ExpectedDefaultCrewNos()
        {
            var nos = new HashSet<int>();
            foreach (CmsDefaultItemRow d in CmsManager.GetAllDefaultItemRows())
            {
                CmsItemRow ir = d.ItemNoRow;
                if (ir == null || !ItemTypeEx.IsCrewType(ir.ItemType))
                {
                    continue;
                }
                if (ir.CrewNoRows != null && ir.CrewNoRows.Count > 0)
                {
                    nos.Add(ir.CrewNoRows[0].No);
                }
            }
            return nos;
        }

        // Test 3 — a New Game seeds the crews lobbyd grants as a side effect of
        // giveDefaultItems (crew-type default items routed to the crews table). The expected
        // crew_no set is computed FROM CMS (the same mapping LocalSaveBackend.SeedDefaultCrews
        // uses: each crew-type default item -> CmsItemRow.CrewNoRows[0].No) so the assertion
        // tracks the real data instead of hardcoding 1/2. Asserts (a) the crews table holds
        // exactly that set after CreateNewSaveAsync, and (b) LocalCrewBackend.LoadAndPublishAsync
        // publishes the same set — proving the seed reaches the Store via CrewStatus.
        //
        // If the CMS default-item table currently maps to NO crew-type items, the expected set
        // is empty; the test then asserts the crews table is empty and a CrewStatus with zero
        // crews is published (the seed is correctly a no-op for that data). For the current CMS
        // data the default items 5000/5001 are crew-type and map to crew_no 1/2.
        private static async UniTask TestNewGameSeedsDefaultCrews()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            // The expected crew_no set the seed must produce, computed from CMS — the mirror
            // of SeedDefaultCrews (crew-type default item -> CrewNoRows[0].No).
            HashSet<int> expectedCrewNos = ExpectedDefaultCrewNos();

            var backend = new LocalBackendImpl();
            var clock = new GameClock();
            var saveBackend = new LocalSaveBackend(backend, clock, new CmsProvider(), NewSaveDb(backend));

            NewSaveResult result = await saveBackend.CreateNewSaveAsync(TestSteamId, CancellationToken.None);
            if (!result.IsSuccess)
            {
                throw new Exception($"CreateNew IsSuccess=false, Error={result.Error}");
            }
            long userId = result.SaveId.Value.Value;

            // (a) Assert the crews table holds exactly the expected crew_no set. Drain first:
            // CreateNew ran fire-and-forget writes on the shared async pool.
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            var seededNos = new HashSet<int>();
            using (var raw = OpenRaw())
            {
                List<CrewNoRow> rows = raw.Query<CrewNoRow>(
                    "SELECT crew_no FROM crews WHERE user_id = ?", userId);
                foreach (CrewNoRow r in rows)
                {
                    seededNos.Add(r.CrewNo);
                }
            }
            if (!seededNos.SetEquals(expectedCrewNos))
            {
                throw new Exception(
                    $"seeded crews {{{string.Join(",", seededNos)}}} != expected " +
                    $"{{{string.Join(",", expectedCrewNos)}}} (crew-type default-item routing)");
            }

            // (b) The seeded crews must reach the Store via a published CrewStatus. Drain
            // again (the raw handle just closed) before the async backend re-opens lazily.
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            var eventBus = new NetworkEventBus();
            CrewStatus captured = null;
            Action<CrewStatus> handler = s => captured = s;
            eventBus.Subscribe(handler);
            try
            {
                var crewBackend = new LocalCrewBackend(backend, eventBus, new LocalCrewDatabase(backend), new LocalCrewModel());
                await crewBackend.LoadAndPublishAsync();
            }
            finally
            {
                eventBus.Unsubscribe(handler);
            }

            if (captured == null || captured.Crews == null)
            {
                throw new Exception("backend did not publish a (non-null) CrewStatus after New Game");
            }
            var publishedNos = captured.Crews.Select(c => (int)c.No).ToHashSet();
            if (!publishedNos.SetEquals(expectedCrewNos))
            {
                throw new Exception(
                    $"published crews {{{string.Join(",", publishedNos)}}} != expected " +
                    $"{{{string.Join(",", expectedCrewNos)}}} after New Game seed");
            }
        }

        // --- Helpers ---

        // Row POCO for the raw `SELECT crew_no FROM crews` read in the seed test. sqlite-net
        // maps the column onto this settable property (the production CrewRow lives in
        // Assembly-CSharp and is not reachable from this editor assembly).
        private sealed class CrewNoRow
        {
            [SQLite.Column("crew_no")]
            public int CrewNo { get; set; }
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
                new LocalMailDatabase(backend, new LocalItemDatabase(backend)),
                crewDb);
        }

    }
}
#endif
