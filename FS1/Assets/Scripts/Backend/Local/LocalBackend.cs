#if FS1_INCLUDE_LOCALBACKEND
using Cysharp.Threading.Tasks;
using FS1.Models.Application;
using FS1.Backend;
using SQLite;
using UnityEngine;
using FS1.Backend.Dto;

namespace FS1.Backend.Local
{
    // Sealed plain C# class (NOT MonoBehaviour) that owns the SQLite connection
    // and implements IReadOnlyActiveSaveContext.
    //
    // Responsibilities:
    //   1. Lazily opens an ENCRYPTED SQLiteAsyncConnection at a per-Steam-user path
    //      Application.persistentDataPath + "/LocalBackend_{steamId}.db", keyed with
    //      a 32-byte SQLCipher key derived from the SteamID (see SaveKeyDerivation).
    //      The open is DEFERRED to EnsureOpenAsync(steamId) because the SteamID is
    //      only known asynchronously at login (ISteamIdProvider.GetSteamIdAsync),
    //      after this object is constructed by the DI container.
    //   2. Creates the save_files and save_state tables idempotently via EnsureSchemaAsync.
    //   3. Exposes the active save context triple (SteamId, SaveId, OwnerId) that
    //      LocalSaveBackend sets after a successful CreateNew/Load operation and
    //      LocalAuthBackend reads before authentication.
    //
    // Why per-user PATH (not a single shared LocalBackend.db):
    //   The encryption key is per-SteamID. A single shared file keyed by user A's
    //   key would be silently unreadable when user B logs in on the same machine
    //   (wrong-key open fails). A per-user file sidesteps that entirely and also
    //   maps cleanly onto future Steam Cloud sync (one file per account). Two Steam
    //   users sharing a PC therefore get two independent encrypted databases.
    //
    // Why DEFERRED open (ctor opens nothing):
    //   The SQLCipher key derives from the SteamID, which is resolved async at
    //   login — long after the DI container constructs this singleton. An eager
    //   ctor-open could only produce an UNKEYED (plaintext) connection at the wrong
    //   path. Instead the ctor holds null and the first steamId-bearing operation
    //   calls EnsureOpenAsync, which derives the key and opens the keyed connection.
    //
    // Registration (Phase 4 DI wiring — deferred):
    //   builder.Register<LocalBackend>(Lifetime.Singleton)
    //       .As<IReadOnlyActiveSaveContext>()
    //       .AsSelf();
    //
    // Design notes:
    //   - The ctor stores nothing and opens nothing (DI_GUIDE Rule 3 — no async
    //     side-effects in constructors of DI-resolved types). Callers MUST call
    //     EnsureOpenAsync(steamId) before the first DB access; the Db getter throws
    //     loudly if accessed before then so a mis-ordered caller fails fast rather
    //     than silently operating on an unopened (or wrong-user) database.
    //   - SaveContext_CharacterName is intentionally absent: caching it here would
    //     duplicate save_files.character_name and violate single-source-of-truth.
    //     LocalAuthBackend resolves the nickname by querying save_files via
    //     LocalSaveBackend.LoadSaveAsync at auth time (Phase 4).
    //   - owner_id is stored as uint to match AccountId(uint) / UserId(uint) ctors
    //     in Cms/Id.cs:16,59. SQLite stores it as INTEGER; sqlite-net round-trips
    //     uint correctly as a positive integer value.
    public sealed class LocalBackend : IReadOnlyActiveSaveContext
    {
        // ------------------------------------------------------------------ //
        //  Schema version — bump when a migration is needed (Phase follow-up).
        // ------------------------------------------------------------------ //
        public const int CurrentSaveVersion = 1;

        // Empty blob used for new saves until real state serialization lands.
        // Stored as BLOB in save_state; loading code treats zero-length as "no
        // gameplay state yet" and applies defaults (Phase 4 follow-up).
        public static readonly byte[] InitialSaveBlob = new byte[0];

        // ------------------------------------------------------------------ //
        //  IReadOnlyActiveSaveContext implementation
        // ------------------------------------------------------------------ //

        // Steam user ID of the currently active session; null before a save is
        // selected (Continue / New Game / Load Game flow in LoginView).
        public ulong? ActiveSteamId { get; private set; }

        // Save file GUID identifying the active row in save_files / save_state;
        // null before a save is selected.
        public SaveId? ActiveSaveId { get; private set; }

        // In-game account owner ID (uint matches AccountId(uint) ctor); null
        // before a save is selected.
        public uint? ActiveOwnerId { get; private set; }

        // True when all three context values are non-null — the precondition
        // that LocalAuthBackend checks before constructing the synthesized Login.
        public bool HasActiveContext =>
            ActiveSteamId.HasValue && ActiveSaveId.HasValue && ActiveOwnerId.HasValue;

        // ------------------------------------------------------------------ //
        //  SQLite connection (shared across LocalSaveBackend and future backends)
        // ------------------------------------------------------------------ //

        // Backing connection. Null until EnsureOpenAsync(steamId) opens a keyed
        // connection. Recreated when the active Steam user changes (user switch on
        // the same machine).
        private SQLiteAsyncConnection db;

        // SteamID the current `db` connection was keyed/opened for. Used by
        // EnsureOpenAsync to make the open idempotent and to detect user switches.
        // Null whenever `db` is null.
        private ulong? openedSteamId;

        // Serializes EnsureOpenAsync so concurrent callers cannot race the shared
        // `db` / `openedSteamId` fields. EnsureOpenAsync performs a check-then-open
        // sequence with multiple awaits in between (PBKDF2 key derivation, keyed
        // open, integrity verify, wal_checkpoint, COUNT(*)). Without this gate a
        // concurrent user-switch could null `db` mid-flight — e.g. OnSteamModeEntered
        // fires UpdateContinueButtonVisibilityAsync(...).Forget() exactly when the
        // user can also click Continue / New Game — so a continuation that captured a
        // now-stale view of the fields would NRE on the next `db.ExecuteScalarAsync`.
        // The gate makes the whole check-and-open atomic: concurrent callers queue on
        // WaitAsync and observe a settled, consistent connection state. NOT reentrant
        // (SemaphoreSlim(1,1)) — EnsureOpenAsync therefore must never re-acquire it on
        // a nested call; BackupVerifiedAsync (called from inside EnsureOpenAsync while
        // the gate is held) deliberately does NOT take the gate. The steamId-less
        // LocalSaveBackend paths never call back into a still-held gate either: any
        // EnsureOpenAsync they trigger is a separate top-level acquisition.
        // Fully-qualified because this file intentionally carries no `using System;`.
        private readonly System.Threading.SemaphoreSlim openGate =
            new System.Threading.SemaphoreSlim(1, 1);

        // Exposed as internal so LocalSaveBackend can perform SQL operations on the
        // same connection without another open handle. THROWS if accessed before
        // EnsureOpenAsync has opened the connection — a deliberate fail-fast so the
        // steamId-less callers (LoadSaveAsync / DeleteSaveAsync / AutoSaveAsync) that
        // assume a prior List/Create opened the DB blow up loudly if that ordering
        // assumption is ever violated, rather than silently no-opping.
        internal SQLiteAsyncConnection Db
        {
            get
            {
                if (db == null)
                {
                    throw new System.InvalidOperationException(
                        "EnsureOpenAsync must be called before DB access");
                }
                return db;
            }
        }

        // The SteamID whose DB is CURRENTLY OPEN. This is the authoritative owner of
        // "which database is the live connection" — distinct from ActiveSteamId,
        // which tracks the selected SAVE CONTEXT and can lag behind after a
        // same-machine account switch. The steamId-less LocalSaveBackend paths
        // (Load / Delete / AutoSave) must reason about the open DB through THIS, not
        // ActiveSteamId: ListSavesAsync opens the DB (sets openedSteamId) without
        // setting active context, so trusting ActiveSteamId there could re-open the
        // PREVIOUS user's DB and surface NotFound / resurrect a just-deleted save.
        // Null whenever `db` is null.
        internal ulong? OpenedSteamId => openedSteamId;

        // ------------------------------------------------------------------ //
        //  Constructor — NO connection, NO async side-effects
        // ------------------------------------------------------------------ //

        // The connection is NOT opened here: the SQLCipher key derives from the
        // SteamID which is only known async at login, after DI constructs this
        // singleton. EnsureOpenAsync(steamId) performs the deferred keyed open.
        public LocalBackend()
        {
        }

        // ------------------------------------------------------------------ //
        //  Deferred keyed open — call before first DB access for a Steam user
        // ------------------------------------------------------------------ //

        // Builds the per-user encrypted DB path. Each Steam user gets an isolated
        // file because the encryption key is per-SteamID (see class doc).
        private static string PathForSteam(ulong steamId)
        {
            return System.IO.Path.Combine(
                Application.persistentDataPath, $"LocalBackend_{steamId}.db");
        }

        // Builds the per-user rolling last-known-good BACKUP path
        // (LocalBackend_{steamId}.db.bak). This is a raw byte copy of the
        // ENCRYPTED main DB taken only after VerifyIntegrityAsync passes, so it
        // is openable with the SAME derived key as the main file (Phase 8b
        // resilience). Sitting next to the main file means a future Steam Cloud
        // sync rule can choose to sync or skip it explicitly.
        private static string BakPathForSteam(ulong steamId)
        {
            return PathForSteam(steamId) + ".bak";
        }

        // Idempotently opens the encrypted connection for `steamId` and ensures the
        // schema exists. Safe to call on every steamId-bearing operation.
        //
        // Behavior:
        //   - Already open for the same user        → no-op (cheap re-entry).
        //   - Open for a DIFFERENT user             → close + reopen (user switch).
        //   - First open / open after switch        → derive key off-thread, open
        //                                              keyed, enable FKs, run schema.
        //   - First keyed access fails (legacy
        //     plaintext file from Phases 1–5, or a
        //     wrong-format / unreadable file)       → degrade once: reset pool,
        //                                              delete the offending per-user
        //                                              file, recreate fresh keyed.
        //
        // CONCURRENCY: the whole check-and-open is serialized behind `openGate`
        // (SemaphoreSlim(1,1)). EnsureOpenAsync interleaves many awaits between the
        // `db == null` check and the field assignment (off-thread PBKDF2 key
        // derivation, keyed open, integrity verify, wal_checkpoint, tail COUNT(*)),
        // and it is genuinely reachable concurrently: OnSteamModeEntered fires
        // UpdateContinueButtonVisibilityAsync(...).Forget() at the same moment the
        // user can click Continue / New Game. Without the gate, a concurrent
        // user-switch continuation could null `db` mid-flight and a parallel
        // caller's `db.ExecuteScalarAsync(...)` would NRE. Holding the gate makes
        // concurrent callers queue and observe one settled connection instead of
        // racing the shared `db` / `openedSteamId` fields. The non-reentrant gate is
        // released in `finally`; the inner BackupVerifiedAsync call (~line below)
        // intentionally does NOT re-take it (SemaphoreSlim is not reentrant).
        public async UniTask EnsureOpenAsync(ulong steamId)
        {
            // WaitAsync awaits the gate without blocking the thread (UniTask-friendly:
            // a System.Threading.Tasks.Task await is acceptable here, same as the
            // sanctioned thread-pool hop for PBKDF2). All field reads/writes below run
            // under the gate so the fast-path check and the open are atomic.
            await openGate.WaitAsync();
            try
            {
                await EnsureOpenLockedAsync(steamId);
            }
            finally
            {
                openGate.Release();
            }
        }

        // Body of EnsureOpenAsync, run while `openGate` is held. Split out so the gate
        // acquire/release lives in one place and the open logic reads top-to-bottom.
        // MUST NOT be called without holding `openGate`.
        private async UniTask EnsureOpenLockedAsync(ulong steamId)
        {
            // Fast path: connection already open for this exact user. Inside the gate
            // this is authoritative — no concurrent caller can null `db` between this
            // check and a subsequent access.
            if (db != null && openedSteamId == steamId)
            {
                return;
            }

            // User switch on the same machine: tear down the previous user's
            // connection before opening the new one. ResetPool() (sync, void) is
            // preferred over CloseAsync() — the latter returns a System.Threading
            // .Tasks.Task (disallowed by the UniTask-only convention) and we only
            // ever hold ONE open DB at a time, so resetting the whole pool is fine.
            if (db != null && openedSteamId != steamId)
            {
                SQLiteAsyncConnection.ResetPool();
                db = null;
                openedSteamId = null;

                // The previous user's save context must not survive into the new
                // user's session. ListSavesAsync opens a DB without setting active
                // context, so a stale ActiveSteamId here would let the steamId-less
                // paths reason about the wrong user. Clear it on every switch.
                ClearActiveContext();
            }

            // Derive the 32-byte SQLCipher key OFF the main thread: PBKDF2 runs
            // 100k HMAC-SHA256 rounds (CPU-bound) and this happens at a
            // user-visible login moment, so we must not hitch the UI. This is the
            // one sanctioned System.Threading.Tasks use in game code (a CPU-bound
            // thread-pool hop), bridged back to UniTask by RunOnThreadPool.
            byte[] key = await UniTask.RunOnThreadPool(() => SaveKeyDerivation.DeriveKey(steamId));

            string dbPath = PathForSteam(steamId);

            // Phase 8b resilience design — why "live row-writes + verified .bak
            // snapshot" REPLACES the plan's literal "temp-DB → atomic swap":
            //   The original plan assumed each save produced a whole-file DB image
            //   that could be written to a temp path and renamed over the main file
            //   in one atomic step. That model does not fit Phase 8a's reality: we
            //   hold ONE long-lived keyed SQLiteAsyncConnection and persist through
            //   transactional ROW writes (LocalSaveBackend.RunInTransactionAsync),
            //   not by replacing the file. SQLite's own WAL + transaction durability
            //   already makes each committed row-write crash-consistent, so a
            //   file-level swap would add nothing there. What that durability does
            //   NOT cover is silent on-disk PAGE corruption (bad sector, half-synced
            //   file, external tampering): the engine can still open the file and
            //   then trip much later. So the resilience we add instead is:
            //     (1) verify integrity + structural sanity on every open, and
            //     (2) keep a rolling LAST-KNOWN-GOOD .bak snapshot taken ONLY after
            //         that verification passes, to restore from when a later open
            //         finds the main file unreadable/corrupt.
            //   Honest ceiling: like the key derivation, this is casual-cheat /
            //   bad-sector resilience, not an unbreakable guarantee — an attacker
            //   who can re-derive the key can also forge a "valid" .bak.
            try
            {
                await OpenKeyedAsync(steamId, dbPath, key);

                // Integrity + structural sanity gate. A keyed open can SUCCEED on a
                // file whose deeper pages are corrupt or whose rows are nonsensical;
                // treat that exactly like an open failure so the restore path runs.
                if (!await VerifyIntegrityAsync())
                {
                    throw new System.InvalidOperationException(
                        "VerifyIntegrityAsync reported the database as corrupt or " +
                        "structurally invalid after a successful keyed open.");
                }
            }
            catch (System.Exception e)
            {
                // The main file is unreadable (wrong-key / truncated / not-a-DB) OR
                // it opened but failed integrity/sanity. Try to RECOVER from the
                // rolling last-known-good backup BEFORE destroying anything; only if
                // recovery is impossible do we fall back to a fresh empty DB.
                //
                // NOTE: a legacy plaintext LocalBackend.db (no steamId suffix) from
                // Phases 1–5 is a DIFFERENT filename this code never opens, so it
                // does not reach here; it is simply orphaned on disk.
                string bakPath = BakPathForSteam(steamId);
                bool recovered = false;

                if (System.IO.File.Exists(bakPath))
                {
                    // Restore attempt: copy the verified-good .bak over the main
                    // file and re-open. The .bak is a raw byte copy of the
                    // encrypted DB, so the SAME derived key opens it.
                    Debug.LogWarning(
                        $"[LocalBackend] Keyed open / integrity check failed for " +
                        $"steamId {steamId} at '{dbPath}' ({e.GetType().Name}: " +
                        $"{e.Message}). Attempting restore from last-known-good " +
                        $"backup '{bakPath}'.");

                    try
                    {
                        // Release the pooled handle so the corrupt main file is
                        // unlocked for overwrite, then swap in the backup bytes.
                        SQLiteAsyncConnection.ResetPool();
                        db = null;
                        openedSteamId = null;

                        System.IO.File.Copy(bakPath, dbPath, overwrite: true);

                        // Stale -wal / -shm sidecars belong to the corrupt main file
                        // and would be reapplied on next open, re-corrupting the
                        // freshly restored DB. Delete them so the restored file is
                        // opened standalone.
                        DeleteSidecars(dbPath);

                        // Re-open the restored file and re-verify. A .bak that ALSO
                        // fails (e.g. the disk fault hit both files) must NOT be
                        // trusted — fall through to the fresh path below.
                        await OpenKeyedAsync(steamId, dbPath, key);
                        if (await VerifyIntegrityAsync())
                        {
                            Debug.LogWarning(
                                "[LocalBackend] main DB unreadable/corrupt; restored " +
                                "from last-known-good backup.");
                            recovered = true;
                        }
                    }
                    catch (System.Exception restoreEx)
                    {
                        Debug.LogWarning(
                            $"[LocalBackend] Restore from backup failed for steamId " +
                            $"{steamId} ({restoreEx.GetType().Name}: {restoreEx.Message}). " +
                            "Falling back to a fresh encrypted database.");
                    }
                }

                if (!recovered)
                {
                    // No usable backup. Last resort: discard the main file (and any
                    // unusable backup + sidecars) and recreate a fresh empty keyed
                    // DB. This LOSES the save — log it as an error so the failure is
                    // not silent. Single-shot recovery, NOT a retry loop: if the
                    // recreate also throws the exception propagates rather than
                    // spinning forever.
                    Debug.LogError(
                        $"[LocalBackend] Save for steamId {steamId} at '{dbPath}' " +
                        "could not be recovered (no valid backup). Recreating a fresh " +
                        "encrypted database; previous save data is lost.");

                    // Release the pooled handle so the files are unlocked for delete.
                    SQLiteAsyncConnection.ResetPool();
                    db = null;
                    openedSteamId = null;

                    if (System.IO.File.Exists(dbPath))
                    {
                        System.IO.File.Delete(dbPath);
                    }
                    if (System.IO.File.Exists(bakPath))
                    {
                        System.IO.File.Delete(bakPath);
                    }
                    DeleteSidecars(dbPath);

                    // Recreate fresh. Any exception here is fatal and propagates.
                    await OpenKeyedAsync(steamId, dbPath, key);
                }
            }

            // The connection is now open AND verified (either the original main file
            // or a restored backup). Refresh the rolling last-known-good snapshot,
            // but ONLY when the DB actually holds at least one save row. Two reasons:
            //   * Empty-clobber guard: the fresh-recreate fallback path produces a
            //     valid-but-EMPTY DB; backing that up would overwrite a still-good
            //     .bak with an empty snapshot and destroy the very recovery copy we
            //     just failed to use. Skipping empty DBs keeps the last good .bak.
            //   * The first-open of a brand-new user is also empty; there is nothing
            //     worth snapshotting until CreateNewSaveAsync writes a row (and that
            //     method refreshes the .bak itself right after its commit).
            // This open-time refresh is the path that re-snapshots a RESTORED DB
            // (which has rows) so the next corruption has a current copy.
            int rowCount = await db.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM save_files;");
            if (rowCount > 0)
            {
                await BackupVerifiedAsync(steamId);
            }
        }

        // Deletes the SQLite WAL / SHM sidecar files for dbPath if present. These
        // are written next to the main DB as "{db}-wal" and "{db}-shm". When we
        // overwrite or delete the main file out from under the engine (restore /
        // fresh-recreate), leftover sidecars from the OLD file would be wrongly
        // reapplied on the next open and re-corrupt the database, so they must go.
        private static void DeleteSidecars(string dbPath)
        {
            string wal = dbPath + "-wal";
            string shm = dbPath + "-shm";
            if (System.IO.File.Exists(wal))
            {
                System.IO.File.Delete(wal);
            }
            if (System.IO.File.Exists(shm))
            {
                System.IO.File.Delete(shm);
            }
        }

        // Opens a keyed connection at dbPath, forces a real connection + a
        // per-connection PRAGMA before the schema runs (so a wrong-key/format file
        // surfaces its error HERE, inside the caller's try/catch), then ensures the
        // schema. On success records `openedSteamId` so EnsureOpenAsync is idempotent.
        private async UniTask OpenKeyedAsync(ulong steamId, string dbPath, byte[] key)
        {
            // FullMutex is REQUIRED for the async connection pool (the short
            // non-flags ctor omits it). Create | ReadWrite are the normal
            // open-or-create flags. storeDateTimeAsTicks:false preserves the
            // existing INTEGER unix-timestamp columns. Passing `key` (a 32-byte
            // array) makes the pooled connection auto-run `pragma key = x'<hex>'`
            // on open — that is the SQLCipher activation.
            var connString = new SQLiteConnectionString(
                dbPath,
                SQLiteOpenFlags.Create | SQLiteOpenFlags.ReadWrite | SQLiteOpenFlags.FullMutex,
                storeDateTimeAsTicks: false,
                key: key);

            db = new SQLiteAsyncConnection(connString);

            // KEY-VALIDATION READ — this is the SQLCipher key check, and it must be
            // a statement that actually reads page 1 of the database. Reading
            // sqlite_master forces the engine to decrypt and parse the schema page;
            // if the file is plaintext, wrong-key-encrypted, or corrupt, THIS is
            // where SQLite throws "file is not a database", letting EnsureOpenAsync's
            // catch run the degradation path.
            //
            // IMPORTANT: do NOT rely on `PRAGMA foreign_keys = ON` for this. That
            // pragma is a pure per-connection setting and never touches the file's
            // encrypted pages, so it succeeds even on a bad key — the failure would
            // otherwise be deferred to the first CREATE TABLE inside EnsureSchemaAsync,
            // which (under FullMutex) was observed to wedge rather than throw cleanly.
            await db.ExecuteScalarAsync<int>("SELECT count(*) FROM sqlite_master;");

            // FK enforcement (separate concern from the key check above): makes
            // save_state's ON DELETE CASCADE active for this connection.
            await db.ExecuteAsync("PRAGMA foreign_keys = ON;");

            await EnsureSchemaAsync();

            openedSteamId = steamId;
        }

        // ------------------------------------------------------------------ //
        //  Phase 8b — load-time integrity + structural sanity verification
        // ------------------------------------------------------------------ //

        // Verifies, AFTER a successful keyed open and BEFORE EnsureOpenAsync
        // returns, that the database is both physically sound (no corrupt pages)
        // and structurally sane (its save_files rows obey our invariants). Returns
        // true only when BOTH pass; a false result tells EnsureOpenAsync to run the
        // restore-from-backup path. Never throws for an "unhealthy" verdict — it
        // RETURNS false; it only lets a genuinely unexpected exception propagate.
        //
        // Why this is needed on top of the key-validation read in OpenKeyedAsync:
        //   The `SELECT count(*) FROM sqlite_master` only decrypts and parses page 1
        //   (the schema page). A keyed open can therefore succeed while DEEPER data
        //   pages are corrupt (bad sector, half-synced write, deliberate tamper).
        //   The pragma below walks the actual b-tree pages to catch that.
        private async UniTask<bool> VerifyIntegrityAsync()
        {
            // --- Physical integrity probe -------------------------------------
            // SQLite3 Multiple Ciphers MAY expose `cipher_integrity_check`, which
            // verifies each page's per-page authentication/checksum and returns a
            // ROW PER PROBLEM (an EMPTY result set means healthy). We try it first
            // and gracefully fall back to the always-present `quick_check` (which
            // returns the single text value "ok" on a healthy DB).
            //
            // EMPIRICAL NOTE (this com.gilzoide.sqlite-net build): a healthy
            // cipher_integrity_check prepares a statement with ZERO columns, and
            // sqlite-net's QueryScalars guard throws InvalidOperationException
            // ("QueryScalars should return at least one column") before it can read
            // anything. We therefore cannot consume cipher_integrity_check via the
            // scalar API here at all — the try below ALWAYS throws and we ALWAYS use
            // the quick_check fallback in practice. The try/catch is kept so a future
            // build that emits a real column-bearing result row would light up the
            // cipher path automatically without code changes.
            bool cipherCheckUsed = false;
            System.Collections.Generic.List<string> rows = null;

            try
            {
                rows = await db.QueryScalarsAsync<string>("PRAGMA cipher_integrity_check;");
                cipherCheckUsed = true;
            }
            catch (System.Exception e)
            {
                // "no such pragma" / "unknown" / any rejection of the cipher pragma
                // → this build does not support it. Fall back below. We swallow ONLY
                // to switch pragmas; a corrupt DB surfaces via quick_check's result.
                Debug.Log(
                    "[LocalBackend] cipher_integrity_check unavailable " +
                    $"({e.GetType().Name}: {e.Message}); falling back to quick_check.");
            }

            if (cipherCheckUsed)
            {
                // cipher_integrity_check: healthy == ZERO rows. Any returned row is a
                // reported page problem.
                Debug.Log(
                    "[LocalBackend] integrity verified via PRAGMA cipher_integrity_check " +
                    $"({rows.Count} problem row(s)).");
                if (rows.Count != 0)
                {
                    Debug.LogWarning(
                        "[LocalBackend] cipher_integrity_check reported " +
                        $"{rows.Count} problem(s); first: '{rows[0]}'.");
                    return false;
                }
            }
            else
            {
                // quick_check: healthy == a single row whose text is exactly "ok".
                // (quick_check skips the slow per-index cross-check that full
                // integrity_check does, but still walks every page — enough to catch
                // the corruption this layer targets, and far cheaper at login.)
                rows = await db.QueryScalarsAsync<string>("PRAGMA quick_check;");
                bool ok = rows.Count == 1 && rows[0] == "ok";
                Debug.Log(
                    $"[LocalBackend] integrity verified via PRAGMA quick_check (result: " +
                    $"'{(rows.Count > 0 ? rows[0] : "<empty>")}').");
                if (!ok)
                {
                    Debug.LogWarning(
                        "[LocalBackend] quick_check did not return 'ok'; treating DB as corrupt.");
                    return false;
                }
            }

            // --- Structural sanity check --------------------------------------
            // Physical integrity says the BYTES are intact; this says the DATA makes
            // sense. We only assert invariants that are real THIS session: the save
            // blob is empty (no gameplay values yet), so there is deliberately NO
            // "negative gold" style check — that would assert on a column that does
            // not exist. The save_files invariants we CAN assert:
            //   * playtime_seconds >= 0           (a clock can't run backwards)
            //   * created_at > 0 AND last_played_at > 0  (unix timestamps are set)
            //   * save_status IN ('active','corrupted')  (the only statuses we write)
            //   * active rows have save_version == CurrentSaveVersion
            // A single COUNT of rows that VIOLATE any rule is cheap and definitive:
            // 0 violations == sane. The save_version rule is scoped to active rows so
            // an intentionally quarantined 'corrupted' row (a future migration state)
            // does not by itself fail the whole DB.
            int violations = await db.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM save_files WHERE " +
                "    playtime_seconds < 0 " +
                "    OR created_at <= 0 " +
                "    OR last_played_at <= 0 " +
                "    OR save_status NOT IN ('active', 'corrupted') " +
                "    OR (save_status = 'active' AND save_version != ?);",
                CurrentSaveVersion);

            if (violations != 0)
            {
                Debug.LogWarning(
                    $"[LocalBackend] structural sanity check failed: {violations} " +
                    "save_files row(s) violate an invariant.");
                return false;
            }

            return true;
        }

        // ------------------------------------------------------------------ //
        //  Phase 8b — rolling last-known-good backup snapshot
        // ------------------------------------------------------------------ //

        // Snapshots the CURRENTLY-VERIFIED main DB to its .bak path. Exposed
        // `internal` so LocalSaveBackend can refresh the snapshot AFTER each
        // committed mutation (CreateNew / AutoSave / Delete) — the rolling backup
        // MUST be WRITE-driven, not open-driven: an open-time-only backup can never
        // capture the LAST write of a session (the row is inserted AFTER the open
        // that backed up the empty DB), so a between-session corruption would only
        // ever restore a stale/empty .bak. EnsureOpenAsync also calls this after a
        // verified open (guarded to non-empty DBs) so a restored DB is immediately
        // re-snapshotted. Backup failure is intentionally non-fatal: it is swallowed
        // with a warning because a stale/missing backup only weakens future recovery
        // — it must never break the operation the caller is waiting on.
        internal async UniTask BackupVerifiedAsync(ulong steamId)
        {
            string dbPath = PathForSteam(steamId);
            string bakPath = BakPathForSteam(steamId);

            try
            {
                // Fold the WAL back into the main .db file FIRST. Without this, recent
                // committed rows could still live only in the -wal sidecar, and a raw
                // File.Copy of just the .db would capture a stale image missing them.
                // TRUNCATE checkpoints everything and then zeroes the WAL so the
                // on-disk main file is complete and self-contained.
                //
                // It MUST be run via ExecuteScalarAsync, NOT ExecuteAsync:
                // wal_checkpoint returns a RESULT ROW (busy, log, checkpointed), and
                // sqlite-net's ExecuteNonQuery only accepts a Done step — a returned
                // Row makes it throw the misleading `SQLiteException: not an error`.
                // ExecuteScalar tolerates the row and reads column 0 (the busy flag);
                // a non-zero busy would mean another connection blocked the checkpoint,
                // but we hold the only handle so it is 0 here.
                await db.ExecuteScalarAsync<int>("PRAGMA wal_checkpoint(TRUNCATE);");

                try
                {
                    // Preferred path: copy while the connection stays open. After the
                    // TRUNCATE checkpoint the main file is consistent, and SQLite opens
                    // the file with sharing that normally permits a read-copy.
                    System.IO.File.Copy(dbPath, bakPath, overwrite: true);
                }
                catch (System.IO.IOException)
                {
                    // Sharing-violation fallback: some platforms hold an exclusive
                    // lock that blocks File.Copy while the handle is open. Drop the
                    // pool to release the OS file handle, copy, then transparently
                    // re-open the keyed connection so callers see no state change.
                    byte[] key = await UniTask.RunOnThreadPool(() => SaveKeyDerivation.DeriveKey(steamId));
                    SQLiteAsyncConnection.ResetPool();
                    db = null;
                    openedSteamId = null;

                    System.IO.File.Copy(dbPath, bakPath, overwrite: true);

                    await OpenKeyedAsync(steamId, dbPath, key);
                }
            }
            catch (System.Exception e)
            {
                // Refreshing the safety copy is non-fatal ONLY while the live
                // connection is still healthy. The IOException fallback above drops
                // the pool (db = null) and re-opens; OpenKeyedAsync assigns `db`
                // BEFORE its key-validation read and only sets `openedSteamId` after a
                // fully successful open. So a failure in the fallback's File.Copy or
                // re-open can land here with `db` null (re-open never started) OR with
                // `db` non-null but `openedSteamId` null/stale (re-open assigned the
                // handle then threw). In either of those states the connection is NOT
                // usable, and logging "continuing with the verified main database"
                // would be a lie that defers the failure to the caller's next `Db`
                // access. Only treat this as the benign "stale backup" case when the
                // connection is provably intact (open AND keyed for THIS steamId);
                // otherwise re-throw so the broken connection surfaces here.
                if (db != null && openedSteamId == steamId)
                {
                    Debug.LogWarning(
                        $"[LocalBackend] Failed to refresh last-known-good backup for " +
                        $"steamId {steamId} ({e.GetType().Name}: {e.Message}). " +
                        "Continuing with the verified main database.");
                }
                else
                {
                    Debug.LogError(
                        $"[LocalBackend] Backup refresh for steamId {steamId} failed AND " +
                        $"left the connection closed/half-open ({e.GetType().Name}: " +
                        $"{e.Message}). Re-throwing so the closed connection is not " +
                        "mistaken for a usable database.");
                    throw;
                }
            }
        }

        // ------------------------------------------------------------------ //
        //  Schema initialization — invoked from EnsureOpenAsync after keyed open
        // ------------------------------------------------------------------ //

        // Creates the save_files and save_state tables and the steam_id index if
        // they don't already exist (idempotent — safe to call on every open).
        // Each statement is a separate ExecuteAsync call because sqlite-net's
        // ExecuteAsync runs a single SQL statement. Assumes Db is already open
        // (EnsureOpenAsync sets `db` and forces the connection before calling this).
        //
        // PRAGMA foreign_keys = ON is a per-connection setting. EnsureOpenAsync
        // already ran it once to force the keyed open; re-running it here is
        // idempotent and keeps schema init self-contained.
        public async UniTask EnsureSchemaAsync()
        {
            // save_files: one row per save slot. steam_id links the save to a
            // Steam account; owner_id is the in-game AccountId generated at
            // CreateNew time (uint stored as INTEGER). character_name and
            // settlement_name are nullable and populated in-game (Phase follow-up).
            await Db.ExecuteAsync(
                "CREATE TABLE IF NOT EXISTS save_files (" +
                "    save_id TEXT PRIMARY KEY," +
                "    steam_id INTEGER NOT NULL," +
                "    owner_id INTEGER NOT NULL," +
                "    save_name TEXT NOT NULL," +
                "    character_name TEXT," +
                "    settlement_name TEXT," +
                "    created_at INTEGER NOT NULL," +
                "    last_played_at INTEGER NOT NULL," +
                "    playtime_seconds INTEGER NOT NULL DEFAULT 0," +
                "    save_version INTEGER NOT NULL," +
                "    save_status TEXT NOT NULL DEFAULT 'active'," +
                "    thumbnail_path TEXT" +
                ");"
            );

            // save_state: one row per save_files row. Holds the binary save blob
            // and its schema version. Denormalization of steam_id / owner_id is
            // intentionally omitted — JOIN save_files when those fields are needed.
            // save_version is kept here as the encoding key so migration logic can
            // read it from a single-row lookup without a JOIN.
            // ON DELETE CASCADE keeps save_state clean when save_files rows are removed.
            await Db.ExecuteAsync(
                "CREATE TABLE IF NOT EXISTS save_state (" +
                "    save_id TEXT PRIMARY KEY REFERENCES save_files(save_id) ON DELETE CASCADE," +
                "    save_version INTEGER NOT NULL," +
                "    save_blob BLOB NOT NULL," +
                "    updated_at INTEGER NOT NULL" +
                ");"
            );

            // items: the offline inventory table. Folds the server's merged
            // inventory (items + vaults) into one table keyed on the INSTANCE id
            // (item_id), mirroring the server `items` PK (user_id, item_id) — NOT
            // item_no, which would collapse distinct unique instances. Holds
            // everything except facility-type and crew-type (see ItemTypeEx).
            // amount/lv/opt mirror the L2C Item DTO; opt is a JSON string defaulting
            // to '{}'. FK → save_files CASCADE so deleting a save drops its items.
            await Db.ExecuteAsync(
                "CREATE TABLE IF NOT EXISTS items (" +
                "    save_id TEXT NOT NULL REFERENCES save_files(save_id) ON DELETE CASCADE," +
                "    item_id INTEGER NOT NULL," +
                "    item_no INTEGER NOT NULL," +
                "    amount INTEGER NOT NULL," +
                "    lv INTEGER NOT NULL," +
                "    opt TEXT NOT NULL DEFAULT '{}'," +
                "    save_version INTEGER NOT NULL," +
                "    PRIMARY KEY (save_id, item_id)" +
                ");"
            );

            // Index: scope item loads to the active save_id (the load path's
            // WHERE save_id = ? predicate).
            await Db.ExecuteAsync(
                "CREATE INDEX IF NOT EXISTS idx_items_save_id ON items(save_id);"
            );

            // crews: the offline crew-ownership table. The server `crews` table keys
            // on (user_id, crew_no) — binary ownership with NO per-crew instance id,
            // so the offline mirror uses (save_id, crew_no) as its PK. crew_no is the
            // CMS crew identity/type (CrewNo), not an economy value, so there is no
            // amount/quantity column — a row's mere existence means "owned". Mirrors
            // the L2C Crew DTO (a single CrewNo). FK → save_files CASCADE so deleting
            // a save drops its crews.
            await Db.ExecuteAsync(
                "CREATE TABLE IF NOT EXISTS crews (" +
                "    save_id TEXT NOT NULL REFERENCES save_files(save_id) ON DELETE CASCADE," +
                "    crew_no INTEGER NOT NULL," +
                "    save_version INTEGER NOT NULL," +
                "    PRIMARY KEY (save_id, crew_no)" +
                ");"
            );

            // Index: scope crew loads to the active save_id (the load path's
            // WHERE save_id = ? predicate).
            await Db.ExecuteAsync(
                "CREATE INDEX IF NOT EXISTS idx_crews_save_id ON crews(save_id);"
            );

            // fleets: the offline fleet table. The server `fleets` table keys on
            // (user_id, fleet_idx); the offline mirror uses (save_id, fleet_idx). The
            // 4 position columns (pos_x/pos_y/target_pos_x/target_pos_y) are the
            // cheat-relevant numerics the in-memory model wraps in SecureInt; fleet_idx
            // is the fleet identity (plain). move_start_us is a timestamp (microseconds)
            // and is NULLABLE — offline fleets are stationary at-rest snapshots, so a new
            // save seeds it NULL (the client recomputes any motion from pos/target/
            // move_start). FK → save_files CASCADE so deleting a save drops its fleets.
            await Db.ExecuteAsync(
                "CREATE TABLE IF NOT EXISTS fleets (" +
                "    save_id TEXT NOT NULL REFERENCES save_files(save_id) ON DELETE CASCADE," +
                "    fleet_idx INTEGER NOT NULL," +
                "    pos_x INTEGER NOT NULL DEFAULT 0," +
                "    pos_y INTEGER NOT NULL DEFAULT 0," +
                "    target_pos_x INTEGER NOT NULL DEFAULT 0," +
                "    target_pos_y INTEGER NOT NULL DEFAULT 0," +
                "    move_start_us INTEGER," +
                "    save_version INTEGER NOT NULL," +
                "    PRIMARY KEY (save_id, fleet_idx)" +
                ");"
            );

            // Index: scope fleet loads to the active save_id (the load path's
            // WHERE save_id = ? predicate).
            await Db.ExecuteAsync(
                "CREATE INDEX IF NOT EXISTS idx_fleets_save_id ON fleets(save_id);"
            );

            // mails: the offline mail table. The server stores a mail per (user, mail_id);
            // the offline mirror uses (save_id, mail_id). state is the cheat-relevant
            // numeric the in-memory model wraps in SecureInt (it gates reward claiming) and
            // attachment amounts (inside the attachment JSON) are wrapped in SecureLong;
            // mail_id / cms_id are identity (plain) and created_us / read_us / expire_us are
            // plain microsecond timestamps. attachment is a JSON TEXT array of item rewards
            // ([{No, Amount}, ...]) the model parses with Newtonsoft; title / body / attachment
            // are NULLABLE (a mail can carry none). SenderName / SenderProfile are NOT stored
            // — they are resolved from CMS (cms.GetMail) at DTO-build time. FK → save_files
            // CASCADE so deleting a save drops its mails.
            await Db.ExecuteAsync(
                "CREATE TABLE IF NOT EXISTS mails (" +
                "    save_id TEXT NOT NULL REFERENCES save_files(save_id) ON DELETE CASCADE," +
                "    mail_id INTEGER NOT NULL," +
                "    cms_id INTEGER NOT NULL," +
                "    state INTEGER NOT NULL," +
                "    created_us INTEGER NOT NULL," +
                "    read_us INTEGER NOT NULL DEFAULT 0," +
                "    expire_us INTEGER NOT NULL DEFAULT 0," +
                "    set_expiry_on_attachment INTEGER NOT NULL DEFAULT 0," +
                "    title TEXT," +
                "    body TEXT," +
                "    body_format_value INTEGER NOT NULL DEFAULT 0," +
                "    attachment TEXT," +
                "    save_version INTEGER NOT NULL," +
                "    PRIMARY KEY (save_id, mail_id)" +
                ");"
            );

            // Index: scope mail loads to the active save_id (the load path's
            // WHERE save_id = ? predicate).
            await Db.ExecuteAsync(
                "CREATE INDEX IF NOT EXISTS idx_mails_save_id ON mails(save_id);"
            );

            // facilities: the offline facility table. The server `facilities` table keys
            // on (user_id, facility_id); the offline mirror uses (save_id, facility_id).
            // The cheat-relevant numerics the in-memory model wraps in SecureInt are
            // state / pos_x / pos_y / produced_count (a facility's placement, production
            // state, and produced amount are exactly what a RAM scanner targets);
            // facility_id is the facility instance identity (plain long), facility_no is
            // the CMS facility type, producing_item_no is the item being produced,
            // assigned_crew_no is the assigned crew, all plain. producing_start_us is a
            // microsecond timestamp and is NULLABLE — a facility that is not producing has
            // no recorded start. opt is a JSON TEXT options blob the server carries (the
            // Facility DTO has no Opt field, so the model holds it for persistence
            // faithfulness but ToStatusDtos never emits it). No state filter on load —
            // Inventory-state facilities must load so a later placement Move finds them in
            // the model cache. FK → save_files CASCADE so deleting a save drops its
            // facilities.
            await Db.ExecuteAsync(
                "CREATE TABLE IF NOT EXISTS facilities (" +
                "    save_id TEXT NOT NULL REFERENCES save_files(save_id) ON DELETE CASCADE," +
                "    facility_id INTEGER NOT NULL," +
                "    facility_no INTEGER NOT NULL," +
                "    state INTEGER NOT NULL," +
                "    pos_x INTEGER NOT NULL DEFAULT 0," +
                "    pos_y INTEGER NOT NULL DEFAULT 0," +
                "    producing_item_no INTEGER NOT NULL DEFAULT 0," +
                "    produced_count INTEGER NOT NULL DEFAULT 0," +
                "    producing_start_us INTEGER," +
                "    assigned_crew_no INTEGER NOT NULL DEFAULT 0," +
                "    opt TEXT NOT NULL DEFAULT '{}'," +
                "    save_version INTEGER NOT NULL," +
                "    PRIMARY KEY (save_id, facility_id)" +
                ");"
            );

            // Index: scope facility loads to the active save_id (the load path's
            // WHERE save_id = ? predicate).
            await Db.ExecuteAsync(
                "CREATE INDEX IF NOT EXISTS idx_facilities_save_id ON facilities(save_id);"
            );

            // Index: list / sort saves for a given Steam user ordered by most-recently
            // played. Used by LocalSaveBackend.ListSavesAsync and the Continue button
            // logic (selects saves[0] after ordering by last_played_at DESC).
            await Db.ExecuteAsync(
                "CREATE INDEX IF NOT EXISTS idx_save_files_steam_lastplayed" +
                "    ON save_files(steam_id, last_played_at DESC);"
            );

            // Enable foreign key enforcement for this connection. SQLite disables
            // FK checks by default; this makes save_state's ON DELETE CASCADE active.
            await Db.ExecuteAsync("PRAGMA foreign_keys = ON;");
        }

        // ------------------------------------------------------------------ //
        //  Active context mutators (called by LocalSaveBackend — Phase 4)
        // ------------------------------------------------------------------ //

        // Sets the active save context triple. Called by LocalSaveBackend after a
        // successful CreateNewSaveAsync or LoadSaveAsync to establish the context
        // that LocalAuthBackend reads. No character_name parameter — the nickname
        // is resolved from save_files at auth time to avoid duplicate caching.
        public void SetActiveContext(ulong steamId, SaveId saveId, uint ownerId)
        {
            ActiveSteamId = steamId;
            ActiveSaveId = saveId;
            ActiveOwnerId = ownerId;
        }

        // Resets the active context to null. Called on logout or save deletion.
        public void ClearActiveContext()
        {
            ActiveSteamId = null;
            ActiveSaveId = null;
            ActiveOwnerId = null;
        }
    }
}
#endif
