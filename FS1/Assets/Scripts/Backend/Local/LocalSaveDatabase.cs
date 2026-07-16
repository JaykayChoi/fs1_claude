#if FS1_INCLUDE_LOCALBACKEND
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Cms;
using SQLite;
using UnityEngine;
using FS1.Backend.Dto;

namespace FS1.Backend.Local
{
    // DB-query + DB-write layer for the localbackend save slots (`users` + `save_state`) —
    // the "DB" half of the Save domain's two-class split; LocalSaveBackend is the
    // API/business half. The ONLY place that knows the users SQL + row shape (UserRow /
    // SaveStateRow are private POCOs here) AND the place that OWNS the New-Game seed COMPOSITE
    // transaction. LocalSaveBackend does the pure business (open the keyed DB, mint the
    // account_id, gather CMS rows, set active context, refresh the backup) and calls the
    // methods here to read/write; the backend owns no tx / no conn / no SQL.
    //
    // Composer placement — a DELIBERATE localbackend divergence from go (NOT "the go wdb style"):
    // go composes the new-game seed in the ROUTE/business layer — `route/auth/defaults.go`'s
    // giveDefaults threads the seed through separate per-domain `wdb.Save*` calls
    // (SaveInventory, SaveFacilities, SaveFleets, SaveMail), one per domain. In localbackend we instead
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
    // connection; storage is always SQLite in localbackend, so the interface is for test-mockability,
    // not runtime swapping.
    //
    // Row POCO note: sqlite-net maps query results to plain classes with a parameterless
    // ctor. SaveFileInfo is an init-only record and SaveId is a readonly struct with no
    // parameterless ctor — neither can be mapped directly by sqlite-net. The private
    // UserRow POCO is used for QueryAsync<T> and projected to SaveFileInfo here (ProjectRow),
    // so the backend never sees a row POCO — it works only with the public SaveFileInfo.
    public interface ILocalSaveDatabase
    {
        // Lists every save slot for the steam account, ordered most-recently-played first.
        // The keyed DB must already be open (LocalSaveBackend opens it first). Returns public
        // SaveFileInfo records (the private row POCO never leaks past this layer).
        UniTask<List<SaveFileInfo>> ListSavesAsync(ulong steamId);

        // Looks up one save slot (users row) by id. Returns null when the row does not exist;
        // otherwise the public SaveFileInfo. The backend does the corrupted / active-context
        // decisions off the returned record.
        UniTask<SaveFileInfo> GetSaveAsync(SaveId saveId);

        // Reads the binary blob for a save from save_state. Returns LocalBackend.InitialSaveBlob
        // ONLY when the save_state row is missing; when the row exists its column value is
        // returned verbatim (including a null column, which the load surfaces unchanged).
        UniTask<byte[]> GetSaveBlobAsync(SaveId saveId);

        // Deletes a users row (save_state + every domain table cascade via the schema FKs).
        // The backend's can't-delete-the-active-save guard runs before this is called.
        UniTask DeleteSaveAsync(SaveId saveId);

        // The autosave UPDATE — writes the blob + updated_at on save_state and last_played_at
        // on users in one tx. The backend supplies the already-computed `now` and blob.
        UniTask AutoSaveAsync(SaveId saveId, byte[] blob, long now);

        // The playtime accumulation UPDATE — adds deltaSeconds onto users.playtime_seconds
        // and advances last_played_at, in a single lightweight statement. The increment is done
        // IN SQL (playtime_seconds = playtime_seconds + ?), so it is an atomic read-modify-write
        // that is race-free on the shared connection and crash-safe: each flush adds only the
        // active seconds since the previous flush. The backend supplies the already-computed
        // `now`. NO blob write and NO .bak refresh (playtime is decoupled from the backup).
        UniTask UpdatePlaytimeAsync(SaveId saveId, long deltaSeconds, long now);

        // Stamps users.last_login_dt (unix SECONDS) for the row — the localbackend mirror of the
        // server recording a login on the users row. Called by LocalAuthBackend at auth time.
        // A single UPDATE needs no explicit transaction.
        UniTask UpdateLastLoginAsync(SaveId saveId, long now);

        // Reads users.is_prologue_seen (0/1 INTEGER → bool) for the row. Consumed by
        // LocalAuthBackend (synthesized Login flag) and LocalPrologueBackend (the
        // idempotent already-seen short-circuit, mirroring the server handler).
        UniTask<bool> GetIsPrologueSeenAsync(SaveId saveId);

        // Sets users.is_prologue_seen = 1 for the row — the localbackend mirror of the server's
        // UpdateUserIsPrologueSeen. A single UPDATE needs no explicit transaction; the
        // caller (LocalPrologueBackend) refreshes the write-driven .bak after this commits.
        UniTask SetPrologueSeenAsync(SaveId saveId);

        // Sets users.character_name for the row — the localbackend mirror of the server's
        // wdb.RegisterNickname (which writes the nicknames table). The localbackend nickname
        // lives on users.character_name because that is the column LocalAuthBackend reads
        // to synthesize the next Login's Nickname. A single UPDATE needs no explicit
        // transaction; the caller (LocalUserBackend) refreshes the .bak after it commits.
        UniTask SetCharacterNameAsync(SaveId saveId, string nickname);

        // Sets users.profile_image_no (an owned-crew icon crew_no) for the row — the
        // localbackend mirror of the server's wdb.SaveProfileImage (which writes the
        // nicknames table; the localbackend has no nicknames table, so the profile lives on
        // the users row — SQLITE_SCHEMA.md). The backend validated crew ownership before
        // calling. A single UPDATE needs no explicit transaction; the caller (LocalUserBackend)
        // refreshes the .bak after it commits.
        UniTask SetProfileImageAsync(SaveId saveId, int crewNo);

        // Sets users.intro (the one-line intro) for the row — the localbackend mirror of the
        // server's wdb.SaveProfileIntro. The backend validated the rune length before calling
        // (an empty intro clears it). A single UPDATE needs no explicit transaction; the caller
        // refreshes the .bak after it commits.
        UniTask SetProfileIntroAsync(SaveId saveId, string intro);

        // Reads users.homestead_expansion_count (INTEGER) for the row — the localbackend mirror of
        // the go server reading s.HomesteadExpansionCount() from its session store. Consumed by
        // LocalUserBackend to LAZY-SEED its in-memory Secure* count on the first ExpandTile of a
        // save (it is the SOLE writer of the column, so a single load-at-first-use has zero drift
        // risk). A missing row reads 0 (ExecuteScalar default) — callers always pass an existing
        // active save id, so that case never decides anything real.
        UniTask<int> GetHomesteadExpansionCountAsync(SaveId saveId);

        // The 공관 tile-expansion write-through — the localbackend mirror of the go server's
        // wdb.SaveExpandTile: bumps users.homestead_expansion_count from curCount to newCount AND
        // deducts the single-item cost (costItemNo × costAmount) from the itemstore, in ONE
        // transaction, so a tile expansion can never charge the cost without persisting the new
        // count (or vice versa). The users UPDATE runs FIRST then the item deduct, respecting the
        // go RDB lock order (users(5) before items(8)). The count write is a compare-and-set on
        // curCount — the shape mirror of the go guard (there it backstops the dup-login
        // two-session race; here the backend is the SOLE writer under its mutation lock, so a
        // 0-row match can only mean the Secure* count diverged from the DB row) — a mismatch
        // throws and rolls the tx back. A free expansion (costItemNo <= 0 or costAmount <= 0)
        // writes only the count. A DB error throws out of here and LocalUserBackend's catch
        // rejects with its Secure* count + item model still untouched (mutate-after-commit →
        // model == DB).
        UniTask SaveExpandTileAsync(
            SaveId saveId, int curCount, int newCount, int costItemNo, long costAmount);

        // The New-Game COMPOSITE — the single RunInTransactionAsync that makes the ENTIRE
        // starter state atomic: count-check (count >= maxSaves → SaveLimitReached) + slot-name
        // COUNT/gen + INSERT users + last_insert_rowid() + INSERT save_state + the domain
        // SeedDefaults(conn, ...) calls (ships seed via fleetDb.SeedDefaultShips — ships ride
        // the fleet domain), all on ONE conn so users + save_state + items + facilities +
        // fleets + ships + mails + crews commit as one unit. The count-check and slot-name
        // COUNT stay INSIDE the tx so two concurrent creates can't both pass (TOCTOU).
        //
        // MINT-TIMING INVERSION (vs the legacy save-files shape): the save's id (`user_id`) is
        // assigned by SQLite AUTOINCREMENT at the users INSERT — it does NOT exist before this
        // tx, so the caller cannot pass it in. The composite INSERTs the users row, reads
        // last_insert_rowid() on THIS tx's conn (per-connection, so it is race-free), seeds
        // every domain table with that id, and RETURNS it in NewSaveResult.SaveId.
        //
        // `accountId` is the backend-minted random non-zero in-game account id (stored in
        // users.account_id — the old owner_id). `maxSaves` is the per-account save-slot cap
        // POLICY VALUE, owned and supplied by the backend (LocalSaveBackend.MaxSavesPerAccount):
        // this layer owns only the count MECHANISM, not the number. Returns the existing
        // NewSaveResult shape (success+SaveId+OwnerId, or SaveLimitReached). The 5 domain DBs
        // are injected so their conn-taking SeedDefaults primitives run on THIS tx's conn.
        UniTask<NewSaveResult> CreateNewSaveAsync(
            ulong steamId,
            uint accountId,
            long now,
            byte[] initialBlob,
            List<CmsDefaultItemRow> defaultItemRows,
            List<CmsDefaultFacilityRow> defaultFacilityRows,
            List<CmsDefaultFleetRow> defaultFleetRows,
            List<CmsDefaultMailRow> defaultMailRows,
            List<CmsDefaultShipRow> defaultShipRows,
            ICmsProvider cms,
            int maxSaves);
    }

    // SERVER-PARITY: go/lobbyd/route/auth/defaults.go#giveDefaults — change both sides
    // SERVER-PARITY (INTENTIONAL DIVERGENCE): the new-save seed COMPOSITE transaction is placed in
    // this DB layer (CreateNewSaveAsync fans out to each domain's SeedDefaults on one conn) — go
    // instead composes the seed in the route/business layer (route/auth/defaults.go#giveDefaults
    // threads separate per-domain wdb.Save* calls). Only the conn-taking primitive shape is
    // go-faithful; the composer PLACEMENT (DB layer vs go's route layer) is the deliberate divergence.
    public sealed class LocalSaveDatabase : ILocalSaveDatabase
    {
        // --------------------------------------------------------------------------
        //  Private row POCOs — sqlite-net maps column names to public properties.
        //  Column names match the users / save_state schema created by the migration chain.
        //  Private to this class: the backend works only with the public SaveFileInfo.
        // --------------------------------------------------------------------------
        private sealed class UserRow
        {
            [Column("user_id")]
            public long UserId { get; set; }

            [Column("account_id")]
            public long AccountId { get; set; }

            [Column("steam_id")]
            public long SteamId { get; set; }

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
        // Ships ride the fleet domain (no standalone ship DB) — the ship seed is fleetDb's
        // SeedDefaultShips. Resolved by VContainer (all DBs are registered in ProjectLifetimeScope).
        private readonly ILocalItemDatabase itemDb;
        private readonly ILocalFacilityDatabase facilityDb;
        private readonly ILocalFleetDatabase fleetDb;
        private readonly ILocalMailDatabase mailDb;

        public LocalSaveDatabase(
            LocalBackend backend,
            ILocalItemDatabase itemDb,
            ILocalFacilityDatabase facilityDb,
            ILocalFleetDatabase fleetDb,
            ILocalMailDatabase mailDb)
        {
            this.backend = backend;
            this.itemDb = itemDb;
            this.facilityDb = facilityDb;
            this.fleetDb = fleetDb;
            this.mailDb = mailDb;
        }

        public async UniTask<List<SaveFileInfo>> ListSavesAsync(ulong steamId)
        {
            // Query all saves for this Steam account ordered by most recently played first,
            // then by creation date for saves with identical timestamps. Cast steamId to long
            // for sqlite-net binding (SQLite stores it as INTEGER; sqlite-net binds ulong as
            // long internally).
            var rows = await backend.Db.QueryAsync<UserRow>(
                "SELECT user_id, account_id, steam_id, save_name, character_name, " +
                "settlement_name, created_at, last_played_at, playtime_seconds, " +
                "save_status, thumbnail_path " +
                "FROM users WHERE steam_id = ? " +
                "ORDER BY last_played_at DESC, created_at DESC",
                (long)steamId);

            var result = new List<SaveFileInfo>(rows.Count);
            foreach (UserRow row in rows)
            {
                result.Add(ProjectRow(row));
            }
            return result;
        }

        public async UniTask<SaveFileInfo> GetSaveAsync(SaveId saveId)
        {
            var rows = await backend.Db.QueryAsync<UserRow>(
                "SELECT user_id, account_id, steam_id, save_name, character_name, " +
                "settlement_name, created_at, last_played_at, playtime_seconds, " +
                "save_status, thumbnail_path " +
                "FROM users WHERE user_id = ?",
                saveId.Value);

            if (rows.Count == 0)
            {
                return null;
            }

            return ProjectRow(rows[0]);
        }

        public async UniTask<byte[]> GetSaveBlobAsync(SaveId saveId)
        {
            var blobRows = await backend.Db.QueryAsync<SaveStateRow>(
                "SELECT save_blob FROM save_state WHERE user_id = ?",
                saveId.Value);

            // Fallback to InitialSaveBlob ONLY when the row is missing (byte-identical to the
            // original inline load): when the row exists, return its column verbatim — a null
            // column stays null, which the load passes through unchanged.
            return blobRows.Count > 0 ? blobRows[0].SaveBlob : LocalBackend.InitialSaveBlob;
        }

        public async UniTask DeleteSaveAsync(SaveId saveId)
        {
            // ON DELETE CASCADE in the schema propagates to save_state and every domain table.
            await backend.Db.ExecuteAsync(
                "DELETE FROM users WHERE user_id = ?",
                saveId.Value);
        }

        public async UniTask AutoSaveAsync(SaveId saveId, byte[] blob, long now)
        {
            long userId = saveId.Value;

            // Updated_at and last_played_at are written on both tables to keep denormalized
            // timestamps current. One tx so the two UPDATEs commit together.
            await backend.Db.RunInTransactionAsync(conn =>
            {
                conn.Execute(
                    "UPDATE save_state SET save_blob = ?, updated_at = ? WHERE user_id = ?",
                    blob,
                    now,
                    userId);

                conn.Execute(
                    "UPDATE users SET last_played_at = ? WHERE user_id = ?",
                    now,
                    userId);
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
                "UPDATE users SET playtime_seconds = playtime_seconds + ?, " +
                "last_played_at = ? WHERE user_id = ?",
                deltaSeconds,
                now,
                saveId.Value);
        }

        public async UniTask UpdateLastLoginAsync(SaveId saveId, long now)
        {
            // Single-statement stamp (unix seconds); see the interface doc.
            await backend.Db.ExecuteAsync(
                "UPDATE users SET last_login_dt = ? WHERE user_id = ?",
                now,
                saveId.Value);
        }

        public async UniTask<bool> GetIsPrologueSeenAsync(SaveId saveId)
        {
            // 0/1 INTEGER column; a missing row reads as 0 (ExecuteScalar default) — the
            // callers always pass an existing active save id, so that case never decides
            // anything real.
            int seen = await backend.Db.ExecuteScalarAsync<int>(
                "SELECT is_prologue_seen FROM users WHERE user_id = ?",
                saveId.Value);
            return seen != 0;
        }

        public async UniTask SetPrologueSeenAsync(SaveId saveId)
        {
            // Single-statement flag set (see the interface doc; idempotent by nature —
            // setting 1 twice is harmless, the backend short-circuits anyway).
            await backend.Db.ExecuteAsync(
                "UPDATE users SET is_prologue_seen = 1 WHERE user_id = ?",
                saveId.Value);
        }

        public async UniTask SetCharacterNameAsync(SaveId saveId, string nickname)
        {
            // Single-statement nickname write (see the interface doc). The backend
            // validated emptiness + already-registered before calling, so this just
            // persists the value the next login will read back as Login.Nickname.
            await backend.Db.ExecuteAsync(
                "UPDATE users SET character_name = ? WHERE user_id = ?",
                nickname,
                saveId.Value);
        }

        public async UniTask SetProfileImageAsync(SaveId saveId, int crewNo)
        {
            // Single-statement profile-image write (see the interface doc). The backend
            // validated crew ownership before calling, so this just persists the value.
            await backend.Db.ExecuteAsync(
                "UPDATE users SET profile_image_no = ? WHERE user_id = ?",
                crewNo,
                saveId.Value);
        }

        public async UniTask SetProfileIntroAsync(SaveId saveId, string intro)
        {
            // Single-statement intro write (see the interface doc). The backend validated
            // the rune length before calling; an empty string clears the intro.
            await backend.Db.ExecuteAsync(
                "UPDATE users SET intro = ? WHERE user_id = ?",
                intro,
                saveId.Value);
        }

        public async UniTask<int> GetHomesteadExpansionCountAsync(SaveId saveId)
        {
            // Single-column read; a missing row reads 0 (see the interface doc).
            return await backend.Db.ExecuteScalarAsync<int>(
                "SELECT homestead_expansion_count FROM users WHERE user_id = ?",
                saveId.Value);
        }

        public async UniTask SaveExpandTileAsync(
            SaveId saveId, int curCount, int newCount, int costItemNo, long costAmount)
        {
            long userId = saveId.Value;

            // Lock order users(5) -> items(8): bump the count FIRST, then deduct the cost, so the
            // tx acquires the two tables in the same ascending order the go SaveExpandTile uses.
            // Synchronous conn.* only inside the RunInTransactionAsync lambda (the only tx API in
            // com.gilzoide-sqlite-net). itemDb.DeductStack is the conn-taking spend primitive the
            // facility/buy tx also uses (the DB->DB edge); it hits the single folded stack row for
            // costItemNo. A free expansion writes only the count.
            await backend.Db.RunInTransactionAsync(conn =>
            {
                // Compare-and-set on curCount (see the interface doc): a 0-row match means the
                // Secure* count diverged from the DB row — throw to roll the whole tx back rather
                // than overwrite the row from a diverged model.
                int bumped = conn.Execute(
                    "UPDATE users SET homestead_expansion_count = ? " +
                    "WHERE user_id = ? AND homestead_expansion_count = ?",
                    newCount, userId, curCount);
                if (bumped != 1)
                {
                    throw new System.InvalidOperationException(
                        $"expand tile count guard: stored count != {curCount} for save {userId}.");
                }

                if (costItemNo > 0 && costAmount > 0)
                {
                    itemDb.DeductStack(conn, userId, costItemNo, costAmount);
                }
            });
        }

        // Shared RNG for the New-Game auto-nickname — a SINGLE instance, NOT new'd per call:
        // new System.Random() seeds from the system clock, so per-call construction would yield
        // correlated names if GenAutoNickname were ever called in a tight loop (batch seed / retry).
        // Locked at the use site because System.Random instance methods are not thread-safe.
        private static readonly System.Random AutoNicknameRng = new System.Random();

        // SERVER-PARITY: go/lobbyd/route/auth/auth.go#genNickname — change both sides
        // The New-Game auto-nickname generator — the localbackend mirror of go
        // createNicknameAuto/genNickname: cms.AutoNicknamePrefix ("Port") + a 5-char postfix
        // (1 digit + 4 lowercase-alphanumeric, e.g. "Port5a3f9"). go's gameRule.genNicknameAuto
        // is ON, so EVERY new user boots already named, which is why the manual
        // user/registerNickname onboarding is a no-op in practice (it then rejects
        // AlreadyHaveNickname — see LocalUserBackend). The prefix + postfix length mirror the
        // server-only cms consts (cms/ex.go AutoNicknamePrefix="Port", AutoNicknamePostfixLen=5)
        // as literals, since the client CMS does not expose them (the LocalMailWorld.MailboxCap
        // literal-mirror precedent). RNG is independent (System.Random) — pattern-identical to
        // go, not output-identical, which single-player does not require.
        private static string GenAutoNickname()
        {
            const string prefix = "Port";
            const int postfixLen = 5;
            const string digits = "0123456789";
            const string lowerAlnum = "abcdefghijklmnopqrstuvwxyz0123456789";
            var sb = new System.Text.StringBuilder(prefix, prefix.Length + postfixLen);
            // go random.GlobalNicknameAuto(n) = numericWith(_,1) + lowerAlphaNumericWith(_,n-1):
            // the first postfix char is a digit, the rest lowercase-alphanumeric.
            lock (AutoNicknameRng)
            {
                sb.Append(digits[AutoNicknameRng.Next(digits.Length)]);
                for (int i = 0; i < postfixLen - 1; i++)
                {
                    sb.Append(lowerAlnum[AutoNicknameRng.Next(lowerAlnum.Length)]);
                }
            }
            return sb.ToString();
        }

        public async UniTask<NewSaveResult> CreateNewSaveAsync(
            ulong steamId,
            uint accountId,
            long now,
            byte[] initialBlob,
            List<CmsDefaultItemRow> defaultItemRows,
            List<CmsDefaultFacilityRow> defaultFacilityRows,
            List<CmsDefaultFleetRow> defaultFleetRows,
            List<CmsDefaultMailRow> defaultMailRows,
            List<CmsDefaultShipRow> defaultShipRows,
            ICmsProvider cms,
            int maxSaves)
        {
            // Capture the result from inside the synchronous transaction lambda.
            NewSaveResult txResult = null;

            // All DB work is inside a single transaction so count-check and insert are atomic:
            // prevents a TOCTOU race when two concurrent calls both pass the count check
            // (SMOKE-4 pre-mortem #1). The ENTIRE New-Game starter state (users + save_state +
            // items + facilities + fleets + mails + crews) commits in this ONE transaction —
            // that is why every SeedDefaults takes `conn` (caller-owned) and never opens its own
            // tx. Synchronous conn.* ONLY inside the Action lambda (never await):
            // RunInTransactionAsync takes a synchronous Action<SQLiteConnection> (the only
            // transaction API in com.gilzoide.sqlite-net).
            //
            // Placement note (see the class doc): siting this cross-domain composite in the DB
            // layer is a deliberate localbackend divergence from go — go composes the new-game seed in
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
                    "SELECT COUNT(*) FROM users WHERE steam_id = ?",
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
                // cosmetic-duplicate guard — saves are keyed by user_id, so two slots sharing the
                // same display name is harmless (never a correctness bug). Keeping it in-tx merely
                // makes the suffix deterministic under concurrent creates; the save-limit count
                // above is the only check whose in-tx-ness is correctness-critical.
                int existingCount = conn.ExecuteScalar<int>(
                    "SELECT COUNT(*) FROM users WHERE steam_id = ? AND save_name LIKE 'New Settlement%'",
                    (long)steamId);
                int nextNum = existingCount + 1;
                string saveName = nextNum == 1 ? "New Settlement" : $"New Settlement {nextNum}";

                // MINT-TIMING INVERSION: user_id is assigned by AUTOINCREMENT at THIS insert —
                // it cannot be minted by the caller. server_id / homestead_expansion_count /
                // is_prologue_seen take their column DEFAULTs (1 / 0 / 0); last_logout_dt stays
                // NULL. last_login_dt is stamped to `now` (the create wall-clock) rather than its
                // DEFAULT 0, mirroring go CreateUser's last_login_dt = CURRENT_TIMESTAMP, so a
                // freshly created save carries the create time (not a transient 0) until the
                // immediately-following auth re-stamps it. character_name is stamped to an
                // auto-nickname (GenAutoNickname — the go createNicknameAuto mirror, run at
                // account creation since gameRule.genNicknameAuto is ON); settlement_name stays
                // NULL until the player names the settlement in-game.
                conn.Execute(
                    "INSERT INTO users " +
                    "(account_id, steam_id, save_name, character_name, settlement_name, " +
                    "created_at, last_played_at, last_login_dt, playtime_seconds, save_status, thumbnail_path) " +
                    "VALUES (?, ?, ?, ?, NULL, ?, ?, ?, 0, 'active', NULL)",
                    (long)accountId,
                    (long)steamId,
                    saveName,
                    GenAutoNickname(),
                    now,
                    now,
                    now);

                // last_insert_rowid() is PER-CONNECTION and we are on this tx's conn, so this
                // reads exactly the user_id the INSERT above assigned — race-free even if
                // another connection inserted concurrently (we hold the only handle anyway).
                long userId = conn.ExecuteScalar<long>("SELECT last_insert_rowid();");

                // save_state holds the binary blob; no denormalized steam_id / account_id
                // (JOIN users when those fields are needed).
                conn.Execute(
                    "INSERT INTO save_state (user_id, save_blob, updated_at) " +
                    "VALUES (?, ?, ?)",
                    userId,
                    initialBlob,
                    now);

                // New-Game starter seeds — each domain's conn-taking primitive, run on THIS tx's
                // conn so the whole starter state is atomic with the save creation. Each mirrors
                // the OUTCOME of lobbyd giveDefaults (auth/defaults.go). itemDb.SeedDefaults seeds
                // Goods/regular DefaultItem rows and SKIPS facility/crew-type (those route through
                // the shared pipeline below). Ships ride the fleet domain (fleetDb.SeedDefaultShips,
                // not a standalone ship DB) and mirror lobbyd giveDefaultShips (DefaultShip CMS
                // rows; runs after fleets like the server's giveDefaults order). A DefaultShip's
                // assigned_crew_no is placed on its ship by AssignDefaultShipCrews below — AFTER the
                // crew-type item grants, since the localbackend seeds crews last.
                itemDb.SeedDefaults(conn, userId, defaultItemRows);
                facilityDb.SeedDefaults(conn, userId, defaultFacilityRows);
                fleetDb.SeedDefaults(conn, userId, defaultFleetRows);
                fleetDb.SeedDefaultShips(conn, userId, defaultShipRows);
                mailDb.SeedDefaults(conn, userId, defaultMailRows, now);

                // Crew/facility-TYPE DefaultItem grants: route through the SHARED item-grant
                // pipeline (GrantAttachments ITEMTYPE router → crews / facilities), the MANDATORY
                // rule — NEVER a direct crews/facilities insert. This mirrors go giveDefaultItems →
                // witem.IncItemGroupToDiff, which routes crew/facility-type DefaultItem out of the
                // items table into their own tables. The item seed above handles Goods and skips
                // facility/crew-type, so this covers exactly the remainder with no double-insert.
                // sink = null: New-Game has no loaded models to mirror (the login sweep loads them).
                var facilityCrewGrants = new Dictionary<int, long>();
                foreach (CmsDefaultItemRow d in defaultItemRows)
                {
                    CmsItemRow ir = d.ItemNoRow;
                    if (ir == null)
                    {
                        continue;
                    }
                    if (ItemTypeEx.IsFacilityType(ir.ItemType) || ItemTypeEx.IsCrewType(ir.ItemType))
                    {
                        facilityCrewGrants.TryGetValue(ir.No, out long running);
                        facilityCrewGrants[ir.No] = running + d.Amount;
                    }
                }
                if (facilityCrewGrants.Count > 0)
                {
                    itemDb.GrantAttachments(conn, userId, facilityCrewGrants, cms, null);
                }

                // Now that the crews rows exist (crew-type default items granted above), place each
                // DefaultShip's assigned_crew_no on its ship — the localbackend mirror of go
                // giveDefaultShips' crew assignment. MUST run after the crew grants (localbackend seeds
                // crews LAST, unlike go where crews seed before ships).
                fleetDb.AssignDefaultShipCrews(conn, userId, defaultShipRows);

                txResult = new NewSaveResult
                {
                    IsSuccess = true,
                    SaveId = new SaveId(userId),
                    OwnerId = accountId,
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
        private static SaveFileInfo ProjectRow(UserRow row)
        {
            return new SaveFileInfo
            {
                SaveId = new SaveId(row.UserId),
                // SteamId is stored as SQLite INTEGER (signed long); reinterpret as ulong.
                // sqlite-net binds ulong as long so the bit pattern is preserved; the cast
                // restores the original unsigned value.
                SteamId = (ulong)(long)row.SteamId,
                // account_id stored as long in SQLite (INTEGER); cast to uint. (SaveFileInfo
                // keeps the historical OwnerId property name; it carries users.account_id.)
                OwnerId = (uint)(long)row.AccountId,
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
