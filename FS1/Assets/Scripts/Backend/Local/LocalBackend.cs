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
    //   1. Lazily opens a SQLiteAsyncConnection at a per-Steam-user path under
    //      Application.persistentDataPath. Player builds key it with a 32-byte
    //      SQLCipher key derived from the SteamID (see SaveKeyDerivation) at
    //      "/LocalBackend_{steamId}.db"; the Unity Editor (and CLI/batchmode tests)
    //      open an UNENCRYPTED DB at "/LocalBackend_{steamId}.editor.db" instead,
    //      for DB-viewer access and fast test opens (see the `encrypt` field).
    //      The open is DEFERRED to EnsureOpenAsync(steamId) because the SteamID is
    //      only known asynchronously at login (ISteamIdProvider.GetSteamIdAsync),
    //      after this object is constructed by the DI container.
    //   2. Runs the migration chain (SaveMigrationRunner) on open, which is the
    //      sole source of the schema — there is no EnsureSchemaAsync.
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
    //     duplicate users.character_name and violate single-source-of-truth.
    //     LocalAuthBackend resolves the nickname by querying users via
    //     LocalSaveBackend.LoadSaveAsync at auth time (Phase 4).
    //   - account_id is stored as uint to match the AccountId(uint) ctor in
    //     Cms/Id.cs:16. SQLite stores it as INTEGER; sqlite-net round-trips
    //     uint correctly as a positive integer value.
    public sealed class LocalBackend : IReadOnlyActiveSaveContext
    {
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

        // users.user_id identifying the active row in users / save_state;
        // null before a save is selected. (SaveId backs user_id — see SaveId doc.)
        public SaveId? ActiveSaveId { get; private set; }

        // In-game account ID — users.account_id (uint matches AccountId(uint)
        // ctor); null before a save is selected. The historical OwnerId name is
        // kept to bound churn (it predates the users-table refactor).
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

        // Whether THIS backend encrypts its DB (SQLCipher key) or opens it as plain
        // SQLite. Decided ONCE at construction:
        //   * Player builds (Windows standalone, INCLUDING development builds — any
        //     build that is NOT the Unity Editor) ALWAYS encrypt. This is the
        //     cheat-defense Layer 1 invariant for the shipped/localbackend build
        //     (STEAM_BUILD_MODE.md) and must never be relaxed for a player build.
        //   * The Unity Editor (which is also where CLI/batchmode test runs execute —
        //     UNITY_EDITOR is defined there) defaults to PLAINTEXT, on purpose: a plain
        //     .db opens in any standard SQLite viewer (DB Browser / DataGrip) AND skips
        //     the ~100-200ms PBKDF2 key derivation that dominates test-suite open time.
        // The CreateEncryptingWithKeyForTest factory re-enables encryption inside the
        // editor for the encrypted-path PARITY tests (RunSaveEncryptionTests /
        // RunSaveMigrationTests), so the real SQLCipher open/restore path never silently
        // rots. When false, DeriveKeyOrNullAsync returns null and OpenKeyedAsync issues
        // no `pragma key`, i.e. a standard unencrypted SQLite database.
        private readonly bool encrypt;

        // Produces the 32-byte SQLCipher key for a SteamID when `encrypt` is true; null
        // (and unused) in plaintext mode. This is the SEAM that separates "which key"
        // from "encrypt or not": player builds plug in SaveKeyDerivation.DeriveKey
        // (PBKDF2, 100k rounds — the real cost), while the parity-test factory plugs in a
        // FIXED 32-byte raw key so the encrypted-path suites exercise the genuine
        // SQLCipher open/restore at near-zero cost. (sqlite-net treats a byte[] key as a
        // SQLCipher RAW key, so PBKDF2 lives in OUR code, not the cipher — skipping it
        // still tests the real AES open.) Invoked off the main thread (DeriveKeyOrNullAsync).
        private readonly System.Func<ulong, byte[]> keyDeriver;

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

        // Per-opened-DB verdict flags. Set during EnsureOpenAsync and read by the
        // steamId-less LoadSave / ListSaves paths immediately after; they describe the
        // CURRENTLY-OPEN DB and are reset at the start of each non-fast-path open (the
        // fast-path early-return deliberately keeps a prior verdict, since the same DB
        // is still open). Both are REFUSE verdicts — the file and its .bak are intact.
        //
        // tooNewForOpenedDb: the DB's migration ledger has an id this client does not
        //   ship → it was written by a NEWER client (Steam Cloud cross-version). It
        //   opened and is physically valid, but MUST NOT be used or written.
        // schemaInvalidForOpenedDb: a migration failed or the post-migration schema
        //   sanity check failed; the pre-migration state was restored and the save is
        //   preserved (never wiped). The player should update / repair.
        private bool tooNewForOpenedDb;
        private bool schemaInvalidForOpenedDb;

        // True when the currently-open DB was written by a newer client. Read by
        // LocalSaveBackend to surface LoadSaveError.SaveFromNewerVersion without
        // touching the file.
        internal bool TooNewForOpenedDb => tooNewForOpenedDb;

        // True when a migration on the currently-open DB failed / produced an invalid
        // schema and the pre-migration state was preserved. Read by LocalSaveBackend to
        // surface LoadSaveError.MigrationProducedInvalidSchema.
        internal bool SchemaInvalidForOpenedDb => schemaInvalidForOpenedDb;

        // ------------------------------------------------------------------ //
        //  Constructor — NO connection, NO async side-effects
        // ------------------------------------------------------------------ //

        // The connection is NOT opened here: the SQLCipher key derives from the
        // SteamID which is only known async at login, after DI constructs this
        // singleton. EnsureOpenAsync(steamId) performs the deferred keyed open.
        //
        // The encryption mode is fixed by the build: every player build (anything that
        // is NOT the Unity Editor — Windows standalone incl. development builds) encrypts
        // with the real PBKDF2 deriver; the Editor (and CLI/batchmode test runs) defaults
        // to plaintext. See the `encrypt` field for the rationale. The DI composition root
        // resolves this parameterless ctor, so production wiring is unchanged.
        //
        // EDGE CASE — do NOT widen this guard to DEVELOPMENT_BUILD. The split must be
        // editor-vs-player (a dev standalone build / APK must stay encrypted), and
        // `#if UNITY_EDITOR` is the only axis that achieves that. The single uncovered
        // case is PlayMode tests BUILT AS A STANDALONE PLAYER (UNITY_EDITOR is false
        // there, so they would encrypt); the normal `-batchmode -runTests` flow runs
        // in-process in the editor and never hits this. If a player-built test run is
        // ever needed, add a dedicated `FS1_TEST_PLAINTEXT` scripting define to that build
        // target and OR it in here (`#if UNITY_EDITOR || FS1_TEST_PLAINTEXT`) — never
        // DEVELOPMENT_BUILD.
        //
        // [VContainer.Inject] is REQUIRED now that this type has more than one ctor: with
        // no attribute, VContainer's reflection injector picks the ctor with the MOST
        // parameters (the private all-args ctor below) and then fails at resolve time with
        // "No such registration of type: System.Boolean". This parameterless ctor is the
        // ONLY production construction path, so mark it explicitly. Fully-qualified to
        // match this file's no-`using`-for-attributes style.
        [VContainer.Inject]
        public LocalBackend()
        {
#if UNITY_EDITOR
            encrypt = false;
            keyDeriver = null;
#else
            encrypt = true;
            keyDeriver = SaveKeyDerivation.DeriveKey;
#endif
        }

        // Private all-args ctor backing the parameterless ctor and the test factory.
        private LocalBackend(bool encrypt, System.Func<ulong, byte[]> keyDeriver)
        {
            this.encrypt = encrypt;
            this.keyDeriver = keyDeriver;
        }

        // Diagnostics/test-only factory: builds an ENCRYPTING backend whose key comes
        // from `keyDeriver` instead of the production PBKDF2 path. The encrypted-path
        // parity suites pass a FIXED 32-byte raw key (`_ => fixedKey`) so they exercise
        // the genuine SQLCipher open / .bak-restore inside the editor WITHOUT paying the
        // ~100-200ms PBKDF2 cost per open. Production never calls this — it resolves the
        // parameterless ctor via DI. A NAMED factory (not a `bool` ctor) keeps this
        // test-only seam off the normal construction surface and names its one legitimate
        // use at the call site. Public because the editor test assembly cannot see
        // runtime-assembly internals (no InternalsVisibleTo by project convention).
        public static LocalBackend CreateEncryptingWithKeyForTest(
            System.Func<ulong, byte[]> keyDeriver)
        {
            return new LocalBackend(encrypt: true, keyDeriver: keyDeriver);
        }

        // ------------------------------------------------------------------ //
        //  Deferred keyed open — call before first DB access for a Steam user
        // ------------------------------------------------------------------ //

        // Builds the per-user DB path. Each Steam user gets an isolated file because
        // the encryption key is per-SteamID (see class doc).
        //
        // The filename suffix is MODE-DEPENDENT and that is load-bearing: an encrypted
        // SQLCipher file and a plaintext SQLite file are NOT interchangeable — opening
        // one in the other mode throws SQLITE_NOTADB. Editor (plaintext) and player
        // builds (encrypted) can share one persistentDataPath on the same machine, so
        // they MUST NOT share a filename or a mode switch would corrupt-open the other
        // mode's file. Encrypted builds keep the canonical "LocalBackend_{id}.db"; the
        // editor's plaintext DB lives beside it as "LocalBackend_{id}.editor.db".
        // Instance method (not static) because the suffix depends on `encrypt`.
        private string PathForSteam(ulong steamId)
        {
            string suffix = encrypt ? ".db" : ".editor.db";
            return System.IO.Path.Combine(
                Application.persistentDataPath, $"LocalBackend_{steamId}{suffix}");
        }

        // Builds the per-user rolling last-known-good BACKUP path
        // (LocalBackend_{steamId}.db.bak). This is a raw byte copy of the
        // ENCRYPTED main DB taken only after VerifyIntegrityAsync passes, so it
        // is openable with the SAME derived key as the main file (Phase 8b
        // resilience). Sitting next to the main file means a future Steam Cloud
        // sync rule can choose to sync or skip it explicitly.
        private string BakPathForSteam(ulong steamId)
        {
            return PathForSteam(steamId) + ".bak";
        }

        // Builds the per-user PRE-MIGRATION snapshot path
        // (LocalBackend_{steamId}.db.premig). Distinct from the rolling .bak: it is a
        // raw byte copy taken JUST BEFORE a migration chain runs, so a migration failure
        // / invalid-schema verdict can restore the exact pre-migration bytes WITHOUT
        // clobbering the last-known-good .bak (which stays at the old verified state).
        // Deleted only after a successful migration + .bak refresh.
        private string PreMigPathForSteam(ulong steamId)
        {
            return PathForSteam(steamId) + ".premig";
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

            // Resolve the SQLCipher key (encrypted builds) or null (editor/test
            // plaintext mode). For encrypted builds this derives the 32-byte key OFF
            // the main thread — PBKDF2 runs 100k HMAC-SHA256 rounds (CPU-bound) at a
            // user-visible login moment, so we must not hitch the UI. In plaintext mode
            // it returns null immediately (no PBKDF2), which is what makes editor test
            // opens fast. See DeriveKeyOrNullAsync.
            byte[] key = await DeriveKeyOrNullAsync(steamId);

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

                // LANE 1 — PHYSICAL integrity only ("are the bytes intact?"). A keyed
                // open can SUCCEED on a file whose deeper pages are corrupt; treat that
                // exactly like an open failure so the restore path runs. Schema-shape
                // sanity is NOT checked here — that is Lane 3 (post-migration) and must
                // never reach this restore/recreate (wipe) path.
                if (!await VerifyPhysicalIntegrityAsync())
                {
                    throw new System.InvalidOperationException(
                        "VerifyPhysicalIntegrityAsync reported the database as corrupt " +
                        "after a successful keyed open.");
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
                        if (await VerifyPhysicalIntegrityAsync())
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

            // Lane 1 (open + physical verify, with .bak restore / fresh recreate on
            // genuine corruption) is now COMPLETE and its try/catch is CLOSED. Every
            // verdict below — too-new, migration failure, schema-sanity failure — is a
            // REFUSE-and-preserve outcome that returns early; none can reach the
            // restore/recreate (wipe) path above. Reset the per-open verdict flags for
            // this fresh open (the fast-path early-return above keeps a prior verdict).
            tooNewForOpenedDb = false;
            schemaInvalidForOpenedDb = false;

            // LANE 2 — MIGRATE (forward-only). Brings an old-but-valid DB up to the
            // current schema; refuses a newer-than-client DB; on a migration failure
            // restores the pre-migration state and refuses. NEVER wipes.
            SaveMigrationRunner.MigrationPlan plan = await SaveMigrationRunner.PlanAsync(db);
            if (plan.TooNew)
            {
                // Written by a NEWER client (Steam Cloud cross-version). The DB opened
                // and is physically valid, but using or writing it could corrupt data
                // the newer client understands. Leave the file + .bak untouched; the
                // read paths surface LoadSaveError.SaveFromNewerVersion.
                tooNewForOpenedDb = true;
                return;
            }
            if (plan.Pending.Count > 0)
            {
                // Snapshot the exact pre-migration bytes to a DISTINCT .premig path so a
                // failure can restore them without clobbering the last-known-good .bak.
                await BackupPreMigrationSnapshotAsync(steamId);
                try
                {
                    await SaveMigrationRunner.ApplyAsync(db, plan.Pending);
                }
                catch (System.Exception migrateEx)
                {
                    // A migration threw (bad SQL / FK violation). RunInTransactionAsync
                    // already rolled the chain back; restore the pre-migration snapshot
                    // defensively and REFUSE — the save is preserved, NOT wiped.
                    Debug.LogError(
                        $"[LocalBackend] Migration failed for steamId {steamId} " +
                        $"({migrateEx.GetType().Name}: {migrateEx.Message}). Restoring " +
                        "pre-migration state and refusing — save preserved, not wiped.");
                    await RestorePreMigrationAsync(steamId, dbPath, key);
                    schemaInvalidForOpenedDb = true;
                    return;
                }
            }

            // LANE 3 — SCHEMA SANITY (post-migration, current schema). A failure means
            // the migrated shape is wrong (e.g. a deterministic migration bug). Restore
            // the pre-migration state and REFUSE — never recreate/wipe.
            if (!await VerifyCurrentSchemaSanityAsync())
            {
                Debug.LogError(
                    $"[LocalBackend] Post-migration schema sanity failed for steamId " +
                    $"{steamId}. Restoring pre-migration state and refusing — save " +
                    "preserved, not wiped.");
                await RestorePreMigrationAsync(steamId, dbPath, key);
                schemaInvalidForOpenedDb = true;
                return;
            }

            // The connection is now open, verified, and migrated to the current schema.
            // Refresh the rolling last-known-good snapshot, but ONLY when the DB holds
            // at least one save row. Two reasons:
            //   * Empty-clobber guard: the fresh-recreate fallback path produces a
            //     valid-but-EMPTY DB; backing that up would overwrite a still-good .bak
            //     with an empty snapshot and destroy the very recovery copy we just
            //     failed to use. Skipping empty DBs keeps the last good .bak.
            //   * The first-open of a brand-new user is also empty; there is nothing
            //     worth snapshotting until CreateNewSaveAsync writes a row (and that
            //     method refreshes the .bak itself right after its commit).
            // This open-time refresh is the path that re-snapshots a RESTORED DB (which
            // has rows) so the next corruption has a current copy.
            int rowCount = await db.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM users;");
            if (rowCount > 0)
            {
                await BackupVerifiedAsync(steamId);
            }

            // Migration succeeded and the post-migration .bak is current — the
            // pre-migration snapshot is no longer needed.
            DeletePreMigrationSnapshot(steamId);
        }

        // Snapshots the exact CURRENT (pre-migration) bytes to the .premig path so a
        // migration failure / invalid-schema verdict can restore them WITHOUT clobbering
        // the rolling .bak (which stays at the last verified state). Reuses
        // BackupVerifiedAsync's sharing-violation fallback (drop pool → copy → reopen):
        // a naive File.Copy silently fails on platforms that hold an exclusive lock
        // while the handle is open, which would defeat the restore guarantee. A failure
        // here is logged but non-fatal ONLY while the connection stays intact —
        // RestorePreMigrationAsync falls back to the .bak if the .premig is missing; if
        // the fallback left the connection closed/half-open it re-throws (mirrors
        // BackupVerifiedAsync) so a broken connection is not mistaken for usable.
        private async UniTask BackupPreMigrationSnapshotAsync(ulong steamId)
        {
            string dbPath = PathForSteam(steamId);
            string premigPath = PreMigPathForSteam(steamId);

            try
            {
                await db.ExecuteScalarAsync<int>("PRAGMA wal_checkpoint(TRUNCATE);");

                try
                {
                    System.IO.File.Copy(dbPath, premigPath, overwrite: true);
                }
                catch (System.IO.IOException)
                {
                    byte[] key = await DeriveKeyOrNullAsync(steamId);
                    SQLiteAsyncConnection.ResetPool();
                    db = null;
                    openedSteamId = null;

                    System.IO.File.Copy(dbPath, premigPath, overwrite: true);

                    await OpenKeyedAsync(steamId, dbPath, key);
                }
            }
            catch (System.Exception e)
            {
                if (db != null && openedSteamId == steamId)
                {
                    Debug.LogWarning(
                        $"[LocalBackend] Failed to create pre-migration snapshot for " +
                        $"steamId {steamId} ({e.GetType().Name}: {e.Message}). " +
                        "Proceeding; restore falls back to the last-known-good .bak.");
                }
                else
                {
                    Debug.LogError(
                        $"[LocalBackend] Pre-migration snapshot for steamId {steamId} " +
                        $"failed AND left the connection closed/half-open " +
                        $"({e.GetType().Name}: {e.Message}). Re-throwing so the closed " +
                        "connection is not mistaken for a usable database.");
                    throw;
                }
            }
        }

        // Restores the pre-migration state after a migration failure / invalid-schema
        // verdict: prefer the .premig snapshot (exact pre-migration bytes); fall back to
        // the rolling .bak (older verified state) if no .premig exists; if neither
        // exists the in-place (transaction-rolled-back) file is reopened as-is. Re-opens
        // keyed so the connection is usable by the refusing read paths. The save is
        // PRESERVED — this never deletes/recreates.
        private async UniTask RestorePreMigrationAsync(ulong steamId, string dbPath, byte[] key)
        {
            string premigPath = PreMigPathForSteam(steamId);
            string bakPath = BakPathForSteam(steamId);
            string source = System.IO.File.Exists(premigPath)
                ? premigPath
                : (System.IO.File.Exists(bakPath) ? bakPath : null);

            // Release the pooled handle so the main file is unlocked for overwrite.
            SQLiteAsyncConnection.ResetPool();
            db = null;
            openedSteamId = null;

            if (source != null)
            {
                System.IO.File.Copy(source, dbPath, overwrite: true);
                // Stale sidecars belong to the failed-migration file; drop them so the
                // restored file is opened standalone.
                DeleteSidecars(dbPath);
            }

            await OpenKeyedAsync(steamId, dbPath, key);
        }

        // Deletes the pre-migration snapshot if present (called after a successful
        // migration + .bak refresh). A leftover .premig from a killed process is
        // harmless — the next successful open re-creates and then removes it.
        private void DeletePreMigrationSnapshot(ulong steamId)
        {
            string premigPath = PreMigPathForSteam(steamId);
            if (System.IO.File.Exists(premigPath))
            {
                System.IO.File.Delete(premigPath);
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

        // Returns the 32-byte SQLCipher key for this backend, or null to open the DB
        // as PLAINTEXT. Encrypted backends run `keyDeriver` OFF the main thread — PBKDF2
        // for player builds (100k HMAC-SHA256 rounds, CPU-bound), or a cheap fixed raw
        // key for the parity-test factory. Plaintext mode (editor/test — see the
        // `encrypt` field) returns null with no work: that null flows into
        // SQLiteConnectionString so sqlite-net issues NO `pragma key`, i.e. a standard
        // unencrypted SQLite database. Centralized here so the open path and both the
        // .premig / .bak sharing-violation re-open fallbacks pick the SAME mode/key — a
        // mismatch between create and re-open would make the re-open fail to decrypt.
        private async UniTask<byte[]> DeriveKeyOrNullAsync(ulong steamId)
        {
            if (!encrypt)
            {
                return null;
            }

            return await UniTask.RunOnThreadPool(() => keyDeriver(steamId));
        }

        // Opens a connection at dbPath, forces a real connection + a per-connection
        // PRAGMA before the schema runs (so a wrong-key/format file surfaces its error
        // HERE, inside the caller's try/catch), then ensures the schema. On success
        // records `openedSteamId` so EnsureOpenAsync is idempotent.
        private async UniTask OpenKeyedAsync(ulong steamId, string dbPath, byte[] key)
        {
            // FullMutex is REQUIRED for the async connection pool (the short
            // non-flags ctor omits it). Create | ReadWrite are the normal
            // open-or-create flags. storeDateTimeAsTicks:false preserves the
            // existing INTEGER unix-timestamp columns.
            //
            // `key` semantics: a non-null 32-byte array makes the pooled connection
            // auto-run `pragma key = x'<hex>'` on open — that is the SQLCipher
            // activation. A NULL key (editor/test plaintext mode) makes sqlite-net skip
            // the pragma entirely, opening/creating a standard unencrypted SQLite file
            // (an empty string "" would NOT — it still runs `pragma key = ''`; we always
            // pass null, never ""). The key-validation read below still runs in both
            // modes: in plaintext mode it simply parses the unencrypted schema page.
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
            // otherwise be deferred to the first migration statement, which (under
            // FullMutex) was observed to wedge rather than throw cleanly.
            await db.ExecuteScalarAsync<int>("SELECT count(*) FROM sqlite_master;");

            // FK enforcement (separate concern from the key check above): makes
            // save_state's ON DELETE CASCADE active for this connection. The schema
            // itself is created/upgraded solely by the migration runner in Lane 2 of
            // EnsureOpenLockedAsync — there is no EnsureSchemaAsync any more.
            await db.ExecuteAsync("PRAGMA foreign_keys = ON;");

            openedSteamId = steamId;
        }

        // ------------------------------------------------------------------ //
        //  Phase 8b — load-time integrity + structural sanity verification
        // ------------------------------------------------------------------ //

        // PHYSICAL integrity ONLY ("are the bytes intact?"), run by Lane 1 AFTER a
        // successful keyed open. A FALSE result is the ONLY verdict that means genuine
        // corruption — it is what routes EnsureOpenAsync to the .bak-restore / recreate
        // (wipe) path. Schema-shape sanity is a SEPARATE check
        // (VerifyCurrentSchemaSanityAsync, Lane 3) that must NEVER reach the wipe path,
        // so it is deliberately not folded in here. Never throws for an "unhealthy"
        // verdict — RETURNS false; only a genuinely unexpected exception propagates.
        //
        // Why this is needed on top of the key-validation read in OpenKeyedAsync:
        //   The `SELECT count(*) FROM sqlite_master` only decrypts and parses page 1
        //   (the schema page). A keyed open can therefore succeed while DEEPER data
        //   pages are corrupt (bad sector, half-synced write, deliberate tamper).
        //   The pragma below walks the actual b-tree pages to catch that.
        private async UniTask<bool> VerifyPhysicalIntegrityAsync()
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

            return true;
        }

        // Structural sanity of the CURRENT schema, run by Lane 3 AFTER migration. It
        // asserts the version-INDEPENDENT users-table invariants:
        //   * playtime_seconds >= 0                    (a clock can't run backwards)
        //   * created_at > 0 AND last_played_at > 0    (unix timestamps are set)
        //   * save_status IN ('active','corrupted')    (the only statuses we write)
        // A single COUNT of violating rows is cheap and definitive: 0 == sane.
        //
        // A FALSE result means the post-migration shape is wrong (e.g. a deterministic
        // migration bug) — EnsureOpenAsync RESTORES the pre-migration state and REFUSES;
        // it does NOT recreate/wipe. (Historically this method also rejected
        // `save_status='active' AND save_version != CurrentSaveVersion`, which conflated
        // "old but valid" with "corrupt" and WIPED upgradable saves through the restore
        // path. That clause is gone — version handling lives entirely in the migration
        // runner now, and this check never feeds the wipe path.)
        private async UniTask<bool> VerifyCurrentSchemaSanityAsync()
        {
            int violations = await db.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM users WHERE " +
                "    playtime_seconds < 0 " +
                "    OR created_at <= 0 " +
                "    OR last_played_at <= 0 " +
                "    OR save_status NOT IN ('active', 'corrupted');");

            if (violations != 0)
            {
                Debug.LogWarning(
                    $"[LocalBackend] post-migration schema sanity failed: {violations} " +
                    "users row(s) violate an invariant.");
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
                    byte[] key = await DeriveKeyOrNullAsync(steamId);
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
        //  Active context mutators (called by LocalSaveBackend — Phase 4)
        // ------------------------------------------------------------------ //

        // Sets the active save context triple. Called by LocalSaveBackend after a
        // successful CreateNewSaveAsync or LoadSaveAsync to establish the context
        // that LocalAuthBackend reads. No character_name parameter — the nickname
        // is resolved from users at auth time to avoid duplicate caching.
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

        // ------------------------------------------------------------------ //
        //  Whole-DB delete (caller-driven version-refusal discard)
        // ------------------------------------------------------------------ //

        // Deletes the ENTIRE per-user DB file set for `steamId` — the main .db, its
        // rolling .bak, any .premig snapshot, and the -wal/-shm sidecars — then clears
        // the in-memory connection + version-refusal verdict so the next EnsureOpenAsync
        // recreates a fresh empty DB.
        //
        // This is the ONE sanctioned whole-DB wipe OUTSIDE the Lane-1 corruption path
        // (EnsureOpenLockedAsync's "no usable backup → recreate fresh"). It is DELIBERATE
        // and CALLER-DRIVEN: the login flow calls it to discard a save the current build
        // refused for a VERSION reason (TooNew / invalid schema) so the player sees no
        // "update/repair" popup and just starts clean. It is NOT an open-time fallback —
        // the refuse-never-wipe open flow (§7) is untouched, so a version-refused save is
        // still PRESERVED by the open path until something explicitly calls this.
        //
        // Serialized behind the same openGate as EnsureOpenAsync because it mutates the
        // shared db / openedSteamId / verdict fields the open path also touches. Releasing
        // the pool first unlocks the files for delete, mirroring the recreate-fresh branch.
        public async UniTask DeleteDatabaseAsync(ulong steamId)
        {
            await openGate.WaitAsync();
            try
            {
                SQLiteAsyncConnection.ResetPool();
                db = null;
                openedSteamId = null;

                string dbPath = PathForSteam(steamId);
                string bakPath = BakPathForSteam(steamId);
                string premigPath = PreMigPathForSteam(steamId);

                if (System.IO.File.Exists(dbPath))
                {
                    System.IO.File.Delete(dbPath);
                }
                if (System.IO.File.Exists(bakPath))
                {
                    System.IO.File.Delete(bakPath);
                }
                if (System.IO.File.Exists(premigPath))
                {
                    System.IO.File.Delete(premigPath);
                }
                DeleteSidecars(dbPath);

                // Drop the per-open verdict + save context so IsOpenedDbUnreadableForVersion
                // reads false immediately and no stale context survives the wipe.
                tooNewForOpenedDb = false;
                schemaInvalidForOpenedDb = false;
                ClearActiveContext();
            }
            finally
            {
                openGate.Release();
            }
        }
    }
}
#endif
