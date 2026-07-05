#if FS1_INCLUDE_LOCALBACKEND
using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Backend.Local;
using FS1.Backend;
using FS1.Network.Core;
using UnityEditor;
using UnityEngine;
// `LocalBackend` is both a namespace (FS1.Backend.Local) and a type
// (FS1.Backend.Local.LocalBackend); inside this file the unqualified name binds to
// the namespace, so alias the type to use it unambiguously.
using LocalBackendImpl = FS1.Backend.Local.LocalBackend;
using FS1.Backend.Dto;

namespace FS1.Editor.Diagnostics
{
    // Phase 7 Tier A — LocalSaveBackend (ISaveBackend) contract verification.
    //
    // Subject under test: FS1.Backend.Local.LocalSaveBackend, the SQLite-backed
    // save layer used by the Steam (localbackend) build. These tests construct a REAL
    // LocalBackend + LocalSaveBackend keyed to a dedicated TEST SteamID so they
    // never touch a real player's LocalBackend_{realId}.db, and verify the public
    // ISaveBackend surface end-to-end against the encrypted on-disk database.
    //
    // Coverage:
    //   - CreateNew: IsSuccess, non-zero uint OwnerId, exactly one users +
    //     one save_state row, and the active context triple is set.
    //   - List: per-steamId scoping + ORDER BY last_played_at DESC (the clock is
    //     driven so each create lands on a distinct, increasing timestamp; same-
    //     second ties would make the DESC order undefined).
    //   - Load: LoadSaveAsync validates and sets the active context to the loaded
    //     save id.
    //   - Delete: deleting the ACTIVE save throws; deleting a non-active save
    //     removes both the users row and (via ON DELETE CASCADE) its
    //     save_state row.
    //   - Save-cap: with 100 saves seeded for the TEST SteamID, CreateNewSaveAsync
    //     returns NewSaveError.SaveLimitReached and does NOT create a 101st row.
    //   - Atomicity guard: a New-Game create whose LAST seed (crew) throws mid-tx rolls
    //     back the WHOLE composite — the users INSERT (which runs first) and every
    //     earlier real domain seed are all undone, so users gains 0 rows. This locks
    //     the otherwise convention-only "every SeedDefaults runs on the caller's conn and
    //     opens no tx of its own" invariant, exercised with a throwing fake crew DB and a
    //     DEDICATED SteamID (so its rolled-back partial state can never bleed into the
    //     other cases' shared TEST SteamID DB).
    //
    // White-box note (assembly boundary): LocalBackend.Db is `internal` to
    // Assembly-CSharp and there is no [InternalsVisibleTo] for this editor
    // assembly, so row-count / cascade / seed inspection goes through our OWN raw
    // SQLite.SQLiteConnection. In the editor the backend opens PLAINTEXT (the
    // parameterless ctor defaults to unencrypted — see LocalBackend.encrypt), so OpenRaw
    // here opens the same unencrypted `.editor.db` with `key: null` (no derived key). The
    // sqlite pool locks the file, so LocalBackendTestSupport.DrainAndResetPoolAsync()
    // (which quiesces the background write queue before resetting the shared static
    // pool) is awaited before every raw open and before deleting the test DB files.
    //
    // 실행: 유니티 메뉴 "FS1/Test/Run LocalSaveBackend Tests" 또는
    //   unity-cli exec "FS1.Editor.Diagnostics.RunLocalSaveBackendTests.RunAllTests();"
    public static class RunLocalSaveBackendTests
    {
        // Dedicated test SteamID — large, fixed, and extremely unlikely to collide
        // with a real Steam account, so the per-user DB file this exercises is
        // exclusively a test artifact (created and deleted by this runner).
        private const ulong TestSteamId = 1234567890123456UL;

        // A SECOND, distinct test SteamID used ONLY by the atomicity-guard test. That test
        // deliberately drives a create that fails mid-tx; routing it through its own DB file
        // (distinct from every other case's shared TestSteamId) guarantees its rolled-back
        // partial state can never interfere with their row-count assertions. Also distinct
        // from the SteamIDs the other RunLocal*Tests files use.
        private const ulong AtomicityTestSteamId = 6789012345678901UL;

        // PlayerPrefs key the runner stashes its summary into, so an external
        // driver (unity-cli) can read a deterministic pass/fail result back even
        // if console capture is flaky. The console summary line remains the
        // primary evidence.
        private const string ResultKey = "FS1.Test.RunLocalSaveBackendTests.Result";

        [MenuItem("FS1/Test/Run LocalSaveBackend Tests")]
        public static void RunAllTests()
        {
            RunAllTestsAsync().Forget();
        }

        private static async UniTaskVoid RunAllTestsAsync()
        {
            Debug.Log("=== LocalSaveBackend 테스트 시작 ===");
            int passed = 0;
            int failed = 0;

            // Clear any prior result so a poll-based driver can never read a stale
            // value from a previous run before this async pass writes the new one.
            PlayerPrefs.DeleteKey(ResultKey);

            // Start clean — leave no residue from a previous interrupted run.
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            await Run("CreateNew: 성공 + non-zero OwnerId + 1 row each + active context",
                TestCreateNewSucceeds, v => passed += v, e => failed += e);

            await Run("List: TEST steamId 만, last_played_at DESC 정렬",
                TestListOrderedAndScoped, v => passed += v, e => failed += e);

            await Run("Load: LoadSaveAsync 가 active context 를 로드한 save 로 설정",
                TestLoadSetsActiveContext, v => passed += v, e => failed += e);

            await Run("Delete: ACTIVE save 삭제 시 throw",
                TestDeleteActiveThrows, v => passed += v, e => failed += e);

            await Run("Delete: non-active save 삭제 시 row + cascade 제거",
                TestDeleteNonActiveCascades, v => passed += v, e => failed += e);

            await Run("Save-cap: 100개 seed 후 CreateNew → SaveLimitReached, 101번째 row 없음",
                TestSaveCapReached, v => passed += v, e => failed += e);

            await Run("Atomicity: seed throw 시 composite 전체 롤백 → users 0 rows",
                TestSeedFailureRollsBackWholeComposite, v => passed += v, e => failed += e);

            await Run("Playtime: UpdatePlaytime 누적 + last_played_at 갱신 + <=0 no-op + 재오픈 영속",
                TestUpdatePlaytimeAccumulatesAndPersists, v => passed += v, e => failed += e);

            // Leave nothing behind.
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(AtomicityTestSteamId);

            string summary = $"=== LocalSaveBackend 테스트 완료: {passed} passed, {failed} failed ===";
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

        private static async UniTask TestCreateNewSucceeds()
        {
            // Fresh per-test DB so row counts are unambiguous.
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            var backend = new LocalBackendImpl();
            var clock = new GameClock();
            var saveBackend = new LocalSaveBackend(backend, clock, new FS1.Cms.CmsProvider(), NewSaveDb(backend));

            NewSaveResult result = await saveBackend.CreateNewSaveAsync(TestSteamId, CancellationToken.None);

            if (!result.IsSuccess)
            {
                throw new Exception($"CreateNew IsSuccess=false, Error={result.Error}");
            }
            if (!result.OwnerId.HasValue || result.OwnerId.Value == 0u)
            {
                throw new Exception($"OwnerId must be a non-zero uint; got {(result.OwnerId.HasValue ? result.OwnerId.Value.ToString() : "null")}");
            }
            if (!result.SaveId.HasValue)
            {
                throw new Exception("SaveId must be set on success");
            }

            // Active context triple must be set after a successful create.
            if (!backend.HasActiveContext)
            {
                throw new Exception("HasActiveContext=false after CreateNew");
            }
            if (backend.ActiveSteamId != TestSteamId)
            {
                throw new Exception($"ActiveSteamId={backend.ActiveSteamId}, want {TestSteamId}");
            }
            if (backend.ActiveSaveId != result.SaveId)
            {
                throw new Exception("ActiveSaveId != created SaveId");
            }
            if (backend.ActiveOwnerId != result.OwnerId)
            {
                throw new Exception("ActiveOwnerId != created OwnerId");
            }

            // White-box row counts via our own keyed raw connection. Release the
            // async pool first so the file is unlocked for a second handle.
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                int saveFilesCount = raw.ExecuteScalar<int>(
                    "SELECT COUNT(*) FROM users WHERE steam_id = ?", (long)TestSteamId);
                int saveStateCount = raw.ExecuteScalar<int>("SELECT COUNT(*) FROM save_state");
                if (saveFilesCount != 1)
                {
                    throw new Exception($"users count={saveFilesCount}, want 1");
                }
                if (saveStateCount != 1)
                {
                    throw new Exception($"save_state count={saveStateCount}, want 1");
                }
            }
        }

        private static async UniTask TestListOrderedAndScoped()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            var backend = new LocalBackendImpl();
            var clock = new GameClock();
            var saveBackend = new LocalSaveBackend(backend, clock, new FS1.Cms.CmsProvider(), NewSaveDb(backend));

            // Drive the clock so each created save lands on a DISTINCT, increasing
            // last_played_at. Without this, fresh creates in the same wall-clock
            // second tie and ORDER BY last_played_at DESC is undefined among them.
            // serverSec is chosen far enough apart (1000s) that whole-second
            // quantization can't collapse them.
            long baseSec = 1_700_000_000L;
            var createdIds = new List<SaveId>();
            for (int i = 0; i < 3; i++)
            {
                clock.UpdateFromServerSec(baseSec + (i * 1000L));
                NewSaveResult r = await saveBackend.CreateNewSaveAsync(TestSteamId, CancellationToken.None);
                if (!r.IsSuccess)
                {
                    throw new Exception($"seed create #{i} failed: {r.Error}");
                }
                createdIds.Add(r.SaveId.Value);
            }

            IReadOnlyList<SaveFileInfo> saves =
                await saveBackend.ListSavesAsync(TestSteamId, CancellationToken.None);

            if (saves.Count != 3)
            {
                throw new Exception($"ListSaves count={saves.Count}, want 3");
            }

            // Every returned row must belong to the TEST steamId (scoping).
            foreach (SaveFileInfo info in saves)
            {
                if (info.SteamId != TestSteamId)
                {
                    throw new Exception($"ListSaves returned a save with steamId {info.SteamId}, want {TestSteamId}");
                }
            }

            // Ordered last_played_at DESC: the third (latest) create must be first.
            for (int i = 0; i < saves.Count - 1; i++)
            {
                if (saves[i].LastPlayedAtUnixSec < saves[i + 1].LastPlayedAtUnixSec)
                {
                    throw new Exception(
                        $"ListSaves not DESC by last_played_at: [{i}]={saves[i].LastPlayedAtUnixSec} " +
                        $"< [{i + 1}]={saves[i + 1].LastPlayedAtUnixSec}");
                }
            }

            // The most-recently created save (last in createdIds) must be the head.
            if (saves[0].SaveId != createdIds[createdIds.Count - 1])
            {
                throw new Exception("ListSaves head is not the most recently created save");
            }
        }

        private static async UniTask TestLoadSetsActiveContext()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            var backend = new LocalBackendImpl();
            var clock = new GameClock();
            var saveBackend = new LocalSaveBackend(backend, clock, new FS1.Cms.CmsProvider(), NewSaveDb(backend));

            clock.UpdateFromServerSec(1_700_000_000L);
            NewSaveResult created = await saveBackend.CreateNewSaveAsync(TestSteamId, CancellationToken.None);
            SaveId saveId = created.SaveId.Value;

            // Clear the active context so the Load is what re-establishes it.
            backend.ClearActiveContext();
            if (backend.HasActiveContext)
            {
                throw new Exception("ClearActiveContext did not clear context");
            }

            LoadSaveResult load = await saveBackend.LoadSaveAsync(saveId, CancellationToken.None);
            if (!load.IsSuccess)
            {
                throw new Exception($"LoadSave IsSuccess=false, Error={load.Error}");
            }
            if (!backend.HasActiveContext)
            {
                throw new Exception("HasActiveContext=false after LoadSave");
            }
            if (backend.ActiveSaveId != saveId)
            {
                throw new Exception($"ActiveSaveId={backend.ActiveSaveId} after Load, want {saveId}");
            }
        }

        private static async UniTask TestDeleteActiveThrows()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            var backend = new LocalBackendImpl();
            var clock = new GameClock();
            var saveBackend = new LocalSaveBackend(backend, clock, new FS1.Cms.CmsProvider(), NewSaveDb(backend));

            clock.UpdateFromServerSec(1_700_000_000L);
            NewSaveResult created = await saveBackend.CreateNewSaveAsync(TestSteamId, CancellationToken.None);
            // CreateNew sets the active context to this save, so deleting it must throw.
            SaveId activeId = created.SaveId.Value;

            bool threw = false;
            try
            {
                await saveBackend.DeleteSaveAsync(activeId, CancellationToken.None);
            }
            catch (InvalidOperationException)
            {
                threw = true;
            }

            if (!threw)
            {
                throw new Exception("DeleteSaveAsync on the ACTIVE save did not throw InvalidOperationException");
            }

            // The active save must still exist (the throw aborts before the DELETE).
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                int count = raw.ExecuteScalar<int>(
                    "SELECT COUNT(*) FROM users WHERE user_id = ?", activeId.Value);
                if (count != 1)
                {
                    throw new Exception($"active save row count={count} after blocked delete, want 1 (must be preserved)");
                }
            }
        }

        private static async UniTask TestDeleteNonActiveCascades()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            var backend = new LocalBackendImpl();
            var clock = new GameClock();
            var saveBackend = new LocalSaveBackend(backend, clock, new FS1.Cms.CmsProvider(), NewSaveDb(backend));

            // Create two saves. The SECOND becomes the active context; the FIRST
            // is therefore non-active and safe to delete.
            clock.UpdateFromServerSec(1_700_000_000L);
            NewSaveResult first = await saveBackend.CreateNewSaveAsync(TestSteamId, CancellationToken.None);
            clock.UpdateFromServerSec(1_700_001_000L);
            NewSaveResult second = await saveBackend.CreateNewSaveAsync(TestSteamId, CancellationToken.None);

            SaveId nonActiveId = first.SaveId.Value;
            if (backend.ActiveSaveId == nonActiveId)
            {
                throw new Exception("test precondition broken: first save is unexpectedly active");
            }

            await saveBackend.DeleteSaveAsync(nonActiveId, CancellationToken.None);

            // The users row is gone AND save_state cascade-deleted with it.
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                int fileCount = raw.ExecuteScalar<int>(
                    "SELECT COUNT(*) FROM users WHERE user_id = ?", nonActiveId.Value);
                int stateCount = raw.ExecuteScalar<int>(
                    "SELECT COUNT(*) FROM save_state WHERE user_id = ?", nonActiveId.Value);
                if (fileCount != 0)
                {
                    throw new Exception($"users row not removed: count={fileCount}");
                }
                if (stateCount != 0)
                {
                    throw new Exception($"save_state row not cascade-deleted: count={stateCount}");
                }

                // The still-active second save must be untouched.
                int secondCount = raw.ExecuteScalar<int>(
                    "SELECT COUNT(*) FROM users WHERE user_id = ?", second.SaveId.Value.Value);
                if (secondCount != 1)
                {
                    throw new Exception($"second (active) save was affected: count={secondCount}, want 1");
                }
            }
        }

        private static async UniTask TestSaveCapReached()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            var backend = new LocalBackendImpl();
            var clock = new GameClock();
            var saveBackend = new LocalSaveBackend(backend, clock, new FS1.Cms.CmsProvider(), NewSaveDb(backend));
            clock.UpdateFromServerSec(1_700_000_000L);

            // Create the schema first (one real CreateNew opens + keys + builds
            // the tables). Then bulk-insert the remaining 99 rows via the raw keyed
            // connection for speed — 100 full CreateNew calls each run a checkpoint
            // + .bak copy and would be slow.
            NewSaveResult firstReal = await saveBackend.CreateNewSaveAsync(TestSteamId, CancellationToken.None);
            if (!firstReal.IsSuccess)
            {
                throw new Exception($"initial create for cap seeding failed: {firstReal.Error}");
            }

            // Release the async pool so we can open a second handle to bulk-insert.
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                raw.Execute("PRAGMA foreign_keys = ON;");
                raw.RunInTransaction(() =>
                {
                    // Insert rows 2..100 (99 more → 100 total). Every seeded row must
                    // satisfy the open-time structural-sanity invariants checked by
                    // LocalBackend.VerifyCurrentSchemaSanityAsync (created_at>0,
                    // last_played_at>0, playtime_seconds>=0, save_status active);
                    // otherwise the next open would judge the DB corrupt and wipe the
                    // seed. user_id is AUTOINCREMENT — it is NOT named in the INSERT;
                    // the save_state row reads it back via last_insert_rowid() on this
                    // same raw connection.
                    long now = 1_700_000_000L;
                    for (int i = 2; i <= 100; i++)
                    {
                        raw.Execute(
                            "INSERT INTO users " +
                            "(account_id, steam_id, save_name, character_name, settlement_name, " +
                            "created_at, last_played_at, playtime_seconds, save_status, thumbnail_path) " +
                            "VALUES (?, ?, ?, NULL, NULL, ?, ?, 0, 'active', NULL)",
                            (long)((uint)i | 1u),
                            (long)TestSteamId,
                            $"Seed {i}",
                            now,
                            now);
                        long userId = raw.ExecuteScalar<long>("SELECT last_insert_rowid();");
                        raw.Execute(
                            "INSERT INTO save_state (user_id, save_blob, updated_at) " +
                            "VALUES (?, ?, ?)",
                            userId,
                            new byte[0],
                            now);
                    }
                });

                int seeded = raw.ExecuteScalar<int>(
                    "SELECT COUNT(*) FROM users WHERE steam_id = ?", (long)TestSteamId);
                if (seeded != 100)
                {
                    throw new Exception($"seed produced {seeded} rows, want 100");
                }
            }

            // Release the raw handle before the async backend re-opens the file.
            // The prior CreateNew was awaited, but its fire-and-forget .bak refresh
            // may still be in flight, so drain to quiescence before resetting.
            await LocalBackendTestSupport.DrainAndResetPoolAsync();

            // Use a FRESH backend so EnsureOpenAsync actually re-opens the seeded
            // file (the original instance would early-return on the cached handle).
            var backend2 = new LocalBackendImpl();
            var saveBackend2 = new LocalSaveBackend(backend2, clock, new FS1.Cms.CmsProvider(), NewSaveDb(backend2));

            NewSaveResult capped = await saveBackend2.CreateNewSaveAsync(TestSteamId, CancellationToken.None);
            if (capped.IsSuccess)
            {
                throw new Exception("CreateNew at the 100-save cap unexpectedly succeeded");
            }
            if (capped.Error != NewSaveError.SaveLimitReached)
            {
                throw new Exception($"cap Error={capped.Error}, want SaveLimitReached");
            }

            // No 101st row was created.
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw())
            {
                int finalCount = raw.ExecuteScalar<int>(
                    "SELECT COUNT(*) FROM users WHERE steam_id = ?", (long)TestSteamId);
                if (finalCount != 100)
                {
                    throw new Exception($"row count after capped create={finalCount}, want 100 (no 101st row)");
                }
            }
        }

        private static async UniTask TestSeedFailureRollsBackWholeComposite()
        {
            // Use the DEDICATED atomicity SteamID so this intentionally-failing create can
            // never disturb the other cases' shared TestSteamId DB.
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(AtomicityTestSteamId);

            var backend = new LocalBackendImpl();
            var clock = new GameClock();
            clock.UpdateFromServerSec(1_700_000_000L);

            // Build the composite with REAL domain DBs but a THROWING item DB whose SeedDefaults
            // throws mid-composite. SeedDefaults runs INSIDE the one RunInTransactionAsync lambda,
            // AFTER the users + save_state inserts, so its throw must roll back the FULL composite —
            // not a no-op. (SeedDefaults is the injection point because it is called unconditionally;
            // the crew/facility-type GrantAttachments grant is data-conditional and empty in the
            // CMS-less editor test env.) The ILocalXDatabase interfaces exist precisely so this fake
            // can be substituted.
            var saveDb = new LocalSaveDatabase(
                backend,
                new ThrowingSeedItemDatabase(new LocalItemDatabase(backend)),
                new LocalFacilityDatabase(backend, new LocalItemDatabase(backend), new LocalCrewDatabase(backend)),
                new LocalFleetDatabase(backend),
                new LocalMailDatabase(backend, new LocalItemDatabase(backend)));
            var saveBackend = new LocalSaveBackend(
                backend, clock, new FS1.Cms.CmsProvider(), saveDb);

            // Drive a New-Game create and expect it to fail. The crew seed throws inside the
            // single RunInTransactionAsync lambda; that exception propagates out of
            // CreateNewSaveAsync (no try/catch wraps the composite), so it surfaces as a thrown
            // exception here rather than a mapped failure NewSaveResult. Be robust to EITHER
            // surfacing: swallow a throw, and (defensively) also tolerate a returned failure
            // result — then assert on the DURABLE observable below (the rolled-back row count),
            // which is the real atomicity guarantee regardless of how the failure is reported.
            bool surfacedFailure = false;
            try
            {
                NewSaveResult result =
                    await saveBackend.CreateNewSaveAsync(AtomicityTestSteamId, CancellationToken.None);
                if (!result.IsSuccess)
                {
                    surfacedFailure = true;
                }
            }
            catch (Exception)
            {
                surfacedFailure = true;
            }

            if (!surfacedFailure)
            {
                throw new Exception(
                    "New-Game create with a throwing seed unexpectedly reported success");
            }

            // The atomicity guarantee: because the crew seed threw INSIDE the one tx, the whole
            // composite rolled back — the users INSERT (which runs before the crew seed)
            // and every earlier domain seed are all undone. So NOT ONE users row exists for
            // this SteamID. (EnsureOpenAsync already created the DB file + schema before the tx,
            // so the table exists and is queryable; it is simply empty.)
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw(AtomicityTestSteamId))
            {
                int saveFilesCount = raw.ExecuteScalar<int>(
                    "SELECT COUNT(*) FROM users WHERE steam_id = ?", (long)AtomicityTestSteamId);
                if (saveFilesCount != 0)
                {
                    throw new Exception(
                        $"users count={saveFilesCount} after a failed mid-seed create, want 0 " +
                        "(the composite must have rolled back entirely)");
                }
            }
        }

        private static async UniTask TestUpdatePlaytimeAccumulatesAndPersists()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            var backend = new LocalBackendImpl();
            var clock = new GameClock();
            var saveBackend = new LocalSaveBackend(backend, clock, new FS1.Cms.CmsProvider(), NewSaveDb(backend));

            clock.UpdateFromServerSec(1_700_000_000L);
            NewSaveResult created = await saveBackend.CreateNewSaveAsync(TestSteamId, CancellationToken.None);
            SaveId saveId = created.SaveId.Value;

            // A fresh save seeds playtime_seconds = 0 (the bug this feature fixes: it stayed 0).
            SaveFileInfo afterCreate = await FindSave(saveBackend, saveId);
            if (afterCreate.PlaytimeSeconds != 0)
            {
                throw new Exception($"fresh save playtime={afterCreate.PlaytimeSeconds}, want 0");
            }

            // Two flushes accumulate: 120 + 60 = 180.
            await saveBackend.UpdatePlaytimeAsync(120, CancellationToken.None);
            await saveBackend.UpdatePlaytimeAsync(60, CancellationToken.None);

            // A later flush also advances last_played_at to the clock 'now' (the UPDATE stamps it).
            clock.UpdateFromServerSec(1_700_009_999L);
            await saveBackend.UpdatePlaytimeAsync(1, CancellationToken.None); // 181 total

            SaveFileInfo afterUpdates = await FindSave(saveBackend, saveId);
            if (afterUpdates.PlaytimeSeconds != 181)
            {
                throw new Exception($"playtime after 120+60+1={afterUpdates.PlaytimeSeconds}, want 181");
            }
            if (afterUpdates.LastPlayedAtUnixSec != 1_700_009_999L)
            {
                throw new Exception(
                    $"last_played_at={afterUpdates.LastPlayedAtUnixSec}, want 1700009999 (UPDATE must stamp it)");
            }

            // A <= 0 delta is a no-op (no decrement, no spurious last_played_at bump).
            await saveBackend.UpdatePlaytimeAsync(0, CancellationToken.None);
            await saveBackend.UpdatePlaytimeAsync(-5, CancellationToken.None);
            SaveFileInfo afterNoop = await FindSave(saveBackend, saveId);
            if (afterNoop.PlaytimeSeconds != 181)
            {
                throw new Exception($"playtime after <=0 deltas={afterNoop.PlaytimeSeconds}, want 181 (no-op)");
            }

            // Persists across a fresh backend re-open (encrypted DB round-trip).
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            var backend2 = new LocalBackendImpl();
            var saveBackend2 = new LocalSaveBackend(backend2, clock, new FS1.Cms.CmsProvider(), NewSaveDb(backend2));
            SaveFileInfo persisted = await FindSave(saveBackend2, saveId);
            if (persisted.PlaytimeSeconds != 181)
            {
                throw new Exception($"playtime after reopen={persisted.PlaytimeSeconds}, want 181 (must persist)");
            }
        }

        // --- Helpers ---

        // Lists the TEST steamId's saves and returns the one with the given id. Used by the
        // playtime test to read playtime_seconds / last_played_at without side effects
        // (ListSaves does not touch the active context that UpdatePlaytime requires).
        private static async UniTask<SaveFileInfo> FindSave(LocalSaveBackend saveBackend, SaveId saveId)
        {
            IReadOnlyList<SaveFileInfo> all =
                await saveBackend.ListSavesAsync(TestSteamId, CancellationToken.None);
            foreach (SaveFileInfo info in all)
            {
                if (info.SaveId == saveId)
                {
                    return info;
                }
            }
            throw new Exception($"save {saveId} not found in ListSaves");
        }

        // A fake ILocalItemDatabase that delegates to a real LocalItemDatabase but THROWS on
        // SeedDefaults — the atomicity-guard test uses it to fail a domain seed mid-composite,
        // proving the whole composite tx rolls back (users + save_state undone). SeedDefaults is
        // chosen because it is called UNCONDITIONALLY in the composite (the crew/facility-type
        // GrantAttachments grant is data-conditional — empty in the CMS-less editor test env — so
        // throwing there would not reliably fire; SeedDefaults always runs). Reads + the other
        // mutations delegate to the real DB; only SeedDefaults throws.
        private sealed class ThrowingSeedItemDatabase : ILocalItemDatabase
        {
            private readonly ILocalItemDatabase inner;

            public ThrowingSeedItemDatabase(ILocalItemDatabase inner)
            {
                this.inner = inner;
            }

            public UniTask<List<FS1.Network.Item>> GetActiveSaveItemsAsync() =>
                inner.GetActiveSaveItemsAsync();

            public UniTask<List<ItemRow>> GetActiveSaveItemRowsAsync() =>
                inner.GetActiveSaveItemRowsAsync();

            public void DeductStack(SQLite.SQLiteConnection conn, long userId, int itemNo, long amount) =>
                inner.DeductStack(conn, userId, itemNo, amount);

            public UniTask<List<ItemRow>> GrantItemsAsync(
                long userId, IReadOnlyDictionary<int, long> grants, FS1.Cms.ICmsProvider cms,
                GrantSideEffects sink = null) =>
                inner.GrantItemsAsync(userId, grants, cms, sink);

            public UniTask<ItemRow> CheatStackAsync(
                long userId, int itemNo, long amount, FS1.Cms.ICmsProvider cms,
                TrackUpsertData trackUpsert = null, int? newUserLevel = null) =>
                inner.CheatStackAsync(userId, itemNo, amount, cms, trackUpsert, newUserLevel);

            public UniTask CheatDelUniqueAsync(long userId, long itemId) =>
                inner.CheatDelUniqueAsync(userId, itemId);

            public List<ItemRow> GrantAttachments(
                SQLite.SQLiteConnection conn, long userId,
                IReadOnlyDictionary<int, long> grants, FS1.Cms.ICmsProvider cms,
                GrantSideEffects sink = null) =>
                inner.GrantAttachments(conn, userId, grants, cms, sink);

            public void SeedDefaults(
                SQLite.SQLiteConnection conn, long userId, List<FS1.Cms.CmsDefaultItemRow> rows)
            {
                throw new Exception(
                    "ThrowingSeedItemDatabase.SeedDefaults: intentional mid-composite failure " +
                    "(atomicity-guard test).");
            }
        }

        // A fake ILocalCrewDatabase whose conn-taking SeedDefaults THROWS, used by the
        // atomicity-guard test to force a mid-composite failure on the LAST seed. The read
        // method throws too — it is never exercised by that test (no load runs on a create that
        // fails). No SQLite is touched, so this fake is also pool-safe.
        private sealed class ThrowingCrewDatabase : ILocalCrewDatabase
        {
            public UniTask<List<FS1.Backend.Local.CrewRow>> GetActiveSaveCrewRowsAsync()
            {
                throw new NotImplementedException();
            }

            public void SeedDefaults(
                SQLite.SQLiteConnection conn, long userId, List<FS1.Cms.CmsDefaultItemRow> itemRows)
            {
                throw new Exception(
                    "ThrowingCrewDatabase.SeedDefaults: intentional mid-composite failure " +
                    "(atomicity-guard test).");
            }

            public void UpdateAssignments(
                SQLite.SQLiteConnection conn, long userId,
                IReadOnlyList<FS1.Backend.Local.CrewAssignChange> changes)
            {
                throw new NotImplementedException();
            }

            public UniTask UpdateAssignmentsAsync(
                long userId, IReadOnlyList<FS1.Backend.Local.CrewAssignChange> changes)
            {
                throw new NotImplementedException();
            }
        }

        // Opens our OWN keyed raw (synchronous) connection to the test DB, mirroring
        // LocalBackend.OpenKeyedAsync: same flags, storeDateTimeAsTicks:false, and the
        // public PBKDF2-derived 32-byte key. Used only for white-box assertions and
        // bulk seeding; the caller must ResetPool() first so the file is unlocked.
        private static SQLite.SQLiteConnection OpenRaw()
        {
            return OpenRaw(TestSteamId);
        }

        // SteamID-parameterized overload so the atomicity-guard test can inspect its DEDICATED
        // DB file (the key is per-SteamID, so the connection string must key off the same id).
        private static SQLite.SQLiteConnection OpenRaw(ulong steamId)
        {
            // Backend default (editor) mode is plaintext (see LocalBackend.encrypt), so white-box inspection opens the same unencrypted .editor.db with no key.
            var connString = new SQLite.SQLiteConnectionString(
                TestDbPath(steamId),
                SQLite.SQLiteOpenFlags.Create | SQLite.SQLiteOpenFlags.ReadWrite | SQLite.SQLiteOpenFlags.FullMutex,
                storeDateTimeAsTicks: false,
                key: null);
            return new SQLite.SQLiteConnection(connString);
        }

        private static string TestDbPath()
        {
            return TestDbPath(TestSteamId);
        }

        private static string TestDbPath(ulong steamId)
        {
            return System.IO.Path.Combine(
                Application.persistentDataPath, $"LocalBackend_{steamId}.editor.db");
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
