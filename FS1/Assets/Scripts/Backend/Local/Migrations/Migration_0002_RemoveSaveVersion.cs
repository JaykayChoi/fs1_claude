#if FS1_INCLUDE_LOCALBACKEND
namespace FS1.Backend.Local
{
    // Migration #2 — remove the per-row `save_version` column from every table that
    // carried it. The migrations table is the sole schema version source now, so the
    // duplicated per-row column is dead weight; this is the first destructive (column-
    // dropping) migration.
    //
    // SQLite cannot DROP a column referenced by a PRIMARY KEY / FK in older engines, so
    // this uses the canonical 12-step table-rebuild for each of the 7 tables that carried
    // `save_version` (save_files, save_state, items, crews, fleets, mails, facilities):
    //   1. CREATE TABLE {t}_new (...all columns EXCEPT save_version, same PK/FK/constraints...)
    //   2. INSERT INTO {t}_new (explicit cols) SELECT explicit cols FROM {t}  -- NEVER SELECT *
    //   3. DROP TABLE {t}
    //   4. ALTER TABLE {t}_new RENAME TO {t}
    //   5. recreate that table's indexes
    // Each {t}_new block is the matching Migration_0001 CREATE with ONLY the `save_version`
    // line removed — every other DEFAULT / NOT NULL / PRIMARY KEY / REFERENCES … ON DELETE
    // CASCADE is preserved verbatim, and the INSERT…SELECT uses an identical explicit column
    // list on both sides so a column never lands in the wrong slot.
    //
    // FK enforcement is already OFF when this runs — SaveMigrationRunner toggles
    // `PRAGMA foreign_keys = OFF` outside the transaction and back ON in a finally — so the
    // DROP/RENAME dance does not trip the FK references between these tables, and the runner's
    // post-rebuild `foreign_key_check` confirms no orphan rows remain.
    //
    // Each statement is `;`-terminated; the runner splits on `;` (SaveMigrationSql.Split) and
    // there is no `;` inside any string literal here, so the naive splitter is safe.
    public sealed class Migration_0002_RemoveSaveVersion : ISaveMigration
    {
        public string Id => "20260531120100-remove_save_version";

        public string Up =>
            @"CREATE TABLE save_files_new (
                save_id TEXT PRIMARY KEY,
                steam_id INTEGER NOT NULL,
                owner_id INTEGER NOT NULL,
                save_name TEXT NOT NULL,
                character_name TEXT,
                settlement_name TEXT,
                created_at INTEGER NOT NULL,
                last_played_at INTEGER NOT NULL,
                playtime_seconds INTEGER NOT NULL DEFAULT 0,
                save_status TEXT NOT NULL DEFAULT 'active',
                thumbnail_path TEXT
            );
            INSERT INTO save_files_new (save_id, steam_id, owner_id, save_name, character_name, settlement_name, created_at, last_played_at, playtime_seconds, save_status, thumbnail_path)
                SELECT save_id, steam_id, owner_id, save_name, character_name, settlement_name, created_at, last_played_at, playtime_seconds, save_status, thumbnail_path FROM save_files;
            DROP TABLE save_files;
            ALTER TABLE save_files_new RENAME TO save_files;
            CREATE INDEX IF NOT EXISTS idx_save_files_steam_lastplayed ON save_files(steam_id, last_played_at DESC);
            CREATE TABLE save_state_new (
                save_id TEXT PRIMARY KEY REFERENCES save_files(save_id) ON DELETE CASCADE,
                save_blob BLOB NOT NULL,
                updated_at INTEGER NOT NULL
            );
            INSERT INTO save_state_new (save_id, save_blob, updated_at)
                SELECT save_id, save_blob, updated_at FROM save_state;
            DROP TABLE save_state;
            ALTER TABLE save_state_new RENAME TO save_state;
            CREATE TABLE items_new (
                save_id TEXT NOT NULL REFERENCES save_files(save_id) ON DELETE CASCADE,
                item_id INTEGER NOT NULL,
                item_no INTEGER NOT NULL,
                amount INTEGER NOT NULL,
                lv INTEGER NOT NULL,
                opt TEXT NOT NULL DEFAULT '{}',
                PRIMARY KEY (save_id, item_id)
            );
            INSERT INTO items_new (save_id, item_id, item_no, amount, lv, opt)
                SELECT save_id, item_id, item_no, amount, lv, opt FROM items;
            DROP TABLE items;
            ALTER TABLE items_new RENAME TO items;
            CREATE INDEX IF NOT EXISTS idx_items_save_id ON items(save_id);
            CREATE TABLE crews_new (
                save_id TEXT NOT NULL REFERENCES save_files(save_id) ON DELETE CASCADE,
                crew_no INTEGER NOT NULL,
                PRIMARY KEY (save_id, crew_no)
            );
            INSERT INTO crews_new (save_id, crew_no)
                SELECT save_id, crew_no FROM crews;
            DROP TABLE crews;
            ALTER TABLE crews_new RENAME TO crews;
            CREATE INDEX IF NOT EXISTS idx_crews_save_id ON crews(save_id);
            CREATE TABLE fleets_new (
                save_id TEXT NOT NULL REFERENCES save_files(save_id) ON DELETE CASCADE,
                fleet_idx INTEGER NOT NULL,
                pos_x INTEGER NOT NULL DEFAULT 0,
                pos_y INTEGER NOT NULL DEFAULT 0,
                target_pos_x INTEGER NOT NULL DEFAULT 0,
                target_pos_y INTEGER NOT NULL DEFAULT 0,
                move_start_us INTEGER,
                PRIMARY KEY (save_id, fleet_idx)
            );
            INSERT INTO fleets_new (save_id, fleet_idx, pos_x, pos_y, target_pos_x, target_pos_y, move_start_us)
                SELECT save_id, fleet_idx, pos_x, pos_y, target_pos_x, target_pos_y, move_start_us FROM fleets;
            DROP TABLE fleets;
            ALTER TABLE fleets_new RENAME TO fleets;
            CREATE INDEX IF NOT EXISTS idx_fleets_save_id ON fleets(save_id);
            CREATE TABLE mails_new (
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
                PRIMARY KEY (save_id, mail_id)
            );
            INSERT INTO mails_new (save_id, mail_id, cms_id, state, created_us, read_us, expire_us, set_expiry_on_attachment, title, body, body_format_value, attachment)
                SELECT save_id, mail_id, cms_id, state, created_us, read_us, expire_us, set_expiry_on_attachment, title, body, body_format_value, attachment FROM mails;
            DROP TABLE mails;
            ALTER TABLE mails_new RENAME TO mails;
            CREATE INDEX IF NOT EXISTS idx_mails_save_id ON mails(save_id);
            CREATE TABLE facilities_new (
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
                PRIMARY KEY (save_id, facility_id)
            );
            INSERT INTO facilities_new (save_id, facility_id, facility_no, state, pos_x, pos_y, producing_item_no, produced_count, producing_start_us, assigned_crew_no, opt)
                SELECT save_id, facility_id, facility_no, state, pos_x, pos_y, producing_item_no, produced_count, producing_start_us, assigned_crew_no, opt FROM facilities;
            DROP TABLE facilities;
            ALTER TABLE facilities_new RENAME TO facilities;
            CREATE INDEX IF NOT EXISTS idx_facilities_save_id ON facilities(save_id);";

        // Dev/test only — never run by the forward-only runtime migrator. Symmetric rebuild
        // that adds `save_version INTEGER NOT NULL DEFAULT 1` back to each table so a local
        // reset can round-trip to the pre-#2 shape.
        public string Down =>
            @"CREATE TABLE save_files_old (
                save_id TEXT PRIMARY KEY,
                steam_id INTEGER NOT NULL,
                owner_id INTEGER NOT NULL,
                save_name TEXT NOT NULL,
                character_name TEXT,
                settlement_name TEXT,
                created_at INTEGER NOT NULL,
                last_played_at INTEGER NOT NULL,
                playtime_seconds INTEGER NOT NULL DEFAULT 0,
                save_version INTEGER NOT NULL DEFAULT 1,
                save_status TEXT NOT NULL DEFAULT 'active',
                thumbnail_path TEXT
            );
            INSERT INTO save_files_old (save_id, steam_id, owner_id, save_name, character_name, settlement_name, created_at, last_played_at, playtime_seconds, save_status, thumbnail_path)
                SELECT save_id, steam_id, owner_id, save_name, character_name, settlement_name, created_at, last_played_at, playtime_seconds, save_status, thumbnail_path FROM save_files;
            DROP TABLE save_files;
            ALTER TABLE save_files_old RENAME TO save_files;
            CREATE INDEX IF NOT EXISTS idx_save_files_steam_lastplayed ON save_files(steam_id, last_played_at DESC);
            CREATE TABLE save_state_old (
                save_id TEXT PRIMARY KEY REFERENCES save_files(save_id) ON DELETE CASCADE,
                save_version INTEGER NOT NULL DEFAULT 1,
                save_blob BLOB NOT NULL,
                updated_at INTEGER NOT NULL
            );
            INSERT INTO save_state_old (save_id, save_blob, updated_at)
                SELECT save_id, save_blob, updated_at FROM save_state;
            DROP TABLE save_state;
            ALTER TABLE save_state_old RENAME TO save_state;
            CREATE TABLE items_old (
                save_id TEXT NOT NULL REFERENCES save_files(save_id) ON DELETE CASCADE,
                item_id INTEGER NOT NULL,
                item_no INTEGER NOT NULL,
                amount INTEGER NOT NULL,
                lv INTEGER NOT NULL,
                opt TEXT NOT NULL DEFAULT '{}',
                save_version INTEGER NOT NULL DEFAULT 1,
                PRIMARY KEY (save_id, item_id)
            );
            INSERT INTO items_old (save_id, item_id, item_no, amount, lv, opt)
                SELECT save_id, item_id, item_no, amount, lv, opt FROM items;
            DROP TABLE items;
            ALTER TABLE items_old RENAME TO items;
            CREATE INDEX IF NOT EXISTS idx_items_save_id ON items(save_id);
            CREATE TABLE crews_old (
                save_id TEXT NOT NULL REFERENCES save_files(save_id) ON DELETE CASCADE,
                crew_no INTEGER NOT NULL,
                save_version INTEGER NOT NULL DEFAULT 1,
                PRIMARY KEY (save_id, crew_no)
            );
            INSERT INTO crews_old (save_id, crew_no)
                SELECT save_id, crew_no FROM crews;
            DROP TABLE crews;
            ALTER TABLE crews_old RENAME TO crews;
            CREATE INDEX IF NOT EXISTS idx_crews_save_id ON crews(save_id);
            CREATE TABLE fleets_old (
                save_id TEXT NOT NULL REFERENCES save_files(save_id) ON DELETE CASCADE,
                fleet_idx INTEGER NOT NULL,
                pos_x INTEGER NOT NULL DEFAULT 0,
                pos_y INTEGER NOT NULL DEFAULT 0,
                target_pos_x INTEGER NOT NULL DEFAULT 0,
                target_pos_y INTEGER NOT NULL DEFAULT 0,
                move_start_us INTEGER,
                save_version INTEGER NOT NULL DEFAULT 1,
                PRIMARY KEY (save_id, fleet_idx)
            );
            INSERT INTO fleets_old (save_id, fleet_idx, pos_x, pos_y, target_pos_x, target_pos_y, move_start_us)
                SELECT save_id, fleet_idx, pos_x, pos_y, target_pos_x, target_pos_y, move_start_us FROM fleets;
            DROP TABLE fleets;
            ALTER TABLE fleets_old RENAME TO fleets;
            CREATE INDEX IF NOT EXISTS idx_fleets_save_id ON fleets(save_id);
            CREATE TABLE mails_old (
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
                save_version INTEGER NOT NULL DEFAULT 1,
                PRIMARY KEY (save_id, mail_id)
            );
            INSERT INTO mails_old (save_id, mail_id, cms_id, state, created_us, read_us, expire_us, set_expiry_on_attachment, title, body, body_format_value, attachment)
                SELECT save_id, mail_id, cms_id, state, created_us, read_us, expire_us, set_expiry_on_attachment, title, body, body_format_value, attachment FROM mails;
            DROP TABLE mails;
            ALTER TABLE mails_old RENAME TO mails;
            CREATE INDEX IF NOT EXISTS idx_mails_save_id ON mails(save_id);
            CREATE TABLE facilities_old (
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
                save_version INTEGER NOT NULL DEFAULT 1,
                PRIMARY KEY (save_id, facility_id)
            );
            INSERT INTO facilities_old (save_id, facility_id, facility_no, state, pos_x, pos_y, producing_item_no, produced_count, producing_start_us, assigned_crew_no, opt)
                SELECT save_id, facility_id, facility_no, state, pos_x, pos_y, producing_item_no, produced_count, producing_start_us, assigned_crew_no, opt FROM facilities;
            DROP TABLE facilities;
            ALTER TABLE facilities_old RENAME TO facilities;
            CREATE INDEX IF NOT EXISTS idx_facilities_save_id ON facilities(save_id);";
    }
}
#endif
