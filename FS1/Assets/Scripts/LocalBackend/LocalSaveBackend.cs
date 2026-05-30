#if FS1_INCLUDE_LOCALBACKEND
using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Network.Backends;
using FS1.Network.Core;
using SQLite;
using UnityEngine;

namespace FS1.LocalBackend
{
    // SQLite-backed implementation of ISaveBackend. Operates on the connection
    // owned by LocalBackend; never opens a second connection handle to the same
    // database file. LocalBackend exposes its connection via the internal Db
    // property so that LocalSaveBackend can reuse it directly.
    //
    // Transaction strategy: multi-step writes use RunInTransactionAsync which
    // takes a synchronous Action<SQLiteConnection> (the only transaction API in
    // com.gilzoide.sqlite-net). Capture output values in closure variables and
    // read them after the call returns. SetActiveContext is called AFTER the
    // transaction succeeds, never inside the lambda.
    //
    // Row POCO: sqlite-net maps query results to plain classes with a
    // parameterless ctor. SaveFileInfo is an init-only record and SaveId is a
    // readonly struct with no parameterless ctor — neither can be mapped directly
    // by sqlite-net. Use SaveFileRow (private POCO) for QueryAsync<T> and project
    // to SaveFileInfo afterward.
    public sealed class LocalSaveBackend : ISaveBackend
    {
        // --------------------------------------------------------------------------
        //  Private row POCO — sqlite-net maps column names to public properties.
        //  Column names match the save_files schema created by LocalBackend.
        // --------------------------------------------------------------------------

        // sqlite-net uses the Column attribute when the C# property name differs
        // from the DB column name. All names here match the schema exactly, so
        // the attribute is omitted (sqlite-net lower-cases the property name for
        // matching by default in some versions; using explicit Column names is
        // safest, but the schema uses snake_case and C# uses PascalCase so we
        // apply Column attributes to be unambiguous).
        private sealed class SaveFileRow
        {
            [Column("save_id")]
            public string SaveId { get; set; }

            [Column("steam_id")]
            public long SteamId { get; set; }

            [Column("owner_id")]
            public long OwnerId { get; set; }

            [Column("save_name")]
            public string SaveName { get; set; }

            [Column("character_name")]
            public string CharacterName { get; set; }

            [Column("settlement_name")]
            public string SettlementName { get; set; }

            [Column("created_at")]
            public long CreatedAt { get; set; }

            [Column("last_played_at")]
            public long LastPlayedAt { get; set; }

            [Column("playtime_seconds")]
            public long PlaytimeSeconds { get; set; }

            [Column("save_version")]
            public int SaveVersion { get; set; }

            [Column("save_status")]
            public string SaveStatus { get; set; }

            [Column("thumbnail_path")]
            public string ThumbnailPath { get; set; }
        }

        // --------------------------------------------------------------------------
        //  Dependencies
        // --------------------------------------------------------------------------

        private readonly LocalBackend backend;
        private readonly GameClock clock;

        public LocalSaveBackend(LocalBackend backend, GameClock clock)
        {
            this.backend = backend;
            this.clock = clock;
        }

        // --------------------------------------------------------------------------
        //  Connection ensure for steamId-less operations
        // --------------------------------------------------------------------------

        // Ensures the keyed connection stays open for the steamId-less methods
        // (Load / Delete / AutoSave). These always run after a ListSavesAsync /
        // CreateNewSaveAsync that already opened the per-user DB, so the correct
        // "which DB is open" owner is LocalBackend.OpenedSteamId — NOT ActiveSteamId.
        //
        // Why OpenedSteamId and not ActiveSteamId: ListSavesAsync opens the current
        // Steam user's DB but never sets the active save context, and after a
        // same-machine account switch ActiveSteamId can still point at the PREVIOUS
        // user. Re-opening against that stale ActiveSteamId would tear down the
        // just-opened correct DB and re-key the wrong user's file → spurious NotFound,
        // wrong-DB reads, and (for delete) resurrecting a deleted save from the old
        // user's .bak. Re-ensuring against OpenedSteamId is a true idempotent no-op
        // (the DB is already open for exactly that id) and can never switch users.
        //
        // When nothing is open at all, these methods were called out of order (no
        // prior List/Create). Throw a clear InvalidOperationException rather than
        // silently no-opping — the alternative is a confusing downstream Db-getter
        // throw with no context about the real cause.
        private async UniTask EnsureActiveOpenAsync()
        {
            if (backend.OpenedSteamId.HasValue)
            {
                await backend.EnsureOpenAsync(backend.OpenedSteamId.Value);
                return;
            }

            throw new InvalidOperationException(
                "[LocalSaveBackend] No database is open. Load / Delete / AutoSave must " +
                "follow a ListSavesAsync or CreateNewSaveAsync that opens the per-user " +
                "encrypted DB; none has run for this session.");
        }

        // --------------------------------------------------------------------------
        //  ISaveBackend implementation
        // --------------------------------------------------------------------------

        /// <inheritdoc/>
        public async UniTask<IReadOnlyList<SaveFileInfo>> ListSavesAsync(ulong steamId, CancellationToken ct)
        {
            // Opens (and keys) the per-user encrypted DB and ensures the schema.
            // Replaces the old EnsureSchemaOnceAsync: the connection no longer
            // exists until a steamId is known, and EnsureOpenAsync runs the schema
            // itself, so a separate schema-only call would touch backend.Db before
            // it is open (the getter would throw).
            await backend.EnsureOpenAsync(steamId);

            // Query all saves for this Steam account ordered by most recently
            // played first, then by creation date for saves with identical timestamps.
            // Cast steamId to long for sqlite-net binding (SQLite stores it as
            // INTEGER; sqlite-net binds ulong as long internally).
            var rows = await backend.Db.QueryAsync<SaveFileRow>(
                "SELECT save_id, steam_id, owner_id, save_name, character_name, " +
                "settlement_name, created_at, last_played_at, playtime_seconds, " +
                "save_version, save_status, thumbnail_path " +
                "FROM save_files WHERE steam_id = ? " +
                "ORDER BY last_played_at DESC, created_at DESC",
                (long)steamId);

            var result = new List<SaveFileInfo>(rows.Count);
            foreach (SaveFileRow row in rows)
            {
                result.Add(ProjectRow(row));
            }
            return result;
        }

        /// <inheritdoc/>
        public async UniTask<NewSaveResult> CreateNewSaveAsync(ulong steamId, CancellationToken ct)
        {
            // Opens (and keys) the per-user encrypted DB and ensures the schema.
            // See ListSavesAsync for why this replaces EnsureSchemaOnceAsync.
            await backend.EnsureOpenAsync(steamId);

            // Capture result from inside the synchronous transaction lambda.
            NewSaveResult txResult = null;

            // All DB work is inside a single transaction so count-check and
            // insert are atomic: prevents a TOCTOU race when two concurrent
            // calls both pass the count check (SMOKE-4 pre-mortem #1).
            await backend.Db.RunInTransactionAsync(conn =>
            {
                int count = conn.ExecuteScalar<int>(
                    "SELECT COUNT(*) FROM save_files WHERE steam_id = ?",
                    (long)steamId);

                if (count >= 100)
                {
                    txResult = new NewSaveResult
                    {
                        IsSuccess = false,
                        Error = NewSaveError.SaveLimitReached,
                    };
                    return; // early exit from lambda; no inserts.
                }

                // Mint a random non-zero uint owner_id. OR-mask with 1u ensures
                // the result is never 0 (the Invalid sentinel used in AccountId).
                var saveId = new SaveId(Guid.NewGuid());
                uint ownerId = (uint)(BitConverter.ToUInt32(Guid.NewGuid().ToByteArray(), 0) | 1u);

                long now = clock.GetUnixSec();

                // Generate a human-readable slot name. Count existing "New Settlement%"
                // names to pick the next sequential suffix.
                int existingCount = conn.ExecuteScalar<int>(
                    "SELECT COUNT(*) FROM save_files WHERE steam_id = ? AND save_name LIKE 'New Settlement%'",
                    (long)steamId);
                int nextNum = existingCount + 1;
                string saveName = nextNum == 1 ? "New Settlement" : $"New Settlement {nextNum}";

                conn.Execute(
                    "INSERT INTO save_files " +
                    "(save_id, steam_id, owner_id, save_name, character_name, settlement_name, " +
                    "created_at, last_played_at, playtime_seconds, save_version, save_status, thumbnail_path) " +
                    "VALUES (?, ?, ?, ?, NULL, NULL, ?, ?, 0, ?, 'active', NULL)",
                    saveId.ToString(),
                    (long)steamId,
                    (long)ownerId,
                    saveName,
                    now,
                    now,
                    LocalBackend.CurrentSaveVersion);

                // save_state holds the binary blob; no denormalized steam_id /
                // owner_id (JOIN save_files when those fields are needed).
                conn.Execute(
                    "INSERT INTO save_state (save_id, save_version, save_blob, updated_at) " +
                    "VALUES (?, ?, ?, ?)",
                    saveId.ToString(),
                    LocalBackend.CurrentSaveVersion,
                    LocalBackend.InitialSaveBlob,
                    now);

                txResult = new NewSaveResult
                {
                    IsSuccess = true,
                    SaveId = saveId,
                    OwnerId = ownerId,
                };
            });

            if (txResult == null)
            {
                // Defensive: should not happen but guard against a null result
                // if the transaction lambda threw before setting txResult.
                Debug.LogError("[LocalSaveBackend] CreateNewSaveAsync: txResult is null after transaction.");
                return new NewSaveResult { IsSuccess = false, Error = NewSaveError.SqliteError };
            }

            if (txResult.IsSuccess)
            {
                // SetActiveContext after the transaction commits. 3-arg signature
                // (no character_name — LocalAuthBackend resolves it from save_files
                // at auth time to avoid cached duplicates).
                backend.SetActiveContext(steamId, txResult.SaveId.Value, txResult.OwnerId.Value);

                // Phase 8b: refresh the rolling last-known-good backup AFTER the new
                // save is committed. The backup MUST be write-driven — an open-time
                // backup snapshots the DB before this INSERT, so without this call a
                // between-session corruption would only ever restore an empty .bak
                // and the brand-new save would be lost. Non-fatal on failure.
                await backend.BackupVerifiedAsync(steamId);
            }

            return txResult;
        }

        /// <inheritdoc/>
        public async UniTask<LoadSaveResult> LoadSaveAsync(SaveId saveId, CancellationToken ct)
        {
            // This method has no steamId argument. In every call path it follows a
            // ListSavesAsync / CreateNewSaveAsync that already opened the keyed
            // connection, so backend.Db is open here. Defensively re-ensure the
            // open when the active SteamId is known (cheap idempotent no-op); if
            // the active context is somehow unset, fall through and let backend.Db
            // throw loudly rather than silently operating on no connection.
            await EnsureActiveOpenAsync();

            // Look up the save_files row.
            var rows = await backend.Db.QueryAsync<SaveFileRow>(
                "SELECT save_id, steam_id, owner_id, save_name, character_name, " +
                "settlement_name, created_at, last_played_at, playtime_seconds, " +
                "save_version, save_status, thumbnail_path " +
                "FROM save_files WHERE save_id = ?",
                saveId.ToString());

            if (rows.Count == 0)
            {
                return new LoadSaveResult { IsSuccess = false, Error = LoadSaveError.NotFound };
            }

            SaveFileRow row = rows[0];

            if (row.SaveVersion != LocalBackend.CurrentSaveVersion)
            {
                return new LoadSaveResult { IsSuccess = false, Error = LoadSaveError.VersionMismatch };
            }

            if (row.SaveStatus == "corrupted")
            {
                return new LoadSaveResult { IsSuccess = false, Error = LoadSaveError.Corrupted };
            }

            // Fetch the binary blob from save_state.
            var blobRows = await backend.Db.QueryAsync<SaveStateRow>(
                "SELECT save_blob FROM save_state WHERE save_id = ?",
                saveId.ToString());

            byte[] blob = blobRows.Count > 0 ? blobRows[0].SaveBlob : LocalBackend.InitialSaveBlob;

            SaveFileInfo fileInfo = ProjectRow(row);

            // Set the active context so LocalAuthBackend can read it immediately
            // after LoadSaveAsync returns. 3-arg: character_name comes from the
            // row's CharacterName field and will be queried by LocalAuthBackend
            // via a follow-up LoadSaveAsync call — no cached duplicate here.
            backend.SetActiveContext(
                (ulong)(long)row.SteamId,
                fileInfo.SaveId,
                (uint)(long)row.OwnerId);

            return new LoadSaveResult
            {
                IsSuccess = true,
                File = fileInfo,
                SaveBlob = blob,
            };
        }

        /// <inheritdoc/>
        public async UniTask DeleteSaveAsync(SaveId saveId, CancellationToken ct)
        {
            // See LoadSaveAsync: steamId-less, always follows a List/Create that
            // opened the keyed connection; defensively re-ensure, else Db throws.
            await EnsureActiveOpenAsync();

            // Prevent deletion of the currently active save — would leave the
            // active context pointing at a deleted row.
            if (backend.ActiveSaveId.HasValue && backend.ActiveSaveId.Value == saveId)
            {
                throw new InvalidOperationException(
                    $"[LocalSaveBackend] Cannot delete the active save {saveId}. " +
                    "Clear the active context or load a different save first.");
            }

            // ON DELETE CASCADE in the schema propagates to save_state.
            await backend.Db.ExecuteAsync(
                "DELETE FROM save_files WHERE save_id = ?",
                saveId.ToString());

            // Refresh the rolling last-known-good backup after the delete commits.
            // Without this, a later restore from a pre-delete .bak would RESURRECT the
            // deleted save. Keyed on OpenedSteamId — the DB this delete actually ran
            // against — NOT ActiveSteamId: a delete can legitimately follow a bare
            // ListSavesAsync (which opens the DB but sets no active context), so
            // ActiveSteamId may be null or point at a different user, which would
            // either SKIP the post-delete backup (leaving the stale .bak that
            // resurrects the row) or back up the wrong user's file. OpenedSteamId is
            // always set here because EnsureActiveOpenAsync above guaranteed an open DB.
            // NOTE: BackupVerifiedAsync skips nothing on an empty DB itself (the
            // empty-clobber guard lives only in the open-time path), so deleting the
            // last save here DOES overwrite .bak with an empty snapshot — that is
            // correct: the user's current verified state is "no saves".
            if (backend.OpenedSteamId.HasValue)
            {
                await backend.BackupVerifiedAsync(backend.OpenedSteamId.Value);
            }
        }

        /// <inheritdoc/>
        public async UniTask AutoSaveAsync(CancellationToken ct)
        {
            // See LoadSaveAsync: steamId-less, always follows a List/Create that
            // opened the keyed connection; defensively re-ensure, else Db throws.
            await EnsureActiveOpenAsync();

            // Active context is required: AutoSave always targets the currently
            // loaded save. A missing context means no save was ever selected,
            // which is a caller bug.
            if (!backend.HasActiveContext)
            {
                Debug.LogError("[LocalSaveBackend] AutoSaveAsync called without an active save context.");
                return;
            }

            string saveIdStr = backend.ActiveSaveId.Value.ToString();
            long now = clock.GetUnixSec();

            // This session writes the constant InitialSaveBlob; real store-state
            // serialization is a Phase follow-up. Updated_at and last_played_at
            // are written on both tables to keep denormalized timestamps current.
            await backend.Db.RunInTransactionAsync(conn =>
            {
                conn.Execute(
                    "UPDATE save_state SET save_blob = ?, updated_at = ? WHERE save_id = ?",
                    LocalBackend.InitialSaveBlob,
                    now,
                    saveIdStr);

                conn.Execute(
                    "UPDATE save_files SET last_played_at = ? WHERE save_id = ?",
                    now,
                    saveIdStr);
            });

            // Refresh the rolling last-known-good backup after the autosave commits so
            // the .bak tracks the latest persisted state. Write-driven for the same
            // reason as CreateNewSaveAsync. Keyed on OpenedSteamId (the DB this write
            // ran against) for consistency with Delete and to stay correct even if
            // ActiveSteamId ever lags the open DB. EnsureActiveOpenAsync above
            // guarantees OpenedSteamId is set. Non-fatal on failure.
            // (Throttling note for a future phase: once the save blob is non-empty,
            // a checkpoint+copy on every autosave is worth debouncing.)
            if (backend.OpenedSteamId.HasValue)
            {
                await backend.BackupVerifiedAsync(backend.OpenedSteamId.Value);
            }
        }

        // --------------------------------------------------------------------------
        //  Helpers
        // --------------------------------------------------------------------------

        // Projects a DB row POCO to the public SaveFileInfo record.
        private static SaveFileInfo ProjectRow(SaveFileRow row)
        {
            return new SaveFileInfo
            {
                SaveId = SaveId.FromString(row.SaveId),
                // SteamId is stored as SQLite INTEGER (signed long); reinterpret
                // as ulong. sqlite-net binds ulong as long so the bit pattern is
                // preserved; the cast restores the original unsigned value.
                SteamId = (ulong)(long)row.SteamId,
                // owner_id stored as long in SQLite (INTEGER); cast to uint.
                OwnerId = (uint)(long)row.OwnerId,
                SaveName = row.SaveName,
                CharacterName = row.CharacterName,
                SettlementName = row.SettlementName,
                CreatedAtUnixSec = row.CreatedAt,
                LastPlayedAtUnixSec = row.LastPlayedAt,
                PlaytimeSeconds = row.PlaytimeSeconds,
                SaveVersion = row.SaveVersion,
                SaveStatus = row.SaveStatus,
                ThumbnailPath = row.ThumbnailPath,
            };
        }

        // Private POCO for reading save_state.save_blob — QueryAsync<T> needs a
        // class with a parameterless ctor; the blob column is the only field needed.
        private sealed class SaveStateRow
        {
            [Column("save_blob")]
            public byte[] SaveBlob { get; set; }
        }
    }
}
#endif
