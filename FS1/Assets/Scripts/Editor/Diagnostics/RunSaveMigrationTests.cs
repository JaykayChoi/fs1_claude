#if FS1_INCLUDE_LOCALBACKEND
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Backend;
using FS1.Backend.Local;
using FS1.Network.Core;
using UnityEditor;
using UnityEngine;
// `LocalBackend` is both a namespace and a type; alias the type to use it unambiguously.
using LocalBackendImpl = FS1.Backend.Local.LocalBackend;
using FS1.Backend.Dto;

namespace FS1.Editor.Diagnostics
{
    // DEEP verification for the SQLite save-DB migration system. This feature is hard
    // to exercise in normal play (it only manifests on version upgrades / corrupt /
    // newer-client saves on real machines), so the suite is deliberately exhaustive:
    // it drives the PUBLIC ISaveBackend seam (the editor assembly cannot see
    // Assembly-CSharp internals) and white-box-inspects the encrypted DB via our own
    // keyed raw connection.
    //
    // Coverage map:
    //   Registry   : Validate rejects malformed chains; every shipped migration is well-formed.
    //   Splitter   : multi-statement counting + edge cases (CRLF, comments, blanks).
    //   Forward    : fresh replay (full schema), legacy absorption, partial-ledger resume, idempotent re-open.
    //   Content    : Migration #2's 12-step rebuild preserves EVERY domain table's rows
    //                AND drops save_version from all 7 tables AND keeps the FK CASCADE.
    //   Safety     : refuse-not-wipe (sanity fail), every sanity predicate, TooNew refuse
    //                with full-byte identity, .bak restore→migrate (Lane 1), ApplyAsync
    //                rollback + FK-finally + empty-Up guard, .premig lifecycle.
    //
    // 실행: 유니티 메뉴 "FS1/Test/Run SaveMigration Tests" 또는
    //   unity-cli menu "FS1/Test/Run SaveMigration Tests"
    public static class RunSaveMigrationTests
    {
        private const ulong TestSteamId = 9234567890123456UL;
        private const string ResultKey = "FS1.Test.RunSaveMigrationTests.Result";
        private const string InitialSchemaId = "20260531120000-initial_schema";
        private const string RemoveSaveVersionId = "20260531120100-remove_save_version";
        private const string FutureId = "29991231235959-from-the-future";

        // The 7 tables Migration #1 creates with a save_version column (Migration #2
        // rebuilds each to drop it). Order: parents before children for cascade sanity.
        private static readonly string[] AllTables =
        {
            "save_files", "save_state", "items", "crews", "fleets", "mails", "facilities",
        };

        // Known probe values seeded into the v1 fixture so tests can assert Migration
        // #2's rebuild preserved each table's column CONTENT (not just row count).
        private const int ProbeItemNo = 5001;
        private const int ProbeItemAmount = 42;
        private const int ProbeItemLv = 3;
        private const int ProbeCrewNo = 7001;
        private const int ProbeFleetIdx = 2;
        private const int ProbeFleetPosX = 11;
        private const int ProbeFleetPosY = 22;
        private const int ProbeFleetTgtX = 33;
        private const int ProbeFleetTgtY = 44;
        private const int ProbeMailId = 1;
        private const int ProbeMailCmsId = 8001;
        private const int ProbeMailState = 1;
        private const string ProbeMailTitle = "probe-mail-title";
        private const int ProbeFacilityId = 1;
        private const int ProbeFacilityNo = 9001;
        private const int ProbeFacilityState = 2;
        private const int ProbeFacilityProduced = 17;

        [MenuItem("FS1/Test/Run SaveMigration Tests")]
        public static void RunAllTests()
        {
            RunAllTestsAsync().Forget();
        }

        private static async UniTaskVoid RunAllTestsAsync()
        {
            Debug.Log("=== SaveMigration 테스트 시작 ===");
            int passed = 0;
            int failed = 0;

            PlayerPrefs.DeleteKey(ResultKey);
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            await Run("Registry: Validate 가 중복/역순/빈 id 거부 + 실제 레지스트리 통과",
                TestRegistryValidation, v => passed += v, e => failed += e);
            await Run("Registry: 모든 마이그레이션이 well-formed (Up/Down 비어있지 않음, Up≥1문장)",
                TestRegistryMigrationsWellFormed, v => passed += v, e => failed += e);
            await Run("Split: 멀티 문장 분리 + 주석/빈 조각 제거 + Migration #1 = 13 문장",
                TestSplit, v => passed += v, e => failed += e);
            await Run("Split: 엣지(CRLF / 임베디드 개행 / 다중 공백 / 후행 주석 / 세미콜론만)",
                TestSplitEdgeCases, v => passed += v, e => failed += e);
            await Run("Fresh replay: DB 없음 → 7테이블+6인덱스 생성 + #1·#2 기록 + save_version 전무",
                TestFreshReplaySchema, v => passed += v, e => failed += e);
            await Run("Legacy absorption: migrations 없는 v1 → #1·#2 기록 + items 콘텐츠 보존 + 컬럼 드롭",
                TestLegacyAbsorption, v => passed += v, e => failed += e);
            await Run("Content: #2 재빌드가 7개 테이블 전부의 행 콘텐츠 보존",
                TestAllDomainContentPreserved, v => passed += v, e => failed += e);
            await Run("FK CASCADE: #2 재빌드 후에도 save_files 삭제 → 도메인 행 캐스케이드",
                TestFkCascadeIntactAfterMigration, v => passed += v, e => failed += e);
            await Run("Idempotent: 두 번 open → ledger 중복 없음 + 데이터 불변",
                TestIdempotentReopen, v => passed += v, e => failed += e);
            await Run("Partial ledger: #1만 기록된 v1 → #2만 적용 + 콘텐츠 보존",
                TestPartialLedgerAppliesRemaining, v => passed += v, e => failed += e);
            await Run("Snapshot: 성공 마이그레이션 후 .premig 삭제됨",
                TestPreMigDeletedOnSuccess, v => passed += v, e => failed += e);
            await Run("Lane 1: 메인 손상 + 유효 .bak → 복원→재마이그레이션 → 데이터 보존",
                TestBakRestoreThenMigrate, v => passed += v, e => failed += e);
            await Run("TooNew refuse: 미지의 적용 id → 빈 목록 + SaveFromNewerVersion + 파일 바이트 동일",
                TestTooNewRefuse, v => passed += v, e => failed += e);
            await Run("Refuse-not-wipe: 마이그레이션 후 sanity 실패 → 거부 + 세이브/.premig 보존 + recreate 미도달",
                TestRefuseNotWipeOnSanityFail, v => passed += v, e => failed += e);
            await Run("Sanity 술어 전수: playtime/created/last_played/status 각각 거부 + 정상행 허용",
                TestSanityPredicates, v => passed += v, e => failed += e);
            await Run("ApplyAsync: 깨진 마이그레이션 → 롤백(throw) + FK 재활성(finally) + id 미기록",
                TestApplyRollbackAndFkRestore, v => passed += v, e => failed += e);
            await Run("ApplyAsync: 빈 Up 마이그레이션 거부(throw)",
                TestApplyEmptyUpRejected, v => passed += v, e => failed += e);

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            string summary = $"=== SaveMigration 테스트 완료: {passed} passed, {failed} failed ===";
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

        // ─── Registry + splitter (unit) ─────────────────────────────────────────

        private static UniTask TestRegistryValidation()
        {
            SaveMigrations.Validate(SaveMigrations.All);

            AssertThrows("duplicate id",
                () => SaveMigrations.Validate(new ISaveMigration[]
                {
                    new FakeMigration("a"), new FakeMigration("a"),
                }));
            AssertThrows("descending id",
                () => SaveMigrations.Validate(new ISaveMigration[]
                {
                    new FakeMigration("b"), new FakeMigration("a"),
                }));
            AssertThrows("empty id",
                () => SaveMigrations.Validate(new ISaveMigration[] { new FakeMigration("") }));
            AssertThrows("null entry",
                () => SaveMigrations.Validate(new ISaveMigration[] { null }));

            return UniTask.CompletedTask;
        }

        private static UniTask TestRegistryMigrationsWellFormed()
        {
            AssertTrue(SaveMigrations.All.Count >= 2, "registry has at least #1 and #2");
            foreach (ISaveMigration m in SaveMigrations.All)
            {
                AssertTrue(!string.IsNullOrEmpty(m.Id), $"migration has an Id");
                AssertTrue(!string.IsNullOrWhiteSpace(m.Up), $"{m.Id} Up is non-empty");
                AssertTrue(SaveMigrationSql.Split(m.Up).Count >= 1,
                    $"{m.Id} Up splits to >= 1 statement");
                // Down is dev/test-only but should still be authored.
                AssertTrue(!string.IsNullOrWhiteSpace(m.Down), $"{m.Id} Down is non-empty");
            }
            return UniTask.CompletedTask;
        }

        private static UniTask TestSplit()
        {
            AssertEqual(2, SaveMigrationSql.Split("CREATE TABLE a(x INTEGER);\nCREATE INDEX i ON a(x);").Count,
                "two statements");
            AssertEqual(1, SaveMigrationSql.Split("SELECT 1; -- trailing comment only").Count,
                "trailing comment dropped");
            AssertEqual(0, SaveMigrationSql.Split("").Count, "empty string");
            AssertEqual(0, SaveMigrationSql.Split("   ;  \n -- just a comment ;").Count,
                "comment/whitespace only");
            AssertEqual(13, SaveMigrationSql.Split(new Migration_0001_InitialSchema().Up).Count,
                "Migration #1 statement count");
            return UniTask.CompletedTask;
        }

        private static UniTask TestSplitEdgeCases()
        {
            // CRLF line endings between statements.
            AssertEqual(2, SaveMigrationSql.Split("CREATE TABLE a(x INTEGER);\r\nCREATE TABLE b(y INTEGER);").Count,
                "CRLF-separated statements");
            // A statement that itself spans multiple lines stays ONE statement.
            AssertEqual(1, SaveMigrationSql.Split("CREATE TABLE a (\n  x INTEGER,\n  y INTEGER\n)").Count,
                "multi-line single statement");
            // Multiple blank lines / trailing semicolon tolerated.
            AssertEqual(1, SaveMigrationSql.Split("\n\n  CREATE TABLE a(x INTEGER) ;\n\n").Count,
                "blank padding + trailing ;");
            // Only semicolons / whitespace → nothing.
            AssertEqual(0, SaveMigrationSql.Split(";;;\n  ;").Count, "only semicolons");
            return UniTask.CompletedTask;
        }

        // ─── Forward migration (integration) ────────────────────────────────────

        private static async UniTask TestFreshReplaySchema()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            await OpenViaBackendAsync(); // no fixture → fresh DB, chain replays

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            // All registered migrations recorded (derived from the registry so adding a
            // migration does not require touching this count again).
            AssertEqual(SaveMigrations.All.Count, RawScalarInt("SELECT COUNT(*) FROM migrations;"),
                "ledger has all registered migrations");
            AssertEqual(1, RawScalarInt("SELECT COUNT(*) FROM migrations WHERE id = ?;", InitialSchemaId),
                "#1 recorded");
            AssertEqual(1, RawScalarInt("SELECT COUNT(*) FROM migrations WHERE id = ?;", RemoveSaveVersionId),
                "#2 recorded");
            // All 7 tables exist and carry NO save_version (post-#2 schema).
            foreach (string table in AllTables)
            {
                AssertEqual(1, RawScalarInt(
                    "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name = ?;", table),
                    $"table {table} exists");
                AssertThrows($"{table}.save_version dropped",
                    () => RawScalarInt($"SELECT save_version FROM {table} LIMIT 1;"));
            }
            // All 6 indexes exist.
            foreach (string idx in new[]
            {
                "idx_save_files_steam_lastplayed", "idx_items_save_id", "idx_crews_save_id",
                "idx_fleets_save_id", "idx_mails_save_id", "idx_facilities_save_id",
            })
            {
                AssertEqual(1, RawScalarInt(
                    "SELECT COUNT(*) FROM sqlite_master WHERE type='index' AND name = ?;", idx),
                    $"index {idx} exists");
            }

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
        }

        private static async UniTask TestLegacyAbsorption()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            BuildV1Db(withMigrationsTable: false, extraMigrationIds: null,
                saveId: Guid.NewGuid().ToString());
            await LocalBackendTestSupport.DrainAndResetPoolAsync();

            IReadOnlyList<SaveFileInfo> saves = await OpenAndListAsync();
            AssertEqual(1, saves.Count, "legacy save preserved in ListSaves");

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            AssertEqual(1, RawScalarInt("SELECT COUNT(*) FROM migrations WHERE id = ?;", InitialSchemaId),
                "#1 recorded (no-op absorption)");
            AssertEqual(1, RawScalarInt("SELECT COUNT(*) FROM migrations WHERE id = ?;", RemoveSaveVersionId),
                "#2 recorded");
            AssertEqual(1, RawScalarInt("SELECT COUNT(*) FROM save_files;"), "save preserved (no wipe)");
            AssertThrows("items.save_version dropped",
                () => RawScalarInt("SELECT save_version FROM items LIMIT 1;"));
            AssertEqual(ProbeItemAmount, RawScalarInt("SELECT amount FROM items WHERE item_no = ?;", ProbeItemNo),
                "items.amount preserved");
            AssertEqual(ProbeItemLv, RawScalarInt("SELECT lv FROM items WHERE item_no = ?;", ProbeItemNo),
                "items.lv preserved (column order intact)");

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
        }

        private static async UniTask TestAllDomainContentPreserved()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            BuildV1Db(withMigrationsTable: false, extraMigrationIds: null,
                saveId: Guid.NewGuid().ToString(), seedAllDomains: true);
            await LocalBackendTestSupport.DrainAndResetPoolAsync();

            await OpenAndListAsync();

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            AssertAllProbeRowsPreserved();
            // Every table dropped save_version.
            foreach (string table in AllTables)
            {
                AssertThrows($"{table}.save_version dropped",
                    () => RawScalarInt($"SELECT save_version FROM {table} LIMIT 1;"));
            }

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
        }

        private static async UniTask TestFkCascadeIntactAfterMigration()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            BuildV1Db(withMigrationsTable: false, extraMigrationIds: null,
                saveId: Guid.NewGuid().ToString(), seedAllDomains: true);
            await LocalBackendTestSupport.DrainAndResetPoolAsync();

            await OpenAndListAsync();

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            // Before delete: domain rows exist.
            AssertEqual(1, RawScalarInt("SELECT COUNT(*) FROM items;"), "items present pre-delete");
            // Delete the parent save_files row with FK enforcement ON; the rebuilt
            // tables must still carry FK → save_files ON DELETE CASCADE.
            using (SQLite.SQLiteConnection raw = OpenRaw())
            {
                raw.Execute("PRAGMA foreign_keys = ON;");
                raw.Execute("DELETE FROM save_files;");
            }
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            foreach (string table in new[] { "save_state", "items", "crews", "fleets", "mails", "facilities" })
            {
                AssertEqual(0, RawScalarInt($"SELECT COUNT(*) FROM {table};"),
                    $"{table} cascade-deleted (FK survived the rebuild)");
            }

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
        }

        private static async UniTask TestIdempotentReopen()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            BuildV1Db(withMigrationsTable: false, extraMigrationIds: null,
                saveId: Guid.NewGuid().ToString());
            await LocalBackendTestSupport.DrainAndResetPoolAsync();

            await OpenAndListAsync(); // first open: migrates
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            await OpenAndListAsync(); // second open: pending empty, must NOT re-apply

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            AssertEqual(SaveMigrations.All.Count, RawScalarInt("SELECT COUNT(*) FROM migrations;"),
                "ledger still has exactly the registered ids after re-open (no duplicate apply)");
            AssertEqual(1, RawScalarInt("SELECT COUNT(*) FROM save_files;"), "data stable across re-open");
            AssertEqual(ProbeItemAmount, RawScalarInt("SELECT amount FROM items WHERE item_no = ?;", ProbeItemNo),
                "items content stable across re-open");

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
        }

        private static async UniTask TestPartialLedgerAppliesRemaining()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            // A DB stuck at v1: #1 recorded, save_version columns still present.
            BuildV1Db(withMigrationsTable: true, extraMigrationIds: null,
                saveId: Guid.NewGuid().ToString(), seedAllDomains: true);
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            // Sanity-check the fixture: only #1 recorded, save_version present.
            AssertEqual(1, RawScalarInt("SELECT COUNT(*) FROM migrations;"), "fixture has only #1");
            AssertEqual(1, RawScalarInt("SELECT save_version FROM items LIMIT 1;"), "fixture still v1 (has save_version)");
            await LocalBackendTestSupport.DrainAndResetPoolAsync();

            await OpenAndListAsync(); // applies the remaining migrations (#2 onward)

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            AssertEqual(SaveMigrations.All.Count, RawScalarInt("SELECT COUNT(*) FROM migrations;"),
                "remaining migrations now recorded");
            AssertThrows("items.save_version dropped by the resumed #2",
                () => RawScalarInt("SELECT save_version FROM items LIMIT 1;"));
            AssertAllProbeRowsPreserved();

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
        }

        private static async UniTask TestPreMigDeletedOnSuccess()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            BuildV1Db(withMigrationsTable: false, extraMigrationIds: null,
                saveId: Guid.NewGuid().ToString());
            await LocalBackendTestSupport.DrainAndResetPoolAsync();

            await OpenAndListAsync(); // success path

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            AssertFalse(File.Exists(TestDbPath() + ".premig"),
                ".premig deleted after a successful migration");

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
        }

        // Lane 1: a physically-corrupt main file with a valid rolling .bak must restore
        // from the .bak and then run the chain on the restored DB — data preserved.
        private static async UniTask TestBakRestoreThenMigrate()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            BuildV1Db(withMigrationsTable: false, extraMigrationIds: null,
                saveId: Guid.NewGuid().ToString(), seedAllDomains: true);
            await LocalBackendTestSupport.DrainAndResetPoolAsync();

            // First open migrates AND writes the rolling .bak (post-#2, has the rows).
            IReadOnlyList<SaveFileInfo> saves1 = await OpenAndListAsync();
            AssertEqual(1, saves1.Count, "first open migrated + listed the save");
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            AssertTrue(File.Exists(TestDbPath() + ".bak"), ".bak written after first open");

            // Corrupt the main file (drop sidecars first so nothing recovers it).
            DeleteIfExists(TestDbPath() + "-wal");
            DeleteIfExists(TestDbPath() + "-shm");
            File.WriteAllBytes(TestDbPath(), GarbageBytes());

            // Re-open: keyed read fails → Lane 1 restores from .bak → migrate (no
            // pending) → sanity ok. The save must survive.
            IReadOnlyList<SaveFileInfo> saves2 = await OpenAndListAsync();
            AssertEqual(1, saves2.Count, "restored-from-.bak save listed (no wipe)");

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            AssertAllProbeRowsPreserved();

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
        }

        // ─── Safety / refuse paths ──────────────────────────────────────────────

        private static async UniTask TestTooNewRefuse()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            BuildV1Db(withMigrationsTable: true, extraMigrationIds: new[] { FutureId },
                saveId: Guid.NewGuid().ToString());
            byte[] before = File.ReadAllBytes(TestDbPath());
            await LocalBackendTestSupport.DrainAndResetPoolAsync();

            var backend = new LocalBackendImpl();
            ISaveBackend saveBackend = NewSaveBackend(backend);

            IReadOnlyList<SaveFileInfo> saves =
                await saveBackend.ListSavesAsync(TestSteamId, CancellationToken.None);
            AssertEqual(0, saves.Count, "too-new DB lists no saves");
            AssertTrue(saveBackend.IsOpenedDbUnreadableForVersion, "too-new flagged unreadable");

            LoadSaveResult load =
                await saveBackend.LoadSaveAsync(new SaveId(Guid.NewGuid()), CancellationToken.None);
            AssertTrue(load.Error == LoadSaveError.SaveFromNewerVersion,
                $"too-new load error is SaveFromNewerVersion (was {load.Error})");

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            byte[] after = File.ReadAllBytes(TestDbPath());
            AssertTrue(before.SequenceEqual(after), "main DB file byte-identical (touched nothing)");
            AssertEqual(1, RawScalarInt("SELECT COUNT(*) FROM save_files;"), "row preserved");
            AssertEqual(1, RawScalarInt("SELECT COUNT(*) FROM migrations WHERE id = ?;", FutureId),
                "future ledger id untouched");

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
        }

        private static async UniTask TestRefuseNotWipeOnSanityFail()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            BuildV1Db(withMigrationsTable: false, extraMigrationIds: null,
                saveId: Guid.NewGuid().ToString(), playtimeSeconds: -1L);
            await LocalBackendTestSupport.DrainAndResetPoolAsync();

            var backend = new LocalBackendImpl();
            ISaveBackend saveBackend = NewSaveBackend(backend);

            IReadOnlyList<SaveFileInfo> saves =
                await saveBackend.ListSavesAsync(TestSteamId, CancellationToken.None);
            AssertEqual(0, saves.Count, "sanity-failed DB lists no saves");
            AssertTrue(saveBackend.IsOpenedDbUnreadableForVersion, "sanity-failed flagged unreadable");

            LoadSaveResult load =
                await saveBackend.LoadSaveAsync(new SaveId(Guid.NewGuid()), CancellationToken.None);
            AssertTrue(load.Error == LoadSaveError.MigrationProducedInvalidSchema,
                $"load error is MigrationProducedInvalidSchema (was {load.Error})");

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            AssertEqual(1, RawScalarInt("SELECT COUNT(*) FROM save_files;"),
                "save preserved after refuse (recreate NOT reached)");
            AssertTrue(File.Exists(TestDbPath() + ".premig"), ".premig snapshot preserved on refuse");

            DeleteIfExists(TestDbPath() + ".premig");
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
        }

        private static async UniTask TestSanityPredicates()
        {
            // A fully-valid row migrates and loads (NOT unreadable).
            await AssertSanity(100L, 200L, 0L, "active", expectRefused: false, "valid row accepted");
            // Each invariant violation → refuse.
            await AssertSanity(100L, 200L, -1L, "active", expectRefused: true, "playtime < 0 refused");
            await AssertSanity(0L, 200L, 0L, "active", expectRefused: true, "created_at <= 0 refused");
            await AssertSanity(100L, 0L, 0L, "active", expectRefused: true, "last_played_at <= 0 refused");
            await AssertSanity(100L, 200L, 0L, "bogus", expectRefused: true, "invalid save_status refused");
        }

        private static async UniTask TestApplyRollbackAndFkRestore()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            SQLite.SQLiteAsyncConnection conn = OpenRawAsync();
            try
            {
                SaveMigrationRunner.MigrationPlan plan = await SaveMigrationRunner.PlanAsync(conn);
                await SaveMigrationRunner.ApplyAsync(conn, plan.Pending);

                bool threw = false;
                try
                {
                    await SaveMigrationRunner.ApplyAsync(
                        conn, new ISaveMigration[] { new FakeBrokenMigration() });
                }
                catch (Exception)
                {
                    threw = true;
                }
                AssertTrue(threw, "broken migration throws out of ApplyAsync");

                int fk = await conn.ExecuteScalarAsync<int>("PRAGMA foreign_keys;");
                AssertEqual(1, fk, "foreign_keys re-enabled by the finally after a throw");

                int recorded = await conn.ExecuteScalarAsync<int>(
                    "SELECT COUNT(*) FROM migrations WHERE id = ?;", FakeBrokenMigration.BrokenId);
                AssertEqual(0, recorded, "broken migration id NOT recorded (tx rolled back)");
            }
            finally
            {
                await LocalBackendTestSupport.DrainAndResetPoolAsync();
            }

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
        }

        private static async UniTask TestApplyEmptyUpRejected()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            SQLite.SQLiteAsyncConnection conn = OpenRawAsync();
            try
            {
                await SaveMigrationRunner.PlanAsync(conn); // creates the ledger table

                bool threw = false;
                try
                {
                    await SaveMigrationRunner.ApplyAsync(
                        conn, new ISaveMigration[] { new FakeMigration("99990101000001-empty") });
                }
                catch (Exception)
                {
                    threw = true;
                }
                AssertTrue(threw, "migration with no executable Up statements is rejected");
            }
            finally
            {
                await LocalBackendTestSupport.DrainAndResetPoolAsync();
            }

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
        }

        // ─── Shared open/inspect helpers ────────────────────────────────────────

        // Opens the per-user DB through the real backend (running the migration chain)
        // and returns the listed saves. Drives the production EnsureOpenAsync path.
        private static async UniTask<IReadOnlyList<SaveFileInfo>> OpenAndListAsync()
        {
            var backend = new LocalBackendImpl();
            ISaveBackend saveBackend = NewSaveBackend(backend);
            return await saveBackend.ListSavesAsync(TestSteamId, CancellationToken.None);
        }

        // Opens the DB through the backend without returning the list (fresh-replay case).
        private static async UniTask OpenViaBackendAsync()
        {
            await OpenAndListAsync();
        }

        // Builds a v1 fixture, opens it, and asserts whether the open refused (sanity).
        private static async UniTask AssertSanity(
            long createdAt, long lastPlayed, long playtime, string status,
            bool expectRefused, string what)
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            using (SQLite.SQLiteConnection raw = OpenRaw())
            {
                foreach (string statement in SaveMigrationSql.Split(new Migration_0001_InitialSchema().Up))
                {
                    raw.Execute(statement);
                }
                raw.Execute(
                    "INSERT INTO save_files (save_id, steam_id, owner_id, save_name, " +
                    "created_at, last_played_at, playtime_seconds, save_version, save_status) " +
                    "VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?);",
                    Guid.NewGuid().ToString(), (long)TestSteamId, 1L, "S",
                    createdAt, lastPlayed, playtime, 1, status);
            }
            await LocalBackendTestSupport.DrainAndResetPoolAsync();

            var backend = new LocalBackendImpl();
            ISaveBackend saveBackend = NewSaveBackend(backend);
            await saveBackend.ListSavesAsync(TestSteamId, CancellationToken.None);
            AssertTrue(saveBackend.IsOpenedDbUnreadableForVersion == expectRefused, what);

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            DeleteIfExists(TestDbPath() + ".premig");
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
        }

        // Asserts every seeded probe row survived Migration #2's rebuild with its
        // content intact (COUNT with an all-columns WHERE is 0 if any value was lost
        // or a column misordered). Requires the fixture built with seedAllDomains.
        private static void AssertAllProbeRowsPreserved()
        {
            AssertEqual(1, RawScalarInt(
                "SELECT COUNT(*) FROM items WHERE item_no=? AND amount=? AND lv=?;",
                ProbeItemNo, ProbeItemAmount, ProbeItemLv), "items probe content preserved");
            AssertEqual(1, RawScalarInt(
                "SELECT COUNT(*) FROM crews WHERE crew_no=?;", ProbeCrewNo), "crews probe preserved");
            AssertEqual(1, RawScalarInt(
                "SELECT COUNT(*) FROM fleets WHERE fleet_idx=? AND pos_x=? AND pos_y=? " +
                "AND target_pos_x=? AND target_pos_y=? AND move_start_us IS NULL;",
                ProbeFleetIdx, ProbeFleetPosX, ProbeFleetPosY, ProbeFleetTgtX, ProbeFleetTgtY),
                "fleets probe content preserved");
            AssertEqual(1, RawScalarInt(
                "SELECT COUNT(*) FROM mails WHERE mail_id=? AND cms_id=? AND state=? AND title=?;",
                ProbeMailId, ProbeMailCmsId, ProbeMailState, ProbeMailTitle),
                "mails probe content preserved");
            AssertEqual(1, RawScalarInt(
                "SELECT COUNT(*) FROM facilities WHERE facility_id=? AND facility_no=? " +
                "AND state=? AND produced_count=? AND producing_start_us IS NULL;",
                ProbeFacilityId, ProbeFacilityNo, ProbeFacilityState, ProbeFacilityProduced),
                "facilities probe content preserved");
            AssertEqual(1, RawScalarInt("SELECT COUNT(*) FROM save_state;"), "save_state row preserved");
        }

        // ─── Fixture builder ────────────────────────────────────────────────────

        // Builds a v1-shaped encrypted DB: Migration #1 schema (WITH save_version),
        // optionally a `migrations` ledger (with #1 plus any extra ids), a save_files
        // row + items probe row, and — when seedAllDomains — a probe row in every other
        // domain table. Mirrors a save written before / by the migration system.
        private static void BuildV1Db(
            bool withMigrationsTable, string[] extraMigrationIds, string saveId,
            long playtimeSeconds = 0L, bool seedAllDomains = false)
        {
            using (SQLite.SQLiteConnection raw = OpenRaw())
            {
                foreach (string statement in SaveMigrationSql.Split(new Migration_0001_InitialSchema().Up))
                {
                    raw.Execute(statement);
                }

                if (withMigrationsTable)
                {
                    raw.Execute(
                        "CREATE TABLE IF NOT EXISTS migrations (id TEXT PRIMARY KEY, applied_at INTEGER NOT NULL);");
                    raw.Execute("INSERT INTO migrations (id, applied_at) VALUES (?, ?);", InitialSchemaId, 100L);
                    if (extraMigrationIds != null)
                    {
                        foreach (string id in extraMigrationIds)
                        {
                            raw.Execute("INSERT INTO migrations (id, applied_at) VALUES (?, ?);", id, 100L);
                        }
                    }
                }

                if (saveId != null)
                {
                    raw.Execute(
                        "INSERT INTO save_files (save_id, steam_id, owner_id, save_name, " +
                        "created_at, last_played_at, playtime_seconds, save_version, save_status) " +
                        "VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?);",
                        saveId, (long)TestSteamId, 1L, "Test Save", 100L, 200L,
                        playtimeSeconds, 1, "active");
                    raw.Execute(
                        "INSERT INTO items (save_id, item_id, item_no, amount, lv, opt, save_version) " +
                        "VALUES (?, ?, ?, ?, ?, ?, ?);",
                        saveId, 1L, ProbeItemNo, ProbeItemAmount, ProbeItemLv, "{}", 1);

                    if (seedAllDomains)
                    {
                        raw.Execute(
                            "INSERT INTO save_state (save_id, save_version, save_blob, updated_at) " +
                            "VALUES (?, ?, ?, ?);",
                            saveId, 1, new byte[0], 200L);
                        raw.Execute(
                            "INSERT INTO crews (save_id, crew_no, save_version) VALUES (?, ?, ?);",
                            saveId, ProbeCrewNo, 1);
                        raw.Execute(
                            "INSERT INTO fleets (save_id, fleet_idx, pos_x, pos_y, target_pos_x, " +
                            "target_pos_y, move_start_us, save_version) VALUES (?, ?, ?, ?, ?, ?, ?, ?);",
                            saveId, ProbeFleetIdx, ProbeFleetPosX, ProbeFleetPosY,
                            ProbeFleetTgtX, ProbeFleetTgtY, (object)null, 1);
                        raw.Execute(
                            "INSERT INTO mails (save_id, mail_id, cms_id, state, created_us, read_us, " +
                            "expire_us, set_expiry_on_attachment, title, body, body_format_value, " +
                            "attachment, save_version) VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?);",
                            saveId, ProbeMailId, ProbeMailCmsId, ProbeMailState, 123L, 0L, 0L, 0,
                            ProbeMailTitle, "body", 0, "[]", 1);
                        raw.Execute(
                            "INSERT INTO facilities (save_id, facility_id, facility_no, state, pos_x, " +
                            "pos_y, producing_item_no, produced_count, producing_start_us, " +
                            "assigned_crew_no, opt, save_version) " +
                            "VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?);",
                            saveId, ProbeFacilityId, ProbeFacilityNo, ProbeFacilityState, 5, 6, 0,
                            ProbeFacilityProduced, (object)null, 0, "{}", 1);
                    }
                }
            }
        }

        // ─── Raw connection helpers ─────────────────────────────────────────────

        private static int RawScalarInt(string sql, params object[] args)
        {
            using (SQLite.SQLiteConnection raw = OpenRaw())
            {
                return raw.ExecuteScalar<int>(sql, args);
            }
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

        private static SQLite.SQLiteAsyncConnection OpenRawAsync()
        {
            byte[] key = SaveKeyDerivation.DeriveKey(TestSteamId);
            var connString = new SQLite.SQLiteConnectionString(
                TestDbPath(),
                SQLite.SQLiteOpenFlags.Create | SQLite.SQLiteOpenFlags.ReadWrite | SQLite.SQLiteOpenFlags.FullMutex,
                storeDateTimeAsTicks: false,
                key: key);
            return new SQLite.SQLiteAsyncConnection(connString);
        }

        private static string TestDbPath()
        {
            return Path.Combine(Application.persistentDataPath, $"LocalBackend_{TestSteamId}.db");
        }

        private static LocalSaveBackend NewSaveBackend(LocalBackendImpl backend)
        {
            var saveDb = new LocalSaveDatabase(
                backend,
                new LocalItemDatabase(backend),
                new LocalFacilityDatabase(backend, new LocalItemDatabase(backend)),
                new LocalFleetDatabase(backend),
                new LocalMailDatabase(backend, new LocalItemDatabase(backend)),
                new LocalCrewDatabase(backend));
            return new LocalSaveBackend(backend, new GameClock(), new CmsProvider(), saveDb);
        }

        private static void DeleteIfExists(string path)
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }

        // 256 bytes that are NOT a valid SQLite header ("SQLite format 3\0"), so a keyed
        // open fails its page-1 read and Lane 1 runs the restore path.
        private static byte[] GarbageBytes()
        {
            var bytes = new byte[256];
            for (int i = 0; i < bytes.Length; i++)
            {
                bytes[i] = (byte)(0xA0 ^ (i & 0x3F));
            }
            return bytes;
        }

        // ─── Assertions ─────────────────────────────────────────────────────────

        private static void AssertEqual(int expected, int actual, string what)
        {
            if (expected != actual)
            {
                throw new Exception($"{what}: expected {expected}, got {actual}");
            }
        }

        private static void AssertTrue(bool condition, string what)
        {
            if (!condition)
            {
                throw new Exception($"expected true: {what}");
            }
        }

        private static void AssertFalse(bool condition, string what)
        {
            if (condition)
            {
                throw new Exception($"expected false: {what}");
            }
        }

        private static void AssertThrows(string what, Action action)
        {
            bool threw = false;
            try
            {
                action();
            }
            catch (Exception)
            {
                threw = true;
            }
            if (!threw)
            {
                throw new Exception($"expected an exception for: {what}");
            }
        }

        // ─── Fake migrations ────────────────────────────────────────────────────

        // Minimal ISaveMigration for registry-validation + empty-Up tests (Up is empty,
        // so SaveMigrationRunner.ApplyAsync must reject it; never validly executed).
        private sealed class FakeMigration : ISaveMigration
        {
            public string Id { get; }

            public string Up => string.Empty;

            public string Down => string.Empty;

            public FakeMigration(string id)
            {
                Id = id;
            }
        }

        // A migration whose Up is invalid SQL — verifies ApplyAsync rolls the tx back,
        // rethrows, and re-enables FK in its finally.
        private sealed class FakeBrokenMigration : ISaveMigration
        {
            public const string BrokenId = "99990101000000-broken";

            public string Id => BrokenId;

            public string Up => "THIS IS NOT VALID SQL;";

            public string Down => string.Empty;
        }
    }
}
#endif
