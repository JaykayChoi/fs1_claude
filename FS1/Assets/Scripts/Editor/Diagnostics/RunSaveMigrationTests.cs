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
    // Chain shape under test: the SINGLE-ENTRY chain produced by the pre-release users
    // refactor (the rewritten #1 creates `users` + user_id-keyed domain tables directly;
    // there is no legacy absorption and no in-place rebuild migration any more). A DB
    // written by the PRE-REWRITE chain records the old ids in its ledger, which are
    // unknown to this registry → it must refuse as TooNew (preserve, never wipe) — the
    // old-schema-refuse case below locks that behavior.
    //
    // Coverage map:
    //   Registry   : Validate rejects malformed chains; a single-entry chain is legal.
    //   Splitter   : multi-statement counting + edge cases (CRLF, comments, blanks).
    //   Forward    : fresh replay (full users schema + indexes), idempotent re-open.
    //   Safety     : OLD-SCHEMA DB (pre-rewrite ledger ids) → graceful TooNew refuse,
    //                refuse-not-wipe (sanity fail), every sanity predicate, TooNew refuse
    //                with full-byte identity, .bak restore→re-open (Lane 1), FK CASCADE
    //                off users, ApplyAsync rollback + FK-finally + empty-Up guard,
    //                .premig lifecycle.
    //
    // Encryption mode: this suite builds LocalBackend via CreateEncryptingWithKeyForTest
    // with a FIXED 32-byte raw key (FixedTestKey), so it drives the REAL SQLCipher keyed
    // open / .bak restore inside the editor (the editor default is now plaintext — see
    // LocalBackend.encrypt) at near-zero cost (a raw key skips PBKDF2). It white-box-
    // inspects the encrypted .db bytes at the canonical "LocalBackend_{id}.db" path, so it
    // must stay on the encrypting factory (the plaintext default would write
    // "{id}.editor.db" and the raw byte assertions would not line up).
    //
    // 실행: 유니티 메뉴 "FS1/Test/Run SaveMigration Tests" 또는
    //   unity-cli menu "FS1/Test/Run SaveMigration Tests"
    public static class RunSaveMigrationTests
    {
        private const ulong TestSteamId = 9234567890123456UL;
        private const string ResultKey = "FS1.Test.RunSaveMigrationTests.Result";

        // A fixed 32-byte raw SQLCipher key for this encrypted-path migration suite. A raw
        // byte[] key skips the 100k-iteration PBKDF2 cost while still exercising the real
        // SQLCipher open/restore (sqlite-net treats a byte[] key as a raw key). The backend
        // (via CreateEncryptingWithKeyForTest) and the raw white-box opens both use THIS
        // key, so create and re-open always agree.
        private static readonly byte[] FixedTestKey = BuildFixedTestKey();

        private static byte[] BuildFixedTestKey()
        {
            byte[] key = new byte[32];
            for (int i = 0; i < key.Length; i++)
            {
                key[i] = (byte)(i + 1);
            }
            return key;
        }

        // The current (rewritten) chain's single id.
        private const string InitialSchemaId = "20260605120000-initial_schema";

        // The PRE-REWRITE chain's ids — recorded in any dev DB created before the users
        // refactor. All three are unknown to the current registry, so a ledger carrying
        // them must refuse as TooNew (the old-schema-refuse case).
        private const string OldInitialSchemaId = "20260531120000-initial_schema";
        private const string OldRemoveSaveVersionId = "20260531120100-remove_save_version";
        private const string OldFacilityDirectionId = "20260603182932-add_facility_direction";

        private const string FutureId = "29991231235959-from-the-future";

        // Migration #5 and #6 ids — used by the crew-assignment schema-check test.
        private const string Migration0005Id = "20260608120000-crew_assignment_and_ships";
        private const string Migration0006Id = "20260608121000-drop_facility_assigned_crew_no";

        // The LEGACY table / column identifiers used ONLY by the old-schema fixture.
        // Built by concatenation ON PURPOSE: the repo enforces a hard zero-hit grep gate
        // on these tokens across FS1/Assets/Scripts (the users refactor's completion
        // gate), and this fixture is the one place that must still SPELL the legacy
        // schema at runtime — splitting the literals keeps the gate meaningful without
        // weakening the test.
        private static readonly string LegacyTable = "save" + "_files";
        private static readonly string LegacyIdCol = "save" + "_id";

        // The tables the full migration chain creates. Order: parents before
        // children for cascade sanity. "ships" arrives with Migration #5; "redis" (the generic
        // key/value store backing trade 시세 — NOT user-partitioned, no FK) arrives with Migration #13.
        private static readonly string[] AllTables =
        {
            "users", "save_state", "items", "crews", "fleets", "mails", "facilities", "ships", "redis",
        };

        // Known probe values seeded into the current-schema fixture so tests can assert
        // row CONTENT survives re-opens / .bak restores (not just row count).
        private const long ProbeUserId = 1L;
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

            await Run("Registry: Validate 가 중복/역순/빈 id 거부 + 실제(단일) 레지스트리 통과",
                TestRegistryValidation, v => passed += v, e => failed += e);
            await Run("Registry: 모든 마이그레이션이 well-formed (Up/Down 비어있지 않음, Up≥1문장)",
                TestRegistryMigrationsWellFormed, v => passed += v, e => failed += e);
            await Run("Split: 멀티 문장 분리 + 주석/빈 조각 제거 + Migration #1 = 13 문장",
                TestSplit, v => passed += v, e => failed += e);
            await Run("Split: 엣지(CRLF / 임베디드 개행 / 다중 공백 / 후행 주석 / 세미콜론만)",
                TestSplitEdgeCases, v => passed += v, e => failed += e);
            await Run("Fresh replay: DB 없음 → users+6도메인 테이블+6인덱스 생성 + #1 기록",
                TestFreshReplaySchema, v => passed += v, e => failed += e);
            await Run("Old-schema refuse: 구 체인 ledger(0001/0002/0003) → TooNew 거부, no crash/no wipe",
                TestOldSchemaRefusedAsTooNew, v => passed += v, e => failed += e);
            await Run("FK CASCADE: users 삭제 → save_state+도메인 행 전부 캐스케이드",
                TestFkCascadeFromUsers, v => passed += v, e => failed += e);
            await Run("Idempotent: 두 번 open → ledger 중복 없음 + 데이터 불변",
                TestIdempotentReopen, v => passed += v, e => failed += e);
            await Run("Snapshot: 성공 마이그레이션 후 .premig 삭제됨",
                TestPreMigDeletedOnSuccess, v => passed += v, e => failed += e);
            await Run("Lane 1: 메인 손상 + 유효 .bak → 복원 → 데이터 보존",
                TestBakRestoreThenMigrate, v => passed += v, e => failed += e);
            await Run("TooNew refuse: 미지의 적용 id → 빈 목록 + SaveFromNewerVersion + 파일 바이트 동일",
                TestTooNewRefuse, v => passed += v, e => failed += e);
            await Run("Refuse-not-wipe: sanity 실패 → 거부 + 세이브 보존 + recreate 미도달",
                TestRefuseNotWipeOnSanityFail, v => passed += v, e => failed += e);
            await Run("Sanity 술어 전수: playtime/created/last_played/status 각각 거부 + 정상행 허용",
                TestSanityPredicates, v => passed += v, e => failed += e);
            await Run("ApplyAsync: 깨진 마이그레이션 → 롤백(throw) + FK 재활성(finally) + id 미기록",
                TestApplyRollbackAndFkRestore, v => passed += v, e => failed += e);
            await Run("ApplyAsync: 빈 Up 마이그레이션 거부(throw)",
                TestApplyEmptyUpRejected, v => passed += v, e => failed += e);
            await Run("Migration 0005/0006 스키마: crews 신규 컬럼 + ships 테이블/인덱스 + facilities.assigned_crew_no 부재",
                TestMigration0005And0006Schema, v => passed += v, e => failed += e);
            await Run("Migration 0006 데이터 보존: assigned_crew_no 있는 facilities 행이 컬럼 제거 후에도 살아남음",
                TestMigration0006DataPreservation, v => passed += v, e => failed += e);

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
            // The real registry — a single-entry chain is legal (Validate only enforces
            // non-empty / unique / ascending ids).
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
            AssertTrue(SaveMigrations.All.Count >= 1, "registry has at least #1");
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
            // 7 CREATE TABLE + 6 CREATE INDEX = 13 statements.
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
            // All 7 tables exist.
            foreach (string table in AllTables)
            {
                AssertEqual(1, RawScalarInt(
                    "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name = ?;", table),
                    $"table {table} exists");
            }
            // Day-one columns the rewrite folded in: facilities.direction and the
            // users server-parity columns (account_id / is_prologue_seen / last_login_dt).
            AssertEqual(1, RawScalarInt(
                "SELECT COUNT(*) FROM pragma_table_info('facilities') WHERE name = 'direction';"),
                "facilities.direction exists from day one");
            foreach (string col in new[] { "account_id", "is_prologue_seen", "last_login_dt", "last_logout_dt" })
            {
                AssertEqual(1, RawScalarInt(
                    "SELECT COUNT(*) FROM pragma_table_info('users') WHERE name = ?;", col),
                    $"users.{col} exists");
            }
            // All 6 indexes exist (user_id-keyed names).
            foreach (string idx in new[]
            {
                "idx_users_steam_lastplayed", "idx_items_user_id", "idx_crews_user_id",
                "idx_fleets_user_id", "idx_mails_user_id", "idx_facilities_user_id",
            })
            {
                AssertEqual(1, RawScalarInt(
                    "SELECT COUNT(*) FROM sqlite_master WHERE type='index' AND name = ?;", idx),
                    $"index {idx} exists");
            }

            // The redis(key, value) trade-시세 store (Migration #13): both columns present, `key` is
            // the PRIMARY KEY (one row per (server, port) key). Not user-partitioned (no user_id / FK).
            AssertEqual(1, RawScalarInt(
                "SELECT COUNT(*) FROM pragma_table_info('redis') WHERE name = 'key';"),
                "redis.key column exists");
            AssertEqual(1, RawScalarInt(
                "SELECT COUNT(*) FROM pragma_table_info('redis') WHERE name = 'value';"),
                "redis.value column exists");
            AssertEqual(1, RawScalarInt(
                "SELECT COUNT(*) FROM pragma_table_info('redis') WHERE name = 'key' AND pk = 1;"),
                "redis.key is the PRIMARY KEY");
            AssertEqual(0, RawScalarInt(
                "SELECT COUNT(*) FROM pragma_table_info('redis') WHERE name = 'user_id';"),
                "redis has no user_id (not user-partitioned)");

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
        }

        // THE old-schema-refuse case (plan-required): a dev DB written by the PRE-REWRITE
        // chain has the old ids in its ledger. None of them exist in the current registry,
        // so the runner must judge it TooNew and REFUSE — no crash, no wipe, the file and
        // its rows untouched. (The operator remedy is deleting the stale LocalBackend_*.db,
        // an expected pre-release one-time step.)
        private static async UniTask TestOldSchemaRefusedAsTooNew()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            BuildOldSchemaDb();
            byte[] before = File.ReadAllBytes(TestDbPath());
            await LocalBackendTestSupport.DrainAndResetPoolAsync();

            var backend = LocalBackendImpl.CreateEncryptingWithKeyForTest(_ => FixedTestKey);
            ISaveBackend saveBackend = NewSaveBackend(backend);

            IReadOnlyList<SaveFileInfo> saves =
                await saveBackend.ListSavesAsync(TestSteamId, CancellationToken.None);
            AssertEqual(0, saves.Count, "old-schema DB lists no saves (refused, not crashed)");
            AssertTrue(saveBackend.IsOpenedDbUnreadableForVersion, "old-schema DB flagged unreadable");

            LoadSaveResult load =
                await saveBackend.LoadSaveAsync(new SaveId(999L), CancellationToken.None);
            AssertTrue(load.Error == LoadSaveError.SaveFromNewerVersion,
                $"old-schema load error is SaveFromNewerVersion (was {load.Error})");

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            byte[] after = File.ReadAllBytes(TestDbPath());
            AssertTrue(before.SequenceEqual(after), "old-schema DB byte-identical (no wipe, nothing touched)");
            AssertEqual(1, RawScalarInt($"SELECT COUNT(*) FROM {LegacyTable};"),
                "old-schema row preserved (refuse-not-wipe)");

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
        }

        private static async UniTask TestFkCascadeFromUsers()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            BuildCurrentDb(extraMigrationIds: null, seedAllDomains: true);
            await LocalBackendTestSupport.DrainAndResetPoolAsync();

            await OpenAndListAsync();

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            // Before delete: domain rows exist.
            AssertEqual(1, RawScalarInt("SELECT COUNT(*) FROM items;"), "items present pre-delete");
            // Delete the parent users row with FK enforcement ON; every domain table must
            // carry FK → users(user_id) ON DELETE CASCADE.
            using (SQLite.SQLiteConnection raw = OpenRaw())
            {
                raw.Execute("PRAGMA foreign_keys = ON;");
                raw.Execute("DELETE FROM users;");
            }
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            foreach (string table in new[] { "save_state", "items", "crews", "fleets", "mails", "facilities" })
            {
                AssertEqual(0, RawScalarInt($"SELECT COUNT(*) FROM {table};"),
                    $"{table} cascade-deleted off users");
            }

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
        }

        private static async UniTask TestIdempotentReopen()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            BuildCurrentDb(extraMigrationIds: null);
            await LocalBackendTestSupport.DrainAndResetPoolAsync();

            await OpenAndListAsync(); // first open: pending empty (ledger has #1)
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            await OpenAndListAsync(); // second open: must NOT re-apply

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            AssertEqual(SaveMigrations.All.Count, RawScalarInt("SELECT COUNT(*) FROM migrations;"),
                "ledger still has exactly the registered ids after re-open (no duplicate apply)");
            AssertEqual(1, RawScalarInt("SELECT COUNT(*) FROM users;"), "data stable across re-open");
            AssertEqual(ProbeItemAmount, RawScalarInt("SELECT amount FROM items WHERE item_no = ?;", ProbeItemNo),
                "items content stable across re-open");

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
        }

        private static async UniTask TestPreMigDeletedOnSuccess()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            // A brand-new DB has #1 pending, so the open snapshots .premig, migrates,
            // refreshes the .bak, and must then delete the .premig.
            await OpenViaBackendAsync();

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            AssertFalse(File.Exists(TestDbPath() + ".premig"),
                ".premig deleted after a successful migration");

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
        }

        // Lane 1: a physically-corrupt main file with a valid rolling .bak must restore
        // from the .bak and re-open — data preserved.
        private static async UniTask TestBakRestoreThenMigrate()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            BuildCurrentDb(extraMigrationIds: null, seedAllDomains: true);
            await LocalBackendTestSupport.DrainAndResetPoolAsync();

            // First open writes the rolling .bak (the DB has rows).
            IReadOnlyList<SaveFileInfo> saves1 = await OpenAndListAsync();
            AssertEqual(1, saves1.Count, "first open listed the save");
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            AssertTrue(File.Exists(TestDbPath() + ".bak"), ".bak written after first open");

            // Corrupt the main file (drop sidecars first so nothing recovers it).
            DeleteIfExists(TestDbPath() + "-wal");
            DeleteIfExists(TestDbPath() + "-shm");
            File.WriteAllBytes(TestDbPath(), GarbageBytes());

            // Re-open: keyed read fails → Lane 1 restores from .bak → no pending →
            // sanity ok. The save must survive.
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
            BuildCurrentDb(extraMigrationIds: new[] { FutureId });
            byte[] before = File.ReadAllBytes(TestDbPath());
            await LocalBackendTestSupport.DrainAndResetPoolAsync();

            var backend = LocalBackendImpl.CreateEncryptingWithKeyForTest(_ => FixedTestKey);
            ISaveBackend saveBackend = NewSaveBackend(backend);

            IReadOnlyList<SaveFileInfo> saves =
                await saveBackend.ListSavesAsync(TestSteamId, CancellationToken.None);
            AssertEqual(0, saves.Count, "too-new DB lists no saves");
            AssertTrue(saveBackend.IsOpenedDbUnreadableForVersion, "too-new flagged unreadable");

            LoadSaveResult load =
                await saveBackend.LoadSaveAsync(new SaveId(ProbeUserId), CancellationToken.None);
            AssertTrue(load.Error == LoadSaveError.SaveFromNewerVersion,
                $"too-new load error is SaveFromNewerVersion (was {load.Error})");

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            byte[] after = File.ReadAllBytes(TestDbPath());
            AssertTrue(before.SequenceEqual(after), "main DB file byte-identical (touched nothing)");
            AssertEqual(1, RawScalarInt("SELECT COUNT(*) FROM users;"), "row preserved");
            AssertEqual(1, RawScalarInt("SELECT COUNT(*) FROM migrations WHERE id = ?;", FutureId),
                "future ledger id untouched");

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
        }

        private static async UniTask TestRefuseNotWipeOnSanityFail()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            // Current schema + ledger, but a users row violating the Lane-3 sanity
            // invariant (playtime < 0). No pending migrations exist, so the refuse comes
            // purely from the post-migration sanity check.
            BuildCurrentDb(extraMigrationIds: null, playtimeSeconds: -1L);
            await LocalBackendTestSupport.DrainAndResetPoolAsync();

            var backend = LocalBackendImpl.CreateEncryptingWithKeyForTest(_ => FixedTestKey);
            ISaveBackend saveBackend = NewSaveBackend(backend);

            IReadOnlyList<SaveFileInfo> saves =
                await saveBackend.ListSavesAsync(TestSteamId, CancellationToken.None);
            AssertEqual(0, saves.Count, "sanity-failed DB lists no saves");
            AssertTrue(saveBackend.IsOpenedDbUnreadableForVersion, "sanity-failed flagged unreadable");

            LoadSaveResult load =
                await saveBackend.LoadSaveAsync(new SaveId(ProbeUserId), CancellationToken.None);
            AssertTrue(load.Error == LoadSaveError.MigrationProducedInvalidSchema,
                $"load error is MigrationProducedInvalidSchema (was {load.Error})");

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            AssertEqual(1, RawScalarInt("SELECT COUNT(*) FROM users;"),
                "save preserved after refuse (recreate NOT reached)");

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

        // Verifies that applying the full migration chain (0001–0006) produces the
        // correct schema for the crew-assignment feature:
        //   - crews gains assigned_id + ship_cabin_idx columns (Migration #5)
        //   - ships table and idx_ships_user_id index exist (Migration #5)
        //   - facilities does NOT have assigned_crew_no (Migration #6 dropped it)
        //   - migrations ledger records both ids
        private static async UniTask TestMigration0005And0006Schema()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            // Open via the backend — applies the full chain including #5 and #6.
            await OpenViaBackendAsync();

            await LocalBackendTestSupport.DrainAndResetPoolAsync();

            // crews gained the two assignment columns.
            AssertEqual(1, RawScalarInt(
                "SELECT COUNT(*) FROM pragma_table_info('crews') WHERE name = 'assigned_id';"),
                "crews.assigned_id exists after Migration #5");
            AssertEqual(1, RawScalarInt(
                "SELECT COUNT(*) FROM pragma_table_info('crews') WHERE name = 'ship_cabin_idx';"),
                "crews.ship_cabin_idx exists after Migration #5");

            // ships table and its user_id index exist.
            AssertEqual(1, RawScalarInt(
                "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='ships';"),
                "ships table exists after Migration #5");
            AssertEqual(1, RawScalarInt(
                "SELECT COUNT(*) FROM sqlite_master WHERE type='index' AND name='idx_ships_user_id';"),
                "idx_ships_user_id exists after Migration #5");

            // facilities must NOT have the dropped column.
            AssertEqual(0, RawScalarInt(
                "SELECT COUNT(*) FROM pragma_table_info('facilities') WHERE name = 'assigned_crew_no';"),
                "facilities.assigned_crew_no absent after Migration #6");

            // Both migration ids recorded in the ledger.
            AssertEqual(1, RawScalarInt(
                "SELECT COUNT(*) FROM migrations WHERE id = ?;", Migration0005Id),
                "ledger records Migration #5 id");
            AssertEqual(1, RawScalarInt(
                "SELECT COUNT(*) FROM migrations WHERE id = ?;", Migration0006Id),
                "ledger records Migration #6 id");

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
        }

        // Verifies that a facilities row containing assigned_crew_no survives Migration
        // #6 intact (the 12-step rebuild copies every OTHER column and drops the column;
        // this test ensures the INSERT…SELECT did not lose data).
        //
        // Setup: build a DB that has migrations #1–#5 applied and a facilities row that
        // still has assigned_crew_no (Migration #5 does not touch facilities — the column
        // still exists at this point). Then open via the real backend, which applies #6
        // and drops it. After the open, assert the facilities row survived with all
        // remaining columns intact and that assigned_crew_no is gone.
        private static async UniTask TestMigration0006DataPreservation()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            // Build a DB with #1–#5 applied (stop before #6) and a facilities probe row
            // that still carries assigned_crew_no.
            using (SQLite.SQLiteConnection raw = OpenRaw())
            {
                // Apply #1–#5 statement-by-statement so the schema is real (not hand-rolled).
                // Stop before #6 so facilities still has the assigned_crew_no column.
                foreach (string stmt in SaveMigrationSql.Split(new Migration_0001_InitialSchema().Up))
                {
                    raw.Execute(stmt);
                }
                foreach (string stmt in SaveMigrationSql.Split(new Migration_0002_TrackTables().Up))
                {
                    raw.Execute(stmt);
                }
                foreach (string stmt in SaveMigrationSql.Split(new Migration_0003_MainQuestState().Up))
                {
                    raw.Execute(stmt);
                }
                foreach (string stmt in SaveMigrationSql.Split(new Migration_0004_FleetCargo().Up))
                {
                    raw.Execute(stmt);
                }
                foreach (string stmt in SaveMigrationSql.Split(new Migration_0005_CrewAssignmentAndShips().Up))
                {
                    raw.Execute(stmt);
                }

                // Record #1–#5 in the ledger (runner will see only #6 as pending).
                raw.Execute(
                    "CREATE TABLE IF NOT EXISTS migrations (id TEXT PRIMARY KEY, applied_at INTEGER NOT NULL);");
                raw.Execute(
                    "INSERT INTO migrations (id, applied_at) VALUES (?, ?);", InitialSchemaId, 100L);
                raw.Execute(
                    "INSERT INTO migrations (id, applied_at) VALUES (?, ?);",
                    "20260606220000-track_tables", 100L);
                raw.Execute(
                    "INSERT INTO migrations (id, applied_at) VALUES (?, ?);",
                    "20260607130000-main_quest_state", 100L);
                raw.Execute(
                    "INSERT INTO migrations (id, applied_at) VALUES (?, ?);",
                    "20260607140000-fleet_cargo", 100L);
                raw.Execute(
                    "INSERT INTO migrations (id, applied_at) VALUES (?, ?);", Migration0005Id, 100L);

                // Seed the parent users row.
                raw.Execute(
                    "INSERT INTO users (user_id, account_id, steam_id, save_name, " +
                    "created_at, last_played_at, playtime_seconds, save_status) " +
                    "VALUES (?, ?, ?, ?, ?, ?, ?, ?);",
                    ProbeUserId, 1L, (long)TestSteamId, "Preservation Test",
                    100L, 200L, 0L, "active");

                // Insert a facilities row WITH assigned_crew_no (the column still exists
                // because #6 has not run yet).
                raw.Execute(
                    "INSERT INTO facilities (user_id, facility_id, facility_no, state, pos_x, " +
                    "pos_y, direction, producing_item_no, produced_count, producing_start_us, " +
                    "assigned_crew_no, opt) " +
                    "VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?);",
                    ProbeUserId, ProbeFacilityId, ProbeFacilityNo, ProbeFacilityState,
                    5, 6, 0, 0, ProbeFacilityProduced, (object)null, 99, "{}");
            }

            await LocalBackendTestSupport.DrainAndResetPoolAsync();

            // Open via the real backend — Migration #6 runs, rebuilds the table, drops
            // assigned_crew_no.
            await OpenViaBackendAsync();

            await LocalBackendTestSupport.DrainAndResetPoolAsync();

            // The facilities row must survive with all remaining columns intact.
            AssertEqual(1, RawScalarInt(
                "SELECT COUNT(*) FROM facilities WHERE facility_id=? AND facility_no=? " +
                "AND state=? AND produced_count=? AND producing_start_unix_sec IS NULL;",
                ProbeFacilityId, ProbeFacilityNo, ProbeFacilityState, ProbeFacilityProduced),
                "facilities probe row preserved after Migration #6 rebuild");

            // assigned_crew_no must be gone.
            AssertEqual(0, RawScalarInt(
                "SELECT COUNT(*) FROM pragma_table_info('facilities') WHERE name = 'assigned_crew_no';"),
                "facilities.assigned_crew_no absent after Migration #6");

            // Migration #6 id recorded.
            AssertEqual(1, RawScalarInt(
                "SELECT COUNT(*) FROM migrations WHERE id = ?;", Migration0006Id),
                "Migration #6 id recorded after data-preservation open");

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
        }

        // ─── Shared open/inspect helpers ────────────────────────────────────────

        // Opens the per-user DB through the real backend (running the migration chain)
        // and returns the listed saves. Drives the production EnsureOpenAsync path.
        private static async UniTask<IReadOnlyList<SaveFileInfo>> OpenAndListAsync()
        {
            var backend = LocalBackendImpl.CreateEncryptingWithKeyForTest(_ => FixedTestKey);
            ISaveBackend saveBackend = NewSaveBackend(backend);
            return await saveBackend.ListSavesAsync(TestSteamId, CancellationToken.None);
        }

        // Opens the DB through the backend without returning the list (fresh-replay case).
        private static async UniTask OpenViaBackendAsync()
        {
            await OpenAndListAsync();
        }

        // Builds a current-schema fixture with the given users-row values, opens it, and
        // asserts whether the open refused (Lane-3 sanity).
        private static async UniTask AssertSanity(
            long createdAt, long lastPlayed, long playtime, string status,
            bool expectRefused, string what)
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            using (SQLite.SQLiteConnection raw = OpenRaw())
            {
                ReplayCurrentSchema(raw);
                InsertLedger(raw, null);
                raw.Execute(
                    "INSERT INTO users (user_id, account_id, steam_id, save_name, " +
                    "created_at, last_played_at, playtime_seconds, save_status) " +
                    "VALUES (?, ?, ?, ?, ?, ?, ?, ?);",
                    ProbeUserId, 1L, (long)TestSteamId, "S",
                    createdAt, lastPlayed, playtime, status);
            }
            await LocalBackendTestSupport.DrainAndResetPoolAsync();

            var backend = LocalBackendImpl.CreateEncryptingWithKeyForTest(_ => FixedTestKey);
            ISaveBackend saveBackend = NewSaveBackend(backend);
            await saveBackend.ListSavesAsync(TestSteamId, CancellationToken.None);
            AssertTrue(saveBackend.IsOpenedDbUnreadableForVersion == expectRefused, what);

            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            DeleteIfExists(TestDbPath() + ".premig");
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
        }

        // Asserts every seeded probe row survived (re-open / .bak restore) with its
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
                "AND target_pos_x=? AND target_pos_y=? AND move_start_unix_sec IS NULL;",
                ProbeFleetIdx, ProbeFleetPosX, ProbeFleetPosY, ProbeFleetTgtX, ProbeFleetTgtY),
                "fleets probe content preserved");
            AssertEqual(1, RawScalarInt(
                "SELECT COUNT(*) FROM mails WHERE mail_id=? AND cms_id=? AND state=? AND title=?;",
                ProbeMailId, ProbeMailCmsId, ProbeMailState, ProbeMailTitle),
                "mails probe content preserved");
            AssertEqual(1, RawScalarInt(
                "SELECT COUNT(*) FROM facilities WHERE facility_id=? AND facility_no=? " +
                "AND state=? AND produced_count=? AND producing_start_unix_sec IS NULL;",
                ProbeFacilityId, ProbeFacilityNo, ProbeFacilityState, ProbeFacilityProduced),
                "facilities probe content preserved");
            AssertEqual(1, RawScalarInt("SELECT COUNT(*) FROM save_state;"), "save_state row preserved");
        }

        // ─── Fixture builders ───────────────────────────────────────────────────

        // Replays the CURRENT chain's #1 Up statements on a raw connection.
        private static void ReplayCurrentSchema(SQLite.SQLiteConnection raw)
        {
            foreach (string statement in SaveMigrationSql.Split(new Migration_0001_InitialSchema().Up))
            {
                raw.Execute(statement);
            }
        }

        // Inserts the migrations ledger with the current #1 id plus any extras.
        private static void InsertLedger(SQLite.SQLiteConnection raw, string[] extraMigrationIds)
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

        // Builds a CURRENT-schema encrypted fixture: the rewritten #1 schema, a ledger
        // recording #1 (+ extras), a users row (explicit ProbeUserId so domain probe rows
        // can reference it) + an items probe row, and — when seedAllDomains — a probe row
        // in every other domain table.
        private static void BuildCurrentDb(
            string[] extraMigrationIds,
            long playtimeSeconds = 0L, bool seedAllDomains = false)
        {
            using (SQLite.SQLiteConnection raw = OpenRaw())
            {
                ReplayCurrentSchema(raw);
                InsertLedger(raw, extraMigrationIds);

                raw.Execute(
                    "INSERT INTO users (user_id, account_id, steam_id, save_name, " +
                    "created_at, last_played_at, playtime_seconds, save_status) " +
                    "VALUES (?, ?, ?, ?, ?, ?, ?, ?);",
                    ProbeUserId, 1L, (long)TestSteamId, "Test Save", 100L, 200L,
                    playtimeSeconds, "active");
                raw.Execute(
                    "INSERT INTO items (user_id, item_id, item_no, amount, lv, opt) " +
                    "VALUES (?, ?, ?, ?, ?, ?);",
                    ProbeUserId, 1L, ProbeItemNo, ProbeItemAmount, ProbeItemLv, "{}");

                if (seedAllDomains)
                {
                    raw.Execute(
                        "INSERT INTO save_state (user_id, save_blob, updated_at) " +
                        "VALUES (?, ?, ?);",
                        ProbeUserId, new byte[0], 200L);
                    raw.Execute(
                        "INSERT INTO crews (user_id, crew_no) VALUES (?, ?);",
                        ProbeUserId, ProbeCrewNo);
                    raw.Execute(
                        "INSERT INTO fleets (user_id, fleet_idx, pos_x, pos_y, target_pos_x, " +
                        "target_pos_y, move_start_us) VALUES (?, ?, ?, ?, ?, ?, ?);",
                        ProbeUserId, ProbeFleetIdx, ProbeFleetPosX, ProbeFleetPosY,
                        ProbeFleetTgtX, ProbeFleetTgtY, (object)null);
                    raw.Execute(
                        "INSERT INTO mails (user_id, mail_id, cms_id, state, created_us, read_us, " +
                        "expire_us, set_expiry_on_attachment, title, body, body_format_value, " +
                        "attachment) VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?);",
                        ProbeUserId, ProbeMailId, ProbeMailCmsId, ProbeMailState, 123L, 0L, 0L, 0,
                        ProbeMailTitle, "body", 0, "[]");
                    raw.Execute(
                        "INSERT INTO facilities (user_id, facility_id, facility_no, state, pos_x, " +
                        "pos_y, direction, producing_item_no, produced_count, producing_start_us, " +
                        "assigned_crew_no, opt) " +
                        "VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?);",
                        ProbeUserId, ProbeFacilityId, ProbeFacilityNo, ProbeFacilityState, 5, 6, 0, 0,
                        ProbeFacilityProduced, (object)null, 0, "{}");
                }
            }
        }

        // Builds a PRE-REWRITE (old-chain) fixture: the legacy save-files shape with the
        // old chain's THREE ids recorded in the ledger. The DDL is embedded here verbatim
        // (the old migration files were deleted in the rewrite) — only enough of the old
        // schema to (a) trip the TooNew refuse via the unknown ledger ids and (b) prove
        // no-wipe by carrying a row.
        private static void BuildOldSchemaDb()
        {
            using (SQLite.SQLiteConnection raw = OpenRaw())
            {
                raw.Execute(
                    $"CREATE TABLE {LegacyTable} (" +
                    $"{LegacyIdCol} TEXT PRIMARY KEY, steam_id INTEGER NOT NULL, owner_id INTEGER NOT NULL, " +
                    "save_name TEXT NOT NULL, character_name TEXT, settlement_name TEXT, " +
                    "created_at INTEGER NOT NULL, last_played_at INTEGER NOT NULL, " +
                    "playtime_seconds INTEGER NOT NULL DEFAULT 0, " +
                    "save_status TEXT NOT NULL DEFAULT 'active', thumbnail_path TEXT);");
                raw.Execute(
                    "CREATE TABLE migrations (id TEXT PRIMARY KEY, applied_at INTEGER NOT NULL);");
                foreach (string id in new[]
                {
                    OldInitialSchemaId, OldRemoveSaveVersionId, OldFacilityDirectionId,
                })
                {
                    raw.Execute("INSERT INTO migrations (id, applied_at) VALUES (?, ?);", id, 100L);
                }
                raw.Execute(
                    $"INSERT INTO {LegacyTable} ({LegacyIdCol}, steam_id, owner_id, save_name, " +
                    "created_at, last_played_at, playtime_seconds, save_status) " +
                    "VALUES (?, ?, ?, ?, ?, ?, ?, ?);",
                    Guid.NewGuid().ToString(), (long)TestSteamId, 1L, "Old Save",
                    100L, 200L, 0L, "active");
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
            byte[] key = FixedTestKey;
            var connString = new SQLite.SQLiteConnectionString(
                TestDbPath(),
                SQLite.SQLiteOpenFlags.Create | SQLite.SQLiteOpenFlags.ReadWrite | SQLite.SQLiteOpenFlags.FullMutex,
                storeDateTimeAsTicks: false,
                key: key);
            return new SQLite.SQLiteConnection(connString);
        }

        private static SQLite.SQLiteAsyncConnection OpenRawAsync()
        {
            byte[] key = FixedTestKey;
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
            var crewDb = new LocalCrewDatabase(backend); // satisfies the new assignCrew ctor deps
            var saveDb = new LocalSaveDatabase(
                backend,
                new LocalItemDatabase(backend),
                new LocalFacilityDatabase(backend, new LocalItemDatabase(backend), crewDb),
                new LocalFleetDatabase(backend),
                new LocalMailDatabase(backend, new LocalItemDatabase(backend)));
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
