#if FS1_INCLUDE_LOCALBACKEND
namespace FS1.Backend.Local
{
    // Migration #6 — drop facilities.assigned_crew_no, the DESTRUCTIVE half of the
    // crew-assignment re-homing (Migration_0005 added the crews columns + ships table).
    //
    // The server RDB migration DROPped this column: crews.assigned_id is now the ONLY
    // persisted assignment state, and a facility's assigned crew is a derived memory
    // view rebuilt from the crews table (LocalAssignmentRebuilder). The localbackend schema
    // drops the column for parity — keeping it would reintroduce the dual-write
    // divergence bug class the re-homing exists to eliminate (two persisted copies of
    // the same fact that can disagree after a partial write).
    //
    // SQLite cannot drop a PK-adjacent column shape-safely in all builds and the
    // project convention for destructive changes is the 12-step rebuild
    // (SQLITE_SCHEMA.md § Changing the schema): CREATE the new shape verbatim minus
    // the dropped column (every DEFAULT / NOT NULL / PK / FK ON DELETE CASCADE
    // preserved), INSERT…SELECT with IDENTICAL explicit column lists on both sides
    // (never SELECT *), DROP, RENAME, recreate the table's index. FK enforcement is
    // OFF during the chain (the runner toggles it and runs foreign_key_check before
    // commit), so the DROP/RENAME dance does not trip the users FK.
    //
    // Existing assignments are NOT migrated into crews.assigned_id: the column was
    // never written by any shipped flow (no assign API existed in localbackend), so every row
    // holds the DEFAULT 0 and there is nothing to carry over.
    public sealed class Migration_0006_DropFacilityAssignedCrewNo : ISaveMigration
    {
        public string Id => "20260608121000-drop_facility_assigned_crew_no";

        public string Up =>
            @"CREATE TABLE facilities_new (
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
    opt TEXT NOT NULL DEFAULT '{}',
    PRIMARY KEY (user_id, facility_id)
);
INSERT INTO facilities_new (user_id, facility_id, facility_no, state, pos_x, pos_y, direction, producing_item_no, produced_count, producing_start_us, opt)
SELECT user_id, facility_id, facility_no, state, pos_x, pos_y, direction, producing_item_no, produced_count, producing_start_us, opt FROM facilities;
DROP TABLE facilities;
ALTER TABLE facilities_new RENAME TO facilities;
CREATE INDEX idx_facilities_user_id ON facilities(user_id);";

        // Dev/test only — never run by the forward-only runtime migrator. Re-adding
        // the column additively is enough to reverse the shape (the dropped values
        // were all DEFAULT 0 — see the class comment).
        public string Down =>
            @"ALTER TABLE facilities ADD COLUMN assigned_crew_no INTEGER NOT NULL DEFAULT 0;";
    }
}
#endif
