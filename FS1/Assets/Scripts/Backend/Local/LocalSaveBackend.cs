#if FS1_INCLUDE_LOCALBACKEND
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using FS1.Backend;
using FS1.Network.Core;
using UnityEngine;
using FS1.Backend.Dto;

namespace FS1.Backend.Local
{
    // SERVER-PARITY: go/lobbyd/route/auth/auth.go#getOrCreateUser — change both sides
    // (Thin create-path contact only: go's getOrCreateUser / setupNewUser fan a new user into the
    // RDB at login. Most of LocalSaveBackend — save-slot/version/backup machinery — is
    // localbackend-only with no go twin.)
    //
    // API/business half of the Save domain's two-class split — the ISaveBackend impl used by
    // the Steam (localbackend) build. Owns ZERO conn / tx / SQL: every read, write, and the
    // New-Game seed composite live in LocalSaveDatabase (the "DB" half). This class does the
    // pure business that surrounds those DB calls:
    //   - opens (and keys) the per-user encrypted DB via LocalBackend before any DB call,
    //   - mints the account_id (a pure Guid op; the save's user_id is DB-assigned),
    //   - gathers the CMS default-row lists (clock + CMS lookup),
    //   - sets the active-save context after a successful create/load,
    //   - refreshes the rolling .bak after a write commits,
    //   - maps DB results into the ISaveBackend result shapes.
    //
    // It operates on the connection owned by LocalBackend (never opens a second handle) and
    // never sees a row POCO — LocalSaveDatabase projects rows to the public SaveFileInfo, so
    // the version / corrupted / active-context decisions here read the public record.
    public sealed class LocalSaveBackend : ISaveBackend
    {
        // The per-account save-slot cap policy: a player may hold at most this many save
        // slots. This is a game-design policy VALUE and so is owned here in the backend (the
        // business half), not in the DB-query layer. It is passed into the DB composite, which
        // owns only the transactional COUNT mechanism that enforces it (count-check +
        // SaveLimitReached) inside the New-Game tx.
        public const int MaxSavesPerAccount = 100;

        // --------------------------------------------------------------------------
        //  Dependencies
        // --------------------------------------------------------------------------

        private readonly LocalBackend backend;
        private readonly GameClock clock;
        // CMS access for the New-Game starter seed (default-domain tables). Injected (never
        // `new CmsProvider()` in runtime DI) — registered as a ProjectLifetimeScope singleton,
        // so VContainer fills this automatically.
        private readonly ICmsProvider cms;
        // The DB half — owns all save SQL + the New-Game seed composite transaction. This
        // backend owns no conn / no tx / no SQL; it delegates every read/write here.
        private readonly ILocalSaveDatabase saveDb;

        public LocalSaveBackend(
            LocalBackend backend, GameClock clock, ICmsProvider cms, ILocalSaveDatabase saveDb)
        {
            this.backend = backend;
            this.clock = clock;
            this.cms = cms;
            this.saveDb = saveDb;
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
        public bool IsOpenedDbUnreadableForVersion =>
            backend.TooNewForOpenedDb || backend.SchemaInvalidForOpenedDb;

        /// <inheritdoc/>
        public async UniTask<IReadOnlyList<SaveFileInfo>> ListSavesAsync(ulong steamId, CancellationToken ct)
        {
            // Opens (and keys) the per-user encrypted DB and ensures the schema.
            // The connection no longer exists until a steamId is known, and EnsureOpenAsync
            // runs the schema itself, so a separate schema-only call would touch backend.Db
            // before it is open (the getter would throw).
            await backend.EnsureOpenAsync(steamId);

            // If the open judged the DB unusable for a version reason (newer-client or a
            // failed migration), do NOT surface its rows — return empty and let the UI
            // read IsOpenedDbUnreadableForVersion to prompt update/repair. The file and
            // its .bak were left untouched by the refuse path.
            if (backend.TooNewForOpenedDb || backend.SchemaInvalidForOpenedDb)
            {
                return Array.Empty<SaveFileInfo>();
            }

            // The query (+ ORDER BY + per-steamId scoping + row→DTO projection) lives in the
            // DB half; the backend just forwards.
            return await saveDb.ListSavesAsync(steamId);
        }

        /// <inheritdoc/>
        public async UniTask<NewSaveResult> CreateNewSaveAsync(ulong steamId, CancellationToken ct)
        {
            // Opens (and keys) the per-user encrypted DB and ensures the schema.
            // See ListSavesAsync for why this is the open point.
            await backend.EnsureOpenAsync(steamId);

            // Mint a random non-zero uint account_id (users.account_id — the in-game AccountId;
            // the old owner_id). OR-mask with 1u ensures the result is never 0 (the Invalid
            // sentinel used in AccountId). A pure Guid op (non-SQL business), so it lives in the
            // backend and is passed to the DB composite as an input.
            //
            // The save's id itself (users.user_id) is NOT minted here any more — it is assigned
            // by SQLite AUTOINCREMENT inside the DB composite's users INSERT and returned in
            // NewSaveResult.SaveId (mint-timing inversion; see ILocalSaveDatabase doc).
            uint accountId = (uint)(BitConverter.ToUInt32(Guid.NewGuid().ToByteArray(), 0) | 1u);

            long now = clock.GetUnixSec();

            // Resolve the CMS default rows BEFORE handing them to the DB composite (the
            // composite's synchronous transaction lambda must never await). cms.GetAll*Rows
            // forwards to CmsManager, whose accessors THROW if CMS is not initialized
            // (EnsureInitialized). In the real runtime path CMS is always initialized before
            // New Game (Bootstrap loads CMS before Login), so this guard is a no-op there; it
            // only matters for editor test runners that exercise CreateNewSaveAsync without CMS
            // init — those must not crash, and seed nothing. Reading the static
            // CmsManager.IsInitialized flag is a state guard, not a data lookup, so it does not
            // conflict with the inject-don't-`new` CMS rule. One IsInitialized guard covers all
            // five domains.
            List<CmsDefaultItemRow> defaultItemRows;
            List<CmsDefaultFacilityRow> defaultFacilityRows;
            List<CmsDefaultFleetRow> defaultFleetRows;
            List<CmsDefaultMailRow> defaultMailRows;
            List<CmsDefaultShipRow> defaultShipRows;
            if (CmsManager.IsInitialized)
            {
                defaultItemRows = cms.GetAllDefaultItemRows().ToList();
                defaultFacilityRows = cms.GetAllDefaultFacilityRows().ToList();
                defaultFleetRows = cms.GetAllDefaultFleetRows().ToList();
                defaultMailRows = cms.GetAllDefaultMailRows().ToList();
                defaultShipRows = cms.GetAllDefaultShipRows().ToList();
            }
            else
            {
                defaultItemRows = new List<CmsDefaultItemRow>();
                defaultFacilityRows = new List<CmsDefaultFacilityRow>();
                defaultFleetRows = new List<CmsDefaultFleetRow>();
                defaultMailRows = new List<CmsDefaultMailRow>();
                defaultShipRows = new List<CmsDefaultShipRow>();
                Debug.LogWarning(
                    "[NewSaveSeed] CMS not initialized at CreateNewSaveAsync — skipping all " +
                    "starter seeds (no default items/facilities/fleets/ships/mails/crews " +
                    "inserted).");
            }

            // The DB half owns the single transaction that makes users + save_state +
            // all 6 domain seeds atomic (count-check / slot-name / inserts / SeedDefaults).
            NewSaveResult txResult = await saveDb.CreateNewSaveAsync(
                steamId,
                accountId,
                now,
                LocalBackend.InitialSaveBlob,
                defaultItemRows,
                defaultFacilityRows,
                defaultFleetRows,
                defaultMailRows,
                defaultShipRows,
                cms,
                maxSaves: MaxSavesPerAccount);

            if (txResult.IsSuccess)
            {
                // SetActiveContext after the transaction commits. 3-arg signature (no
                // character_name — LocalAuthBackend resolves it from users at auth time to
                // avoid cached duplicates).
                backend.SetActiveContext(steamId, txResult.SaveId.Value, txResult.OwnerId.Value);

                // Phase 8b: refresh the rolling last-known-good backup AFTER the new save is
                // committed. The backup MUST be write-driven — an open-time backup snapshots the
                // DB before this INSERT, so without this call a between-session corruption would
                // only ever restore an empty .bak and the brand-new save would be lost.
                // Non-fatal on failure.
                await backend.BackupVerifiedAsync(steamId);
            }

            return txResult;
        }

        /// <inheritdoc/>
        public async UniTask<LoadSaveResult> LoadSaveAsync(SaveId saveId, CancellationToken ct)
        {
            // This method has no steamId argument. In every call path it follows a
            // ListSavesAsync / CreateNewSaveAsync that already opened the keyed connection, so
            // backend.Db is open here. Defensively re-ensure the open against OpenedSteamId
            // (cheap idempotent no-op); if nothing is open the helper throws loudly rather than
            // silently operating on no connection.
            await EnsureActiveOpenAsync();

            // After the (re-)open, the per-user DB may have been judged unusable for a
            // version reason and left untouched (refuse-and-preserve). Surface that
            // BEFORE any row read so the UI prompts update/repair instead of loading.
            if (backend.TooNewForOpenedDb)
            {
                return new LoadSaveResult
                {
                    IsSuccess = false,
                    Error = LoadSaveError.SaveFromNewerVersion,
                };
            }
            if (backend.SchemaInvalidForOpenedDb)
            {
                return new LoadSaveResult
                {
                    IsSuccess = false,
                    Error = LoadSaveError.MigrationProducedInvalidSchema,
                };
            }

            // Look up the users row (projected to the public SaveFileInfo by the DB half).
            SaveFileInfo fileInfo = await saveDb.GetSaveAsync(saveId);

            if (fileInfo == null)
            {
                return new LoadSaveResult { IsSuccess = false, Error = LoadSaveError.NotFound };
            }

            if (fileInfo.SaveStatus == "corrupted")
            {
                return new LoadSaveResult { IsSuccess = false, Error = LoadSaveError.Corrupted };
            }

            // Fetch the binary blob. The DB applies the missing-row → InitialSaveBlob fallback
            // itself and returns an existing row's column verbatim (a null column stays null),
            // so this surfaces SaveBlob exactly as the original inline load did.
            byte[] blob = await saveDb.GetSaveBlobAsync(saveId);

            // Set the active context so LocalAuthBackend can read it immediately after
            // LoadSaveAsync returns. 3-arg: character_name will be queried by LocalAuthBackend
            // via a follow-up call — no cached duplicate here.
            backend.SetActiveContext(
                fileInfo.SteamId,
                fileInfo.SaveId,
                fileInfo.OwnerId);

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
            // See LoadSaveAsync: steamId-less, always follows a List/Create that opened the
            // keyed connection; defensively re-ensure, else the helper throws.
            await EnsureActiveOpenAsync();

            // Prevent deletion of the currently active save — would leave the active context
            // pointing at a deleted row.
            if (backend.ActiveSaveId.HasValue && backend.ActiveSaveId.Value == saveId)
            {
                throw new InvalidOperationException(
                    $"[LocalSaveBackend] Cannot delete the active save {saveId}. " +
                    "Clear the active context or load a different save first.");
            }

            // The DELETE (+ ON DELETE CASCADE to save_state) lives in the DB half.
            await saveDb.DeleteSaveAsync(saveId);

            // Refresh the rolling last-known-good backup after the delete commits. Without
            // this, a later restore from a pre-delete .bak would RESURRECT the deleted save.
            // Keyed on OpenedSteamId — the DB this delete actually ran against — NOT
            // ActiveSteamId: a delete can legitimately follow a bare ListSavesAsync (which opens
            // the DB but sets no active context), so ActiveSteamId may be null or point at a
            // different user, which would either SKIP the post-delete backup (leaving the stale
            // .bak that resurrects the row) or back up the wrong user's file. OpenedSteamId is
            // always set here because EnsureActiveOpenAsync above guaranteed an open DB.
            // NOTE: BackupVerifiedAsync skips nothing on an empty DB itself (the empty-clobber
            // guard lives only in the open-time path), so deleting the last save here DOES
            // overwrite .bak with an empty snapshot — that is correct: the user's current
            // verified state is "no saves".
            if (backend.OpenedSteamId.HasValue)
            {
                await backend.BackupVerifiedAsync(backend.OpenedSteamId.Value);
            }
        }

        /// <inheritdoc/>
        public async UniTask DeleteDatabaseFilesAsync(ulong steamId, CancellationToken ct)
        {
            // Pure delegation: LocalBackend owns the file paths, the connection pool, and
            // the version-refusal verdict flags, so the whole-DB wipe lives there. No
            // EnsureActiveOpenAsync here — this path runs precisely when the DB could NOT
            // be opened (version-refused), so requiring an open connection would defeat it.
            // ct is part of the ISaveBackend signature for consistency; the operation is a
            // handful of synchronous File.Delete calls with nothing to cancel mid-flight.
            await backend.DeleteDatabaseAsync(steamId);
        }

        /// <inheritdoc/>
        public async UniTask AutoSaveAsync(CancellationToken ct)
        {
            // See LoadSaveAsync: steamId-less, always follows a List/Create that opened the
            // keyed connection; defensively re-ensure, else the helper throws.
            await EnsureActiveOpenAsync();

            // Active context is required: AutoSave always targets the currently loaded save. A
            // missing context means no save was ever selected, which is a caller bug.
            if (!backend.HasActiveContext)
            {
                Debug.LogError("[LocalSaveBackend] AutoSaveAsync called without an active save context.");
                return;
            }

            SaveId saveId = backend.ActiveSaveId.Value;
            long now = clock.GetUnixSec();

            // This session writes the constant InitialSaveBlob; real store-state serialization
            // is a Phase follow-up. The UPDATE (blob + both timestamps) lives in the DB half.
            await saveDb.AutoSaveAsync(saveId, LocalBackend.InitialSaveBlob, now);

            // Refresh the rolling last-known-good backup after the autosave commits so the .bak
            // tracks the latest persisted state. Write-driven for the same reason as
            // CreateNewSaveAsync. Keyed on OpenedSteamId (the DB this write ran against) for
            // consistency with Delete and to stay correct even if ActiveSteamId ever lags the
            // open DB. EnsureActiveOpenAsync above guarantees OpenedSteamId is set. Non-fatal on
            // failure. (Throttling note for a future phase: once the save blob is non-empty, a
            // checkpoint+copy on every autosave is worth debouncing.)
            if (backend.OpenedSteamId.HasValue)
            {
                await backend.BackupVerifiedAsync(backend.OpenedSteamId.Value);
            }
        }

        /// <inheritdoc/>
        public async UniTask UpdatePlaytimeAsync(long deltaSeconds, CancellationToken ct)
        {
            // Nothing to add — skip the open + UPDATE for a zero/negative delta. The
            // PlaytimeTracker only flushes whole positive seconds, but guard defensively so a
            // stray caller can never decrement playtime or stamp last_played_at for free.
            if (deltaSeconds <= 0)
            {
                return;
            }

            // See LoadSaveAsync: steamId-less, always follows a List/Create that opened the
            // keyed connection; defensively re-ensure, else the helper throws.
            await EnsureActiveOpenAsync();

            // Active context is required: playtime always targets the currently loaded save. A
            // missing context means no save is loaded — a caller bug (the PlaytimeTracker only
            // flushes while HasActiveContext is true).
            if (!backend.HasActiveContext)
            {
                Debug.LogError("[LocalSaveBackend] UpdatePlaytimeAsync called without an active save context.");
                return;
            }

            SaveId saveId = backend.ActiveSaveId.Value;
            long now = clock.GetUnixSec();

            // The lightweight increment UPDATE lives in the DB half. Deliberately NO
            // BackupVerifiedAsync here: playtime persistence is decoupled from the rolling .bak
            // (a checkpoint+copy on every ~60s tick would be wasteful, and the existing AutoSave
            // comment already flags per-write backups as worth debouncing). The .bak stays
            // write-driven by the heavier mutations (CreateNew / Delete); a between-session crash
            // loses at most the unflushed playtime tail — acceptable for a display-only stat.
            await saveDb.UpdatePlaytimeAsync(saveId, deltaSeconds, now);
        }
    }
}
#endif
