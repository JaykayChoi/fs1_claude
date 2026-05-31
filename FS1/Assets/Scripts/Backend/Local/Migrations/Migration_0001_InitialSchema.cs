#if FS1_INCLUDE_LOCALBACKEND
namespace FS1.Backend.Local
{
    // Migration #1 — the baseline schema.
    //
    // Up is the EXACT DDL that LocalBackend.EnsureSchemaAsync used to run, verbatim,
    // including the per-row `save_version` columns (Migration #2 removes those — this
    // migration creates the LEGACY shape so the chain replays a real history). Because
    // every statement is `CREATE TABLE/INDEX IF NOT EXISTS`:
    //   - a FRESH DB → this creates the full schema, then the runner records the id, and
    //   - a LEGACY v1 DB (tables already present, no `migrations` table) → this is a
    //     harmless no-op and the runner just records the id (legacy absorption — no
    //     separate "skip" step needed).
    //
    // `PRAGMA foreign_keys = ON` is intentionally NOT part of this migration: it is a
    // per-connection setting, not schema, and LocalBackend.OpenKeyedAsync sets it on
    // every open.
    public sealed class Migration_0001_InitialSchema : ISaveMigration
    {
        public string Id => "20260531120000-initial_schema";

        public string Up =>
            @"CREATE TABLE IF NOT EXISTS save_files (
                save_id TEXT PRIMARY KEY,
                steam_id INTEGER NOT NULL,
                owner_id INTEGER NOT NULL,
                save_name TEXT NOT NULL,
                character_name TEXT,
                settlement_name TEXT,
                created_at INTEGER NOT NULL,
                last_played_at INTEGER NOT NULL,
                playtime_seconds INTEGER NOT NULL DEFAULT 0,
                save_version INTEGER NOT NULL,
                save_status TEXT NOT NULL DEFAULT 'active',
                thumbnail_path TEXT
            );
            CREATE TABLE IF NOT EXISTS save_state (
                save_id TEXT PRIMARY KEY REFERENCES save_files(save_id) ON DELETE CASCADE,
                save_version INTEGER NOT NULL,
                save_blob BLOB NOT NULL,
                updated_at INTEGER NOT NULL
            );
            CREATE TABLE IF NOT EXISTS items (
                save_id TEXT NOT NULL REFERENCES save_files(save_id) ON DELETE CASCADE,
                item_id INTEGER NOT NULL,
                item_no INTEGER NOT NULL,
                amount INTEGER NOT NULL,
                lv INTEGER NOT NULL,
                opt TEXT NOT NULL DEFAULT '{}',
                save_version INTEGER NOT NULL,
                PRIMARY KEY (save_id, item_id)
            );
            CREATE INDEX IF NOT EXISTS idx_items_save_id ON items(save_id);
            CREATE TABLE IF NOT EXISTS crews (
                save_id TEXT NOT NULL REFERENCES save_files(save_id) ON DELETE CASCADE,
                crew_no INTEGER NOT NULL,
                save_version INTEGER NOT NULL,
                PRIMARY KEY (save_id, crew_no)
            );
            CREATE INDEX IF NOT EXISTS idx_crews_save_id ON crews(save_id);
            CREATE TABLE IF NOT EXISTS fleets (
                save_id TEXT NOT NULL REFERENCES save_files(save_id) ON DELETE CASCADE,
                fleet_idx INTEGER NOT NULL,
                pos_x INTEGER NOT NULL DEFAULT 0,
                pos_y INTEGER NOT NULL DEFAULT 0,
                target_pos_x INTEGER NOT NULL DEFAULT 0,
                target_pos_y INTEGER NOT NULL DEFAULT 0,
                move_start_us INTEGER,
                save_version INTEGER NOT NULL,
                PRIMARY KEY (save_id, fleet_idx)
            );
            CREATE INDEX IF NOT EXISTS idx_fleets_save_id ON fleets(save_id);
            CREATE TABLE IF NOT EXISTS mails (
                save_id TEXT NOT NULL REFERENCES save_files(save_id) ON DELETE CASCADE,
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
                save_version INTEGER NOT NULL,
                PRIMARY KEY (save_id, mail_id)
            );
            CREATE INDEX IF NOT EXISTS idx_mails_save_id ON mails(save_id);
            CREATE TABLE IF NOT EXISTS facilities (
                save_id TEXT NOT NULL REFERENCES save_files(save_id) ON DELETE CASCADE,
                facility_id INTEGER NOT NULL,
                facility_no INTEGER NOT NULL,
                state INTEGER NOT NULL,
                pos_x INTEGER NOT NULL DEFAULT 0,
                pos_y INTEGER NOT NULL DEFAULT 0,
                producing_item_no INTEGER NOT NULL DEFAULT 0,
                produced_count INTEGER NOT NULL DEFAULT 0,
                producing_start_us INTEGER,
                assigned_crew_no INTEGER NOT NULL DEFAULT 0,
                opt TEXT NOT NULL DEFAULT '{}',
                save_version INTEGER NOT NULL,
                PRIMARY KEY (save_id, facility_id)
            );
            CREATE INDEX IF NOT EXISTS idx_facilities_save_id ON facilities(save_id);
            CREATE INDEX IF NOT EXISTS idx_save_files_steam_lastplayed
                ON save_files(steam_id, last_played_at DESC);";

        // Dev/test only — never run by the forward-only runtime migrator.
        public string Down =>
            @"DROP TABLE IF EXISTS facilities;
            DROP TABLE IF EXISTS mails;
            DROP TABLE IF EXISTS fleets;
            DROP TABLE IF EXISTS crews;
            DROP TABLE IF EXISTS items;
            DROP TABLE IF EXISTS save_state;
            DROP TABLE IF EXISTS save_files;";
    }
}
#endif
