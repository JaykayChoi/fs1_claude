#if FS1_INCLUDE_LOCALBACKEND
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using SQLite;
using UnityEngine;
using FS1.Backend.Dto;

namespace FS1.Backend.Local
{
    // DB-query + DB-write layer for the offline save slots (`save_files` + `save_state`) —
    // the "DB" half of the Save domain's two-class split; LocalSaveBackend is the
    // API/business half. The ONLY place that knows the save SQL + row shape (SaveFileRow /
    // SaveStateRow are private POCOs here) AND the place that OWNS the New-Game seed COMPOSITE
    // transaction. LocalSaveBackend does the pure business (open the keyed DB, mint ids,
    // gather CMS rows, set active context, refresh the backup) and calls the methods here to
    // read/write; the backend owns no tx / no conn / no SQL.
    //
    // Composer placement — a DELIBERATE offline divergence from go (NOT "the go wdb style"):
    // go composes the new-game seed in the ROUTE/business layer — `route/auth/defaults.go`'s
    // giveDefaults threads the seed through separate per-domain `wdb.Save*` calls
    // (SaveInventory, SaveFacilities, SaveFleets, SaveMail), one per domain. Offline we instead
    // place the cross-domain composite transaction HERE in the DB layer, because having the
    // backend own a raw DB tx + cross-domain SQL was judged excessive. Only the conn-taking
    // PRIMITIVE pattern is go-faithful: each domain's SeedDefaults takes a caller-owned conn and
    // opens no tx of its own — conn threading here is the analogue of go threading its `batch`
    // through the per-domain wdb.Save* calls. It is the composer's PLACEMENT (DB layer vs go's
    // route layer), not the primitive shape, that diverges.
    //
    // The interface lets the backend's business logic be tested against a fake database
    // (no SQLite) — sidestepping the shared static async-pool crash hazard in tests
    // (LOCALBACKEND.md Testing). The concrete impl is SQLite over the shared LocalBackend
    // connection; storage is always SQLite offline, so the interface is for test-mockability,
    // not runtime swapping.
    //
    // Row POCO note: sqlite-net maps query results to plain classes with a parameterless
    // ctor. SaveFileInfo is an init-only record and SaveId is a readonly struct with no
    // parameterless ctor — neither can be mapped directly by sqlite-net. The private
    // SaveFileRow POCO is used for QueryAsync<T> and projected to SaveFileInfo here (ProjectRow),
    // so the backend never sees a row POCO — it works only with the public SaveFileInfo.
    public interface ILocalSaveDatabase
    {
        // Lists every save slot for the steam account, ordered most-recently-played first.
        // The keyed DB must already be open (LocalSaveBackend opens it first). Returns public
        // SaveFileInfo records (the private row POCO never leaks past this layer).
        UniTask<List<SaveFileInfo>> ListSavesAsync(ulong steamId);

        // Looks up one save slot by id. Returns null when the row does not exist; otherwise
        // the public SaveFileInfo. The backend does the version / corrupted / active-context
        // decisions off the returned record.
        UniTask<SaveFileInfo> GetSaveAsync(SaveId saveId);

        // Reads the binary blob for a save from save_state. Returns LocalBackend.InitialSaveBlob
        // ONLY when the save_state row is missing; when the row exists its column value is
        // returned verbatim (including a null column, which the load surfaces unchanged).
        UniTask<byte[]> GetSaveBlobAsync(SaveId saveId);

        // Deletes a save_files row (save_state cascades via the schema FK). The backend's
        // can't-delete-the-active-save guard runs before this is called.
        UniTask DeleteSaveAsync(SaveId saveId);

        // The autosave UPDATE — writes the blob + updated_at on save_state and last_played_at
        // on save_files in one tx. The backend supplies the already-computed `now` and blob.
        UniTask AutoSaveAsync(SaveId saveId, byte[] blob, long now);

        // The playtime accumulation UPDATE — adds deltaSeconds onto save_files.playtime_seconds
        // and advances last_played_at, in a single lightweight statement. The increment is done
        // IN SQL (playtime_seconds = playtime_seconds + ?), so it is an atomic read-modify-write
        // that is race-free on the shared connection and crash-safe: each flush adds only the
        // active seconds since the previous flush. The backend supplies the already-computed
        // `now`. NO blob write and NO .bak refresh (playtime is decoupled from the backup).
        UniTask UpdatePlaytimeAsync(SaveId saveId, long deltaSeconds, long now);

        // The New-Game COMPOSITE — the single RunInTransactionAsync that makes the ENTIRE
        // starter state atomic: count-check (count >= maxSaves → SaveLimitReached) + slot-name
        // COUNT/gen + INSERT save_files + INSERT save_state + the 5 domain SeedDefaults(conn, ...)
        // calls, all on ONE conn so save_files + save_state + items + facilities + fleets + mails
        // + crews commit as one unit. The count-check and slot-name COUNT stay INSIDE the tx so
        // two concurrent creates can't both pass (TOCTOU). All inputs are pure-computed by the
        // backend (saveId, ownerId, now, version, blob, and the CMS default row lists) — the
        // backend owns no SQL, this owns no business logic. `maxSaves` is the per-account
        // save-slot cap POLICY VALUE, owned and supplied by the backend
        // (LocalSaveBackend.MaxSavesPerAccount): this layer owns only the count MECHANISM, not
        // the number. Returns the existing NewSaveResult shape (success+SaveId+OwnerId, or
        // SaveLimitReached). The 5 domain DBs are injected so their conn-taking SeedDefaults
        // primitives run on THIS tx's conn.
        UniTask<NewSaveResult> CreateNewSaveAsync(
            ulong steamId,
            SaveId saveId,
            uint ownerId,
            long now,
            byte[] initialBlob,
            List<CmsDefaultItemRow> defaultItemRows,
            List<CmsDefaultFacilityRow> defaultFacilityRows,
            List<CmsDefaultFleetRow> defaultFleetRows,
            List<CmsDefaultMailRow> defaultMailRows,
            int maxSaves);
    }

    public sealed class LocalSaveDatabase : ILocalSaveDatabase
    {
        // --------------------------------------------------------------------------
        //  Private row POCOs — sqlite-net maps column names to public properties.
        //  Column names match the save_files / save_state schema created by LocalBackend.
        //  Private to this class: the backend works only with the public SaveFileInfo.
        // --------------------------------------------------------------------------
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

            [Column("save_status")]
            public string SaveStatus { get; set; }

            [Column("thumbnail_path")]
            public string ThumbnailPath { get; set; }
        }

        // Private POCO for reading save_state.save_blob — QueryAsync<T> needs a class with a
        // parameterless ctor; the blob column is the only field needed.
        private sealed class SaveStateRow
        {
            [Column("save_blob")]
            public byte[] SaveBlob { get; set; }
        }

        // --------------------------------------------------------------------------
        //  Dependencies
        // --------------------------------------------------------------------------

        // The shared LocalBackend connection — this DB never opens a second handle; the
        // backend opens/keys the per-user DB before calling any method here.
        private readonly LocalBackend backend;

        // The 5 domain DBs, injected so the New-Game composite can call each one's conn-taking
        // SeedDefaults primitive on the SAME tx conn (the deliberate DB→DB composition that
        // keeps each domain's seed SQL in its own DB while still being inside the New-Game tx).
        // Resolved by VContainer (all 6 DBs are registered in ProjectLifetimeScope).
        private readonly ILocalItemDatabase itemDb;
        private readonly ILocalFacilityDatabase facilityDb;
        private readonly ILocalFleetDatabase fleetDb;
        private readonly ILocalMailDatabase mailDb;
        private readonly ILocalCrewDatabase crewDb;

        public LocalSaveDatabase(
            LocalBackend backend,
            ILocalItemDatabase itemDb,
            ILocalFacilityDatabase facilityDb,
            ILocalFleetDatabase fleetDb,
            ILocalMailDatabase mailDb,
            ILocalCrewDatabase crewDb)
        {
            this.backend = backend;
            this.itemDb = itemDb;
            this.facilityDb = facilityDb;
            this.fleetDb = fleetDb;
            this.mailDb = mailDb;
            this.crewDb = crewDb;
        }

        public async UniTask<List<SaveFileInfo>> ListSavesAsync(ulong steamId)
        {
            // Query all saves for this Steam account ordered by most recently played first,
            // then by creation date for saves with identical timestamps. Cast steamId to long
            // for sqlite-net binding (SQLite stores it as INTEGER; sqlite-net binds ulong as
            // long internally).
            var rows = await backend.Db.QueryAsync<SaveFileRow>(
                "SELECT save_id, steam_id, owner_id, save_name, character_name, " +
                "settlement_name, created_at, last_played_at, playtime_seconds, " +
                "save_status, thumbnail_path " +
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

        public async UniTask<SaveFileInfo> GetSaveAsync(SaveId saveId)
        {
            var rows = await backend.Db.QueryAsync<SaveFileRow>(
                "SELECT save_id, steam_id, owner_id, save_name, character_name, " +
                "settlement_name, created_at, last_played_at, playtime_seconds, " +
                "save_status, thumbnail_path " +
                "FROM save_files WHERE save_id = ?",
                saveId.ToString());

            if (rows.Count == 0)
            {
                return null;
            }

            return ProjectRow(rows[0]);
        }

        public async UniTask<byte[]> GetSaveBlobAsync(SaveId saveId)
        {
            var blobRows = await backend.Db.QueryAsync<SaveStateRow>(
                "SELECT save_blob FROM save_state WHERE save_id = ?",
                saveId.ToString());

            // Fallback to InitialSaveBlob ONLY when the row is missing (byte-identical to the
            // original inline load): when the row exists, return its column verbatim — a null
            // column stays null, which the load passes through unchanged.
            return blobRows.Count > 0 ? blobRows[0].SaveBlob : LocalBackend.InitialSaveBlob;
        }

        public async UniTask DeleteSaveAsync(SaveId saveId)
        {
            // ON DELETE CASCADE in the schema propagates to save_state.
            await backend.Db.ExecuteAsync(
                "DELETE FROM save_files WHERE save_id = ?",
                saveId.ToString());
        }

        public async UniTask AutoSaveAsync(SaveId saveId, byte[] blob, long now)
        {
            string saveIdStr = saveId.ToString();

            // Updated_at and last_played_at are written on both tables to keep denormalized
            // timestamps current. One tx so the two UPDATEs commit together.
            await backend.Db.RunInTransactionAsync(conn =>
            {
                conn.Execute(
                    "UPDATE save_state SET save_blob = ?, updated_at = ? WHERE save_id = ?",
                    blob,
                    now,
                    saveIdStr);

                conn.Execute(
                    "UPDATE save_files SET last_played_at = ? WHERE save_id = ?",
                    now,
                    saveIdStr);
            });
        }

        public async UniTask UpdatePlaytimeAsync(SaveId saveId, long deltaSeconds, long now)
        {
            // Single-statement increment: the read-modify-write happens INSIDE SQLite
            // (playtime_seconds = playtime_seconds + ?), so it is atomic on the shared
            // connection — no read-then-write race — and crash-safe (a crash loses at most the
            // unflushed tail, never double-counts). last_played_at is advanced too so the Load
            // popup's most-recently-played ordering reflects real play. A single statement needs
            // no explicit transaction; deltaSeconds is always positive (the backend guards
            // <= 0), so playtime_seconds stays >= 0 — the Lane-3 schema-sanity invariant holds.
            // Deliberately NO .bak refresh here (playtime is decoupled from the rolling backup).
            await backend.Db.ExecuteAsync(
                "UPDATE save_files SET playtime_seconds = playtime_seconds + ?, " +
                "last_played_at = ? WHERE save_id = ?",
                deltaSeconds,
                now,
                saveId.ToString());
        }

        public async UniTask<NewSaveResult> CreateNewSaveAsync(
            ulong steamId,
            SaveId saveId,
            uint ownerId,
            long now,
            byte[] initialBlob,
            List<CmsDefaultItemRow> defaultItemRows,
            List<CmsDefaultFacilityRow> defaultFacilityRows,
            List<CmsDefaultFleetRow> defaultFleetRows,
            List<CmsDefaultMailRow> defaultMailRows,
            int maxSaves)
        {
            string saveIdStr = saveId.ToString();

            // Capture the result from inside the synchronous transaction lambda.
            NewSaveResult txResult = null;

            // All DB work is inside a single transaction so count-check and insert are atomic:
            // prevents a TOCTOU race when two concurrent calls both pass the count check
            // (SMOKE-4 pre-mortem #1). The ENTIRE New-Game starter state (save_files +
            // save_state + items + facilities + fleets + mails + crews) commits in this ONE
            // transaction — that is why every SeedDefaults takes `conn` (caller-owned) and
            // never opens its own tx. Synchronous conn.* ONLY inside the Action lambda (never
            // await): RunInTransactionAsync takes a synchronous Action<SQLiteConnection> (the
            // only transaction API in com.gilzoide.sqlite-net).
            //
            // Placement note (see the class doc): siting this cross-domain composite in the DB
            // layer is a deliberate offline divergence from go — go composes the new-game seed in
            // its route layer (auth/defaults.go's giveDefaults) over separate per-domain wdb.Save*
            // calls. Only the conn-taking SeedDefaults primitives are go-faithful (conn
            // threading == go's batch threading); the composer's placement here is the divergence.
            await backend.Db.RunInTransactionAsync(conn =>
            {
                // The save-limit count is the ONLY correctness-critical in-tx check: it caps the
                // account's save slots, and staying inside the tx closes the TOCTOU window so two
                // concurrent creates can't both pass it. `maxSaves` is the backend-owned policy
                // value (LocalSaveBackend.MaxSavesPerAccount); this layer owns only the count.
                int count = conn.ExecuteScalar<int>(
                    "SELECT COUNT(*) FROM save_files WHERE steam_id = ?",
                    (long)steamId);

                if (count >= maxSaves)
                {
                    txResult = new NewSaveResult
                    {
                        IsSuccess = false,
                        Error = NewSaveError.SaveLimitReached,
                    };
                    return; // early exit from lambda; no inserts.
                }

                // Generate a human-readable slot name. Count existing "New Settlement%" names
                // to pick the next sequential suffix. This in-tx COUNT is only a DEFENSIVE
                // cosmetic-duplicate guard — saves are keyed by save_id, so two slots sharing the
                // same display name is harmless (never a correctness bug). Keeping it in-tx merely
                // makes the suffix deterministic under concurrent creates; the save-limit count
                // above is the only check whose in-tx-ness is correctness-critical.
                int existingCount = conn.ExecuteScalar<int>(
                    "SELECT COUNT(*) FROM save_files WHERE steam_id = ? AND save_name LIKE 'New Settlement%'",
                    (long)steamId);
                int nextNum = existingCount + 1;
                string saveName = nextNum == 1 ? "New Settlement" : $"New Settlement {nextNum}";

                conn.Execute(
                    "INSERT INTO save_files " +
                    "(save_id, steam_id, owner_id, save_name, character_name, settlement_name, " +
                    "created_at, last_played_at, playtime_seconds, save_status, thumbnail_path) " +
                    "VALUES (?, ?, ?, ?, NULL, NULL, ?, ?, 0, 'active', NULL)",
                    saveIdStr,
                    (long)steamId,
                    (long)ownerId,
                    saveName,
                    now,
                    now);

                // save_state holds the binary blob; no denormalized steam_id / owner_id
                // (JOIN save_files when those fields are needed).
                conn.Execute(
                    "INSERT INTO save_state (save_id, save_blob, updated_at) " +
                    "VALUES (?, ?, ?)",
                    saveIdStr,
                    initialBlob,
                    now);

                // New-Game starter seeds — each domain's conn-taking SeedDefaults primitive,
                // run on THIS tx's conn so the whole starter state is atomic with the save
                // creation. Each mirrors the OUTCOME of lobbyd giveDefaults (auth/defaults.go).
                // Crew is seeded from the ITEM default rows (the SAME list passed to the item
                // seed): lobbyd routes a crew-type default item out of the items table into
                // crews (wdb/item.go + wdb/crew.go), so the item seed skips crew-type and the
                // crew seed picks them up. Seed order matches the original inline sequence
                // (items, facilities, fleets, mails, crews).
                itemDb.SeedDefaults(conn, saveIdStr, defaultItemRows);
                facilityDb.SeedDefaults(conn, saveIdStr, defaultFacilityRows);
                fleetDb.SeedDefaults(conn, saveIdStr, defaultFleetRows);
                mailDb.SeedDefaults(conn, saveIdStr, defaultMailRows);
                crewDb.SeedDefaults(conn, saveIdStr, defaultItemRows);

                txResult = new NewSaveResult
                {
                    IsSuccess = true,
                    SaveId = saveId,
                    OwnerId = ownerId,
                };
            });

            if (txResult == null)
            {
                // Defensive: effectively unreachable. A lambda that THROWS propagates out of
                // RunInTransactionAsync (it does NOT return a null result), so a thrown seed
                // surfaces as an exception, not this branch. This guards only the
                // should-never-happen case where RunInTransactionAsync returns normally without
                // the lambda having set txResult (both lambda paths set it).
                Debug.LogError("[LocalSaveDatabase] CreateNewSaveAsync: txResult is null after transaction.");
                return new NewSaveResult { IsSuccess = false, Error = NewSaveError.SqliteError };
            }

            return txResult;
        }

        // Projects a DB row POCO to the public SaveFileInfo record.
        private static SaveFileInfo ProjectRow(SaveFileRow row)
        {
            return new SaveFileInfo
            {
                SaveId = SaveId.FromString(row.SaveId),
                // SteamId is stored as SQLite INTEGER (signed long); reinterpret as ulong.
                // sqlite-net binds ulong as long so the bit pattern is preserved; the cast
                // restores the original unsigned value.
                SteamId = (ulong)(long)row.SteamId,
                // owner_id stored as long in SQLite (INTEGER); cast to uint.
                OwnerId = (uint)(long)row.OwnerId,
                SaveName = row.SaveName,
                CharacterName = row.CharacterName,
                SettlementName = row.SettlementName,
                CreatedAtUnixSec = row.CreatedAt,
                LastPlayedAtUnixSec = row.LastPlayedAt,
                PlaytimeSeconds = row.PlaytimeSeconds,
                SaveStatus = row.SaveStatus,
                ThumbnailPath = row.ThumbnailPath,
            };
        }
    }
}
#endif
