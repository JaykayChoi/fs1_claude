#if FS1_INCLUDE_LOCALBACKEND
using System;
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
    // Phase 7 Tier A — save-file encryption + resilience (cheat-defense) white-box
    // verification.
    //
    // Subject under test: the encrypted-at-rest guarantee of the Steam save layer
    // (FS1.Backend.Local.LocalBackend + SaveKeyDerivation) and its rolling
    // last-known-good .bak restore path. These tests open the on-disk database
    // through our OWN keyed raw SQLite.SQLiteConnection (the public
    // SaveKeyDerivation.DeriveKey gives the same 32-byte PBKDF2 key the production
    // OpenKeyedAsync uses), and inspect the raw file bytes directly.
    //
    // Coverage:
    //   - Round-trip: EnsureOpenAsync + CreateNew, ResetPool, re-open a raw keyed
    //     connection and read COUNT(*) FROM users == 1.
    //   - On-disk non-plaintext: the first 16 bytes of the .db are NOT the SQLite
    //     "SQLite format 3\0" magic header (the page is encrypted).
    //   - Wrong key: opening a raw connection with a deliberately wrong 32-byte key
    //     and reading page 1 throws (key validation fails on the schema read).
    //   - Restore (behavioral): after a created save (a verified .bak exists),
    //     corrupt the main DB header bytes, then open a FRESH LocalBackend instance
    //     for the same id — its EnsureOpenAsync restore path must rebuild from the
    //     .bak so the save COUNT is preserved (not wiped). A fresh instance is
    //     required because EnsureOpenAsync early-returns on an already-open handle
    //     for the same steamId (intended idempotency), so the same instance could
    //     never re-trigger the restore.
    //
    // Encryption mode: builds the backend via LocalBackend.CreateEncryptingWithKeyForTest
    // with a FIXED 32-byte raw key (FixedTestKey), so the real SQLCipher open/restore runs
    // even though the editor default is now plaintext (see LocalBackend.encrypt) — and at
    // near-zero cost, since a raw byte[] key skips the 100k-iteration PBKDF2. This is the
    // KEPT encrypted-path parity suite — do NOT switch it to the default plaintext ctor, or
    // the on-disk-non-plaintext / wrong-key / restore assertions below would silently stop
    // testing encryption. The raw white-box opens use the SAME FixedTestKey.
    //
    // 실행: 유니티 메뉴 "FS1/Test/Run SaveEncryption Tests" 또는
    //   unity-cli exec "FS1.Editor.Diagnostics.RunSaveEncryptionTests.RunAllTests();"
    public static class RunSaveEncryptionTests
    {
        private const ulong TestSteamId = 1234567890123456UL;
        private const string ResultKey = "FS1.Test.RunSaveEncryptionTests.Result";

        // A fixed 32-byte raw SQLCipher key for these encrypted-path tests. Passing a raw
        // byte[] key (instead of SaveKeyDerivation) skips the 100k-iteration PBKDF2 cost
        // while still exercising the genuine AES open/restore — sqlite-net treats a byte[]
        // key as a SQLCipher raw key. Deterministic so a re-opened / restored file
        // decrypts identically. The backend (via CreateEncryptingWithKeyForTest) and the
        // raw white-box opens both use THIS key, so the two sides always agree.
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

        // The plaintext SQLite file magic. An UNENCRYPTED sqlite db begins with
        // these 16 bytes ("SQLite format 3\0"); an encrypted db must NOT.
        private static readonly byte[] SqliteMagic =
        {
            0x53, 0x51, 0x4C, 0x69, 0x74, 0x65, 0x20, 0x66,
            0x6F, 0x72, 0x6D, 0x61, 0x74, 0x20, 0x33, 0x00,
        };

        [MenuItem("FS1/Test/Run SaveEncryption Tests")]
        public static void RunAllTests()
        {
            RunAllTestsAsync().Forget();
        }

        private static async UniTaskVoid RunAllTestsAsync()
        {
            Debug.Log("=== SaveEncryption 테스트 시작 ===");
            int passed = 0;
            int failed = 0;

            // Clear any prior result so a poll-based driver can never read a stale
            // value from a previous run before this async pass writes the new one.
            PlayerPrefs.DeleteKey(ResultKey);

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            await Run("Round-trip: keyed 재오픈으로 save COUNT==1 읽힘",
                TestKeyedRoundTrip, v => passed += v, e => failed += e);

            await Run("On-disk 비평문: 파일 첫 16바이트가 SQLite magic 아님",
                TestOnDiskNotPlaintext, v => passed += v, e => failed += e);

            await Run("Wrong key: 잘못된 키로 열고 읽으면 throw",
                TestWrongKeyThrows, v => passed += v, e => failed += e);

            await Run("Restore: 손상된 main DB → fresh instance 가 .bak 에서 복구 (COUNT 보존)",
                TestRestoreFromBackup, v => passed += v, e => failed += e);

            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            string summary = $"=== SaveEncryption 테스트 완료: {passed} passed, {failed} failed ===";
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

        private static async UniTask TestKeyedRoundTrip()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            var backend = LocalBackendImpl.CreateEncryptingWithKeyForTest(_ => FixedTestKey);
            var clock = new GameClock();
            var saveBackend = new LocalSaveBackend(backend, clock, new FS1.Cms.CmsProvider(), NewSaveDb(backend));

            clock.UpdateFromServerSec(1_700_000_000L);
            NewSaveResult created = await saveBackend.CreateNewSaveAsync(TestSteamId, CancellationToken.None);
            if (!created.IsSuccess)
            {
                throw new Exception($"create failed: {created.Error}");
            }

            // Release the async pool so the file is unlocked, then re-open with our
            // own keyed connection (same derived key) and read the row back.
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw(FixedTestKey))
            {
                int count = raw.ExecuteScalar<int>("SELECT COUNT(*) FROM users");
                if (count != 1)
                {
                    throw new Exception($"keyed re-open COUNT={count}, want 1");
                }
            }
        }

        private static async UniTask TestOnDiskNotPlaintext()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            var backend = LocalBackendImpl.CreateEncryptingWithKeyForTest(_ => FixedTestKey);
            var clock = new GameClock();
            var saveBackend = new LocalSaveBackend(backend, clock, new FS1.Cms.CmsProvider(), NewSaveDb(backend));

            clock.UpdateFromServerSec(1_700_000_000L);
            await saveBackend.CreateNewSaveAsync(TestSteamId, CancellationToken.None);

            // Release handles so the file is fully flushed and readable as bytes.
            // Drain first: a still-running background write touching the file while we
            // read its raw bytes is the exact native use-after-free surface.
            await LocalBackendTestSupport.DrainAndResetPoolAsync();

            byte[] header = ReadFileHeader(TestDbPath(), 16);
            if (header == null || header.Length < 16)
            {
                throw new Exception("could not read 16-byte DB header");
            }

            bool isPlaintext = true;
            for (int i = 0; i < 16; i++)
            {
                if (header[i] != SqliteMagic[i])
                {
                    isPlaintext = false;
                    break;
                }
            }
            if (isPlaintext)
            {
                throw new Exception("DB header IS the plaintext 'SQLite format 3' magic — file is NOT encrypted");
            }
        }

        private static async UniTask TestWrongKeyThrows()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            var backend = LocalBackendImpl.CreateEncryptingWithKeyForTest(_ => FixedTestKey);
            var clock = new GameClock();
            var saveBackend = new LocalSaveBackend(backend, clock, new FS1.Cms.CmsProvider(), NewSaveDb(backend));

            clock.UpdateFromServerSec(1_700_000_000L);
            await saveBackend.CreateNewSaveAsync(TestSteamId, CancellationToken.None);

            await LocalBackendTestSupport.DrainAndResetPoolAsync();

            // A deliberately wrong 32-byte key. The keyed open itself is lazy — the
            // failure surfaces on the first page-1 read (the schema decrypt), so we
            // execute a sqlite_master read to force it, exactly as OpenKeyedAsync does.
            byte[] wrongKey = new byte[32];
            for (int i = 0; i < wrongKey.Length; i++)
            {
                wrongKey[i] = 0xAB;
            }

            bool threw = false;
            try
            {
                using (var raw = OpenRaw(wrongKey))
                {
                    raw.ExecuteScalar<int>("SELECT count(*) FROM sqlite_master;");
                }
            }
            catch (Exception)
            {
                // Wrong key → "file is not a database" / decrypt failure. Any throw
                // here is the expected cheat-defense behavior.
                threw = true;
            }

            if (!threw)
            {
                throw new Exception("reading the encrypted DB with a WRONG key did not throw");
            }
        }

        private static async UniTask TestRestoreFromBackup()
        {
            await LocalBackendTestSupport.CleanupTestDbFilesAsync(TestSteamId);

            // --- Session A: create a save. CreateNewSaveAsync refreshes the rolling
            // last-known-good .bak right after its commit, so a verified backup now
            // exists alongside the main DB.
            var backendA = LocalBackendImpl.CreateEncryptingWithKeyForTest(_ => FixedTestKey);
            var clock = new GameClock();
            var saveBackendA = new LocalSaveBackend(backendA, clock, new FS1.Cms.CmsProvider(), NewSaveDb(backendA));

            clock.UpdateFromServerSec(1_700_000_000L);
            NewSaveResult created = await saveBackendA.CreateNewSaveAsync(TestSteamId, CancellationToken.None);
            if (!created.IsSuccess)
            {
                throw new Exception($"session A create failed: {created.Error}");
            }

            // Release all handles so the main file is unlocked for byte tampering.
            // Drain first: we WRITE the file's header below (CorruptFileHeader), so a
            // background write still touching it would be the worst-case race.
            await LocalBackendTestSupport.DrainAndResetPoolAsync();

            string dbPath = TestDbPath();
            string bakPath = dbPath + ".bak";
            if (!System.IO.File.Exists(bakPath))
            {
                throw new Exception("no .bak was written after CreateNew — cannot test restore");
            }

            // Corrupt the main DB's first 16 bytes (the SQLCipher salt / header).
            // Trashing the salt makes the keyed open's page-1 decrypt fail reliably,
            // which is what drives EnsureOpenAsync down the restore-from-.bak path.
            // -wal/-shm sidecars are removed so the corrupt header is what's opened.
            CorruptFileHeader(dbPath, 16);
            if (System.IO.File.Exists(dbPath + "-wal"))
            {
                System.IO.File.Delete(dbPath + "-wal");
            }
            if (System.IO.File.Exists(dbPath + "-shm"))
            {
                System.IO.File.Delete(dbPath + "-shm");
            }

            // --- Session B: a FRESH LocalBackend instance. EnsureOpenAsync on the
            // same id early-returns on an already-open handle, so the restore can
            // only be exercised by a new instance that has nothing cached. Its open
            // must detect the corrupt main file and restore from the verified .bak.
            var backendB = LocalBackendImpl.CreateEncryptingWithKeyForTest(_ => FixedTestKey);
            await backendB.EnsureOpenAsync(TestSteamId);

            // Release the backend's handle so we can raw-read the restored file.
            await LocalBackendTestSupport.DrainAndResetPoolAsync();
            using (var raw = OpenRaw(FixedTestKey))
            {
                int count = raw.ExecuteScalar<int>("SELECT COUNT(*) FROM users");
                if (count != 1)
                {
                    throw new Exception(
                        $"after corrupt+reopen, save COUNT={count}, want 1 " +
                        "(restore from .bak should have preserved the save, not wiped it)");
                }
            }
        }

        // --- Helpers ---

        // Opens our OWN keyed raw (synchronous) connection to the test DB with the
        // given 32-byte key, mirroring LocalBackend.OpenKeyedAsync's flags and
        // storeDateTimeAsTicks:false. Caller must ResetPool() first to unlock the file.
        private static SQLite.SQLiteConnection OpenRaw(byte[] key)
        {
            var connString = new SQLite.SQLiteConnectionString(
                TestDbPath(),
                SQLite.SQLiteOpenFlags.Create | SQLite.SQLiteOpenFlags.ReadWrite | SQLite.SQLiteOpenFlags.FullMutex,
                storeDateTimeAsTicks: false,
                key: key);
            return new SQLite.SQLiteConnection(connString);
        }

        private static byte[] ReadFileHeader(string path, int count)
        {
            if (!System.IO.File.Exists(path))
            {
                return null;
            }
            using (var fs = new System.IO.FileStream(
                path, System.IO.FileMode.Open, System.IO.FileAccess.Read, System.IO.FileShare.ReadWrite))
            {
                byte[] buffer = new byte[count];
                int read = fs.Read(buffer, 0, count);
                if (read < count)
                {
                    byte[] trimmed = new byte[read];
                    Array.Copy(buffer, trimmed, read);
                    return trimmed;
                }
                return buffer;
            }
        }

        // Overwrites the first `count` bytes of the file with 0xFF so the encrypted
        // page-1 header (SQLCipher salt) becomes undecryptable.
        private static void CorruptFileHeader(string path, int count)
        {
            using (var fs = new System.IO.FileStream(
                path, System.IO.FileMode.Open, System.IO.FileAccess.ReadWrite, System.IO.FileShare.None))
            {
                byte[] garbage = new byte[count];
                for (int i = 0; i < count; i++)
                {
                    garbage[i] = 0xFF;
                }
                fs.Seek(0, System.IO.SeekOrigin.Begin);
                fs.Write(garbage, 0, count);
                fs.Flush();
            }
        }

        private static string TestDbPath()
        {
            return System.IO.Path.Combine(
                Application.persistentDataPath, $"LocalBackend_{TestSteamId}.db");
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
