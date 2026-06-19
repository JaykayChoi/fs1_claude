#if FS1_INCLUDE_LOCALBACKEND
using System.IO;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace FS1.Editor.Diagnostics
{
    // Shared quiescence helpers for the LocalBackend editor test runners.
    //
    // Why this exists: sqlite-net's SQLiteAsyncConnection runs every write on a
    // background Task against a GLOBAL static connection pool. The runners share
    // that pool. A bare SQLite.SQLiteAsyncConnection.ResetPool() (or a File.Delete)
    // can free / touch the pooled native connection WHILE a background WriteAsync
    // (schema CREATE TABLE, or the post-open rolling .bak refresh, both fire-and-
    // forget) is still using it → native use-after-free → editor process crash
    // (observed: access violation in SQLite.SQLite3:Changes on a ThreadPool worker
    // via SQLiteAsyncConnection.ExecuteAsync→WriteAsync). The runtime path is
    // serialized by a SemaphoreSlim and is NOT affected; only this rapid open/
    // reset/delete test harness hits the race.
    //
    // The fix is a deterministic-enough quiescence barrier: drain the background
    // task queue to a quiet point BEFORE resetting the pool or deleting files, and
    // make deletes resilient to a just-closed handle the OS has not released yet.
    internal static class LocalBackendTestSupport
    {
        // Drains sqlite-net's background async task queue to a quiescent point, THEN
        // resets the shared static pool. Always call this instead of a bare
        // SQLite.SQLiteAsyncConnection.ResetPool() in the test runners.
        public static async UniTask DrainAndResetPoolAsync()
        {
            // Flush sqlite-net's background async task queue before touching the shared
            // static pool. A bare ResetPool() can free a native connection a still-running
            // WriteAsync is using → native crash. Hop to the thread pool and back, yield a
            // couple of player-loop turns, and give trailing native closes time to settle.
            await UniTask.SwitchToThreadPool();
            await UniTask.SwitchToMainThread();
            await UniTask.Yield();
            await UniTask.Yield();
            await UniTask.Delay(150);
            SQLite.SQLiteAsyncConnection.ResetPool();
            await UniTask.Delay(50); // let the OS release file handles before any delete
        }

        // Drains + resets the pool, then deletes the TEST DB and its sidecars for the
        // given test SteamID. Each delete is retried briefly because a just-closed
        // native handle may linger; a file that still cannot be deleted is logged, never
        // thrown — a leftover test file must not fail the suite. Only ever touches the
        // TEST id's files.
        //
        // Cleans BOTH on-disk variants the backend can produce: the encrypted
        // "LocalBackend_{id}.db" (player builds + the encrypted-path parity runners that
        // construct LocalBackend with encrypt:true) AND the plaintext
        // "LocalBackend_{id}.editor.db" (the default editor/test mode), plus each one's
        // .bak / .premig snapshots and -wal / -shm sidecars. Wiping both means a runner
        // started in either mode never inherits a stale file the other mode left behind.
        public static async UniTask CleanupTestDbFilesAsync(ulong testSteamId)
        {
            await DrainAndResetPoolAsync();

            // Compute the paths AFTER the drain: DrainAndResetPoolAsync resumes on the
            // main thread, so Application.persistentDataPath is safe to read here.
            string encrypted = Path.Combine(
                Application.persistentDataPath, $"LocalBackend_{testSteamId}.db");
            string plaintext = Path.Combine(
                Application.persistentDataPath, $"LocalBackend_{testSteamId}.editor.db");
            string[] paths =
            {
                encrypted, encrypted + ".bak", encrypted + ".premig",
                encrypted + "-wal", encrypted + "-shm",
                plaintext, plaintext + ".bak", plaintext + ".premig",
                plaintext + "-wal", plaintext + "-shm",
            };
            foreach (string path in paths)
            {
                await DeleteWithRetryAsync(path);
            }
        }

        // Deletes a single file, retrying a few times if the OS still holds the handle
        // (a connection closed milliseconds ago can keep the file locked). Swallows the
        // final failure with a warning so a stuck leftover never fails the test suite.
        private static async UniTask DeleteWithRetryAsync(string path)
        {
            const int maxAttempts = 5;
            for (int attempt = 1; attempt <= maxAttempts; attempt++)
            {
                try
                {
                    if (File.Exists(path))
                    {
                        File.Delete(path);
                    }
                    return;
                }
                catch (IOException) when (attempt < maxAttempts)
                {
                    await UniTask.Delay(50);
                }
                catch (System.UnauthorizedAccessException) when (attempt < maxAttempts)
                {
                    await UniTask.Delay(50);
                }
                catch (System.Exception e)
                {
                    Debug.LogWarning(
                        $"[LocalBackendTestSupport] could not delete test file '{path}' " +
                        $"after {attempt} attempt(s): {e.Message}");
                    return;
                }
            }
        }
    }
}
#endif
