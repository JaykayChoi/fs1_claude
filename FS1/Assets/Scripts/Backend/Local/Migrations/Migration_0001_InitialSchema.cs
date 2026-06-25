#if FS1_INCLUDE_LOCALBACKEND
namespace FS1.Backend.Local
{
    // Migration #1 — the baseline schema (single-entry chain).
    //
    // This is the PRE-RELEASE REWRITE that replaced the original three-migration chain
    // (initial save-files schema → remove save_version → add facilities.direction) with one
    // migration producing the end-state directly:
    //   - the legacy save-files table is replaced by a `users` table mirroring the go
    //     server's `users` (server columns ∪ local slot columns; see the table comment below),
    //   - every domain table keys on `user_id INTEGER` (FK → users, CASCADE) instead of
    //     the legacy TEXT save id,
    //   - no per-row `save_version` column anywhere (the migrations ledger is the sole
    //     version source), and
    //   - `facilities.direction` exists from day one.
    //
    // Plain CREATE (no IF NOT EXISTS): this migration only ever runs on a FRESH DB. Any
    // pre-rewrite dev DB records the old chain's ids (`20260531...`/`20260603...`), which are
    // unknown to this registry, so SaveMigrationRunner refuses it as TooNew BEFORE this Up
    // could run (refuse-never-wipe; the operator deletes the stale LocalBackend_*.db file —
    // an expected pre-release one-time step, not a bug). The legacy-absorption IF NOT EXISTS
    // trick the original #1 used is therefore gone along with the legacy shape it absorbed.
    //
    // `PRAGMA foreign_keys = ON` is intentionally NOT part of this migration: it is a
    // per-connection setting, not schema, and LocalBackend.OpenKeyedAsync sets it on
    // every open.
    public sealed class Migration_0001_InitialSchema : ISaveMigration
    {
        public string Id => "20260605120000-initial_schema";

        // users — one row per save slot AND per localbackend user (the two concepts coincide
        // in localbackend: a save slot IS a local user). Column groups:
        //
        //   * Server-parity columns (mirror go `users`): user_id (AUTOINCREMENT — ids are
        //     DB-assigned at INSERT, never minted client-side), account_id (locally-minted
        //     random non-zero int, replaces the old owner_id), server_id (fixed 1 in localbackend),
        //     homestead_expansion_count, is_prologue_seen, last_login_dt / last_logout_dt
        //     (unix SECONDS — SQLite has no DATETIME; the go columns are DATETIME).
        //     Deliberately OMITTED server columns (server-infra semantics, meaningless
        //     in localbackend; an additive migration can add them later): server_flag, ban_status,
        //     last_lobbyd_id, last_pushd_id.
        //     Deliberately OMITTED index: the server's UNIQUE(account_id, server_id) —
        //     localbackend account_id is randomly minted with server_id fixed at 1, so the
        //     unique constraint would turn a random collision into a New-Game INSERT
        //     failure with zero localbackend benefit (nothing queries by that pair in localbackend).
        //   * Local-only slot columns (the legacy save-files payload): steam_id, save_name,
        //     character_name, settlement_name, created_at, last_played_at,
        //     playtime_seconds, save_status ('active' | 'corrupted'), thumbnail_path.
        //
        // Domain tables: user_id INTEGER FK → users(user_id) ON DELETE CASCADE (deleting a
        // user/save cascades all its data); composite PKs (user_id, <instance key>);
        // save_state is SINGLE-PK on user_id (exactly one row per user).
        public string Up =>
            @"CREATE TABLE users (
                user_id INTEGER PRIMARY KEY AUTOINCREMENT,
                account_id INTEGER NOT NULL,
                server_id INTEGER NOT NULL DEFAULT 1,
                homestead_expansion_count INTEGER NOT NULL DEFAULT 0,
                is_prologue_seen INTEGER NOT NULL DEFAULT 0,
                last_login_dt INTEGER NOT NULL DEFAULT 0,
                last_logout_dt INTEGER,
                steam_id INTEGER NOT NULL,
                save_name TEXT NOT NULL,
                character_name TEXT,
                settlement_name TEXT,
                created_at INTEGER NOT NULL,
                last_played_at INTEGER NOT NULL,
                playtime_seconds INTEGER NOT NULL DEFAULT 0,
                save_status TEXT NOT NULL DEFAULT 'active',
                thumbnail_path TEXT
            );
            CREATE INDEX idx_users_steam_lastplayed
                ON users(steam_id, last_played_at DESC);
            CREATE TABLE save_state (
                user_id INTEGER PRIMARY KEY REFERENCES users(user_id) ON DELETE CASCADE,
                save_blob BLOB NOT NULL,
                updated_at INTEGER NOT NULL
            );
            CREATE TABLE items (
                user_id INTEGER NOT NULL REFERENCES users(user_id) ON DELETE CASCADE,
                item_id INTEGER NOT NULL,
                item_no INTEGER NOT NULL,
                amount INTEGER NOT NULL,
                lv INTEGER NOT NULL,
                opt TEXT NOT NULL DEFAULT '{}',
                PRIMARY KEY (user_id, item_id)
            );
            CREATE INDEX idx_items_user_id ON items(user_id);
            CREATE TABLE crews (
                user_id INTEGER NOT NULL REFERENCES users(user_id) ON DELETE CASCADE,
                crew_no INTEGER NOT NULL,
                PRIMARY KEY (user_id, crew_no)
            );
            CREATE INDEX idx_crews_user_id ON crews(user_id);
            CREATE TABLE fleets (
                user_id INTEGER NOT NULL REFERENCES users(user_id) ON DELETE CASCADE,
                fleet_idx INTEGER NOT NULL,
                pos_x INTEGER NOT NULL DEFAULT 0,
                pos_y INTEGER NOT NULL DEFAULT 0,
                target_pos_x INTEGER NOT NULL DEFAULT 0,
                target_pos_y INTEGER NOT NULL DEFAULT 0,
                move_start_us INTEGER,
                PRIMARY KEY (user_id, fleet_idx)
            );
            CREATE INDEX idx_fleets_user_id ON fleets(user_id);
            CREATE TABLE mails (
                user_id INTEGER NOT NULL REFERENCES users(user_id) ON DELETE CASCADE,
                mail_id INTEGER NOT NULL,
                cms_id INTEGER NOT NULL,
                state INTEGER NOT NULL,
                created_us INTEGER NOT NULL,
                read_us INTEGER NOT NULL DEFAULT 0,
                expire_us INTEGER NOT NULL DEFAULT 0,
                set_expiry_on_attachment INTEGER NOT NULL DEFAULT 0,
                title TEXT,
                body TEXT,
                body_format_value INTEGER NOT NULL DEFAULT 0,
                attachment TEXT,
                PRIMARY KEY (user_id, mail_id)
            );
            CREATE INDEX idx_mails_user_id ON mails(user_id);
            CREATE TABLE facilities (
                user_id INTEGER NOT NULL REFERENCES users(user_id) ON DELETE CASCADE,
                facility_id INTEGER NOT NULL,
                facility_no INTEGER NOT NULL,
                state INTEGER NOT NULL,
                pos_x INTEGER NOT NULL DEFAULT 0,
                pos_y INTEGER NOT NULL DEFAULT 0,
                direction INTEGER NOT NULL DEFAULT 0,
                producing_item_no INTEGER NOT NULL DEFAULT 0,
                produced_count INTEGER NOT NULL DEFAULT 0,
                producing_start_us INTEGER,
                assigned_crew_no INTEGER NOT NULL DEFAULT 0,
                opt TEXT NOT NULL DEFAULT '{}',
                PRIMARY KEY (user_id, facility_id)
            );
            CREATE INDEX idx_facilities_user_id ON facilities(user_id);";

        // Dev/test only — never run by the forward-only runtime migrator.
        public string Down =>
            @"DROP TABLE IF EXISTS facilities;
            DROP TABLE IF EXISTS mails;
            DROP TABLE IF EXISTS fleets;
            DROP TABLE IF EXISTS crews;
            DROP TABLE IF EXISTS items;
            DROP TABLE IF EXISTS save_state;
            DROP TABLE IF EXISTS users;";
    }
}
#endif
