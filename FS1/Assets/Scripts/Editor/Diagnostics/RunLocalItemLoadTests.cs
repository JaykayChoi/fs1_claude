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
    // Items offline load (iteration 1) — verifies the items table create, the New
    // Game starter-item seed (mirroring lobbyd giveDefaultItems), and the load path
    // that LocalPostLoginGameStateLoader publishes as an ItemStatus event.
    //
    // Subject under test: LocalBackend.EnsureSchemaAsync (items table),
    // LocalSaveBackend.CreateNewSaveAsync (seed), LocalPostLoginGameStateLoader
    // (load → publish). These tests construct a REAL LocalBackend keyed to a
    // dedicated TEST SteamID so they never touch a real player's DB.
    //
    // White-box note (assembly boundary): LocalBackend.Db is `internal` to
    // Assembly-CSharp with no [InternalsVisibleTo] for this editor assembly, so raw
    // row inspection goes through our OWN keyed raw SQLite.SQLiteConnection
    // (OpenRaw, mirroring RunLocalSaveBackendTests). The load path is verified at
    // its real seam — the published ItemStatus event — by running the actual loader,
    // never by touching the internal Db from here. ResetPool() is called before
    // every raw open and never while the async connection is live.
    //
    // CMS init is a HARD GATE (M2): GetAllDefaultItemRows returns ?? new List<>(),
    // so without CmsManager.Initialize() the seed inserts nothing and a naive
    // expected-vs-actual passes vacuously (empty == empty). The seed test calls
    // Initialize() first, asserts the default-item table is non-empty, and asserts a
    // known vault item (Gold/Money) is present (locks Risk #1 — vault inclusion).
    //
    // 실행: 유니티 메뉴 "FS1/Test/Run LocalItemLoad Tests" 또는
    //   unity-cli exec "FS1.Editor.Diagnostics.RunLocalItemLoadTests.RunAllTests();"
    public static class RunLocalItemLoadTests
    {
        private const ulong TestSteamId = 1234567890123456UL;
        private const string ResultKey = "FS1.Test.RunLocalItemLoadTests.Result";

        [MenuItem("FS1/Test/Run LocalItemLoad Tests")]
        public static void RunAllTests()
        {
            RunAllTestsAsync().Forget();
        }

        private static async UniTaskVoid RunAllTestsAsync()
        {
            Debug.Log("=== LocalItemLoad 테스트 시작 ===");
            int passed = 0;
            int failed = 0;

            PlayerPrefs.DeleteKey(ResultKey);
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            await Run("Schema: CreateNew 후 items 테이블 존재",
                TestItemsTableCreated, v => passed += v, e => failed += e);

            await Run("Seed: CreateNew 가 CMS default item 행을 생성 (vault 포함, stack 합산, unique 행수)",
                TestSeedProducesDefaultRows, v => passed += v, e => failed += e);

            await Run("Load: loader 가 seed 된 행을 ItemStatus 로 매핑 + DpTransformedItems 빈 리스트",
                TestLoadMapsToItemStatus, v => passed += v, e => failed += e);

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            string summary = $"=== LocalItemLoad 테스트 완료: {passed} passed, {failed} failed ===";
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

        // Test 1 — the items table exists after a CreateNewSaveAsync (which runs
        // EnsureSchemaAsync on open). Raw inspection via our own keyed connection.
        private static async UniTask TestItemsTableCreated()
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
                    "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='items'");
                if (tableCount != 1)
                {
                    throw new Exception($"items table not found (count={tableCount})");
                }
            }
        }

        // Test 2 — the New Game seed produces the expected default rows. M2 hard gate:
        // initialize CMS, fail loudly if the default-item table is empty, and assert a
        // known vault item (Money/Gold) IS present (Risk #1 — vault inclusion).
        private static async UniTask TestSeedProducesDefaultRows()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            // (a) CMS init BEFORE CreateNew so the seed has rows to insert.
            CmsManager.Initialize();

            // (b) Guard the vacuous-pass trap: a non-empty default-item table.
            List<CmsDefaultItemRow> defaults = CmsManager.GetAllDefaultItemRows().ToList();
            if (defaults.Count == 0)
            {
                throw new Exception(
                    "CmsManager.GetAllDefaultItemRows() is empty — CMS not initialized or " +
                    "default-item table has no rows; the seed assertion would pass vacuously");
            }

            // Filter to what the offline items table holds (exclude facility/crew).
            var seedable = defaults
                .Where(d => d.ItemNoRow != null && ItemTypeEx.BelongsInItemsTable(d.ItemNoRow.ItemType))
                .ToList();
            if (seedable.Count == 0)
            {
                throw new Exception(
                    "no default items resolve to the items table — cannot verify the seed");
            }

            // (c) Risk #1 — a known vault default item (Money/Exp) must be seedable.
            bool hasVaultDefault = seedable.Any(d => ItemTypeEx.IsVaultType(d.ItemNoRow.ItemType));
            if (!hasVaultDefault)
            {
                throw new Exception(
                    "no vault-type (Money/Exp) default item is seedable — vault inclusion " +
                    "(Risk #1) cannot be verified; a New Game would start with no gold");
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

            // Expected per-item_no shape, computed from CMS filtered by ItemTypeEx:
            //   stack item_no  → ONE row, amount = sum of default Amounts for that no.
            //   unique item_no → COUNT rows = sum of default Amounts for that no.
            var expectedStackAmountByNo = new Dictionary<int, long>();
            var expectedUniqueCountByNo = new Dictionary<int, long>();
            foreach (CmsDefaultItemRow d in seedable)
            {
                if (ItemTypeEx.IsUniqueType(d.ItemNoRow.ItemType))
                {
                    expectedUniqueCountByNo.TryGetValue(d.ItemNo, out long c);
                    expectedUniqueCountByNo[d.ItemNo] = c + d.Amount;
                }
                else
                {
                    expectedStackAmountByNo.TryGetValue(d.ItemNo, out long a);
                    expectedStackAmountByNo[d.ItemNo] = a + d.Amount;
                }
            }

            // (d) #2 unique-branch observability: report whether uniques were exercised.
            int uniqueDefaultCount = expectedUniqueCountByNo.Count;
            if (uniqueDefaultCount == 0)
            {
                Debug.Log(
                    "[RunLocalItemLoadTests] no unique-type default items — unique seed " +
                    "branch is data-untested by current CMS (Risk #5)");
            }

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                // Vault inclusion: at least one row for a vault item_no must exist.
                int vaultNo = seedable.First(d => ItemTypeEx.IsVaultType(d.ItemNoRow.ItemType)).ItemNo;
                int vaultRows = raw.ExecuteScalar<int>(
                    "SELECT COUNT(*) FROM items WHERE user_id = ? AND item_no = ?",
                    userId, vaultNo);
                if (vaultRows == 0)
                {
                    throw new Exception(
                        $"vault item_no {vaultNo} (Money/Exp) was not seeded — vault items " +
                        "missing from the items table (Risk #1)");
                }

                // Stack rows: exactly one row per item_no, amount == summed expectation.
                foreach (KeyValuePair<int, long> kv in expectedStackAmountByNo)
                {
                    int rowCount = raw.ExecuteScalar<int>(
                        "SELECT COUNT(*) FROM items WHERE user_id = ? AND item_no = ?",
                        userId, kv.Key);
                    if (rowCount != 1)
                    {
                        throw new Exception(
                            $"stack item_no {kv.Key}: row count={rowCount}, want 1 (one folded row)");
                    }
                    long amount = raw.ExecuteScalar<long>(
                        "SELECT amount FROM items WHERE user_id = ? AND item_no = ?",
                        userId, kv.Key);
                    if (amount != kv.Value)
                    {
                        throw new Exception(
                            $"stack item_no {kv.Key}: amount={amount}, want {kv.Value} (summed)");
                    }
                }

                // Unique rows: COUNT == summed Amount; every row amount==1, lv==0.
                foreach (KeyValuePair<int, long> kv in expectedUniqueCountByNo)
                {
                    int rowCount = raw.ExecuteScalar<int>(
                        "SELECT COUNT(*) FROM items WHERE user_id = ? AND item_no = ?",
                        userId, kv.Key);
                    if (rowCount != kv.Value)
                    {
                        throw new Exception(
                            $"unique item_no {kv.Key}: row count={rowCount}, want {kv.Value}");
                    }
                }

                // item_id uniqueness within the save (PK invariant sanity check).
                int total = raw.ExecuteScalar<int>(
                    "SELECT COUNT(*) FROM items WHERE user_id = ?", userId);
                int distinctIds = raw.ExecuteScalar<int>(
                    "SELECT COUNT(DISTINCT item_id) FROM items WHERE user_id = ?", userId);
                if (total != distinctIds)
                {
                    throw new Exception(
                        $"item_id not unique within save: {total} rows, {distinctIds} distinct ids");
                }
            }
        }

        // Test 3 — the loader's item-load path maps seeded rows to an ItemStatus and
        // publishes it on the bus. Verified at the real seam (the published event),
        // not the internal Db. The async connection stays live across LoadAllAsync;
        // no ResetPool() is interleaved here.
        private static async UniTask TestLoadMapsToItemStatus()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            CmsManager.Initialize();

            var backend = new LocalBackendImpl();
            var clock = new GameClock();
            var saveBackend = new LocalSaveBackend(backend, clock, new CmsProvider(), NewSaveDb(backend));

            NewSaveResult result = await saveBackend.CreateNewSaveAsync(TestSteamId, CancellationToken.None);
            if (!result.IsSuccess)
            {
                throw new Exception($"CreateNew IsSuccess=false, Error={result.Error}");
            }
            // CreateNew sets the active context, so the loader will SELECT this save.

            // Expected total seeded rows, computed from CMS (filtered by ItemTypeEx):
            //   stack → 1 row per distinct item_no; unique → Amount rows per item_no.
            var defaults = CmsManager.GetAllDefaultItemRows()
                .Where(d => d.ItemNoRow != null && ItemTypeEx.BelongsInItemsTable(d.ItemNoRow.ItemType))
                .ToList();
            var stackNos = new HashSet<int>();
            long expectedRowCount = 0;
            foreach (CmsDefaultItemRow d in defaults)
            {
                if (ItemTypeEx.IsUniqueType(d.ItemNoRow.ItemType))
                {
                    expectedRowCount += d.Amount;
                }
                else if (stackNos.Add(d.ItemNo))
                {
                    expectedRowCount += 1;
                }
            }

            // Run the real loader and capture the published ItemStatus.
            var eventBus = new NetworkEventBus();
            ItemStatus captured = null;
            Action<ItemStatus> handler = s => captured = s;
            eventBus.Subscribe(handler);
            try
            {
                // Item load now lives in LocalItemStatusLoader (DTO assembly + publish)
                // over ItemRepository (the items SQL); the orchestrator just runs the
                // per-domain loaders. Exercise that item pipeline directly here.
                // The model is now an injected dependency (a shared singleton in DI so
                // LocalFacilityBackend.Buy can spend against it); this standalone loader test
                // passes a fresh LocalItemModel — it only exercises the load, not the spend.
                var loader = new LocalItemBackend(
                    backend, eventBus, new LocalItemDatabase(backend), new LocalItemModel());
                await loader.LoadAndPublishAsync();
            }
            finally
            {
                eventBus.Unsubscribe(handler);
            }

            if (captured == null)
            {
                throw new Exception("loader did not publish an ItemStatus");
            }
            if (captured.Items == null)
            {
                throw new Exception("ItemStatus.Items is null (must be a non-null list)");
            }
            if (captured.DpTransformedItems == null)
            {
                throw new Exception("ItemStatus.DpTransformedItems is null (must be a non-null empty list)");
            }
            if (captured.DpTransformedItems.Count != 0)
            {
                throw new Exception(
                    $"ItemStatus.DpTransformedItems count={captured.DpTransformedItems.Count}, want 0");
            }
            if (captured.Items.Count != expectedRowCount)
            {
                throw new Exception(
                    $"ItemStatus.Items count={captured.Items.Count}, want {expectedRowCount} (seeded rows)");
            }

            // Spot-check: a vault default item is present in the mapped DTO with a
            // positive amount (the gameplay-visible outcome of vault inclusion).
            CmsDefaultItemRow vaultDefault =
                defaults.FirstOrDefault(d => ItemTypeEx.IsVaultType(d.ItemNoRow.ItemType));
            if (vaultDefault != null)
            {
                Item vaultItem = captured.Items.FirstOrDefault(i => (int)i.No == vaultDefault.ItemNo);
                if (vaultItem == null)
                {
                    throw new Exception(
                        $"vault item_no {vaultDefault.ItemNo} missing from mapped ItemStatus (Risk #1)");
                }
                if ((long)vaultItem.Amount <= 0)
                {
                    throw new Exception(
                        $"vault item_no {vaultDefault.ItemNo} mapped amount={(long)vaultItem.Amount}, want > 0");
                }
            }
        }

        // --- Helpers ---

        // Opens our OWN raw (synchronous) connection to the test DB for white-box row inspection;
        // the caller must ResetPool() first so the file is unlocked.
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
